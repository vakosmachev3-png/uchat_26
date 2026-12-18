using UChat.Data;
using static UChat.ConsoleTests.TestKit;
namespace UChat.ConsoleTests;
/// 
/// Card 4 verification: IMessageRepository, through the interface only.
/// Users are seeded through IUserRepository (Card 3), because messages need existing users.
/// 
internal static class MessageChecks
{
    public static async Task RunAsync(IUserRepository users, IMessageRepository messages)
    {
        Section("IMessageRepository");
        string s = TestData.Suffix();
        StoredAccount alice = TestData.MakeAccount("msg_alice_" + s);
        StoredAccount bob = TestData.MakeAccount("msg_bob_" + s);
        StoredAccount carol = TestData.MakeAccount("msg_carol_" + s);
        Guid ghostId = Guid.NewGuid(); // never stored

        await Run("Seed: create alice, bob, carol", async () =>
        {
            Check(await users.TryCreateAccountAsync(alice));
            Check(await users.TryCreateAccountAsync(bob));
            Check(await users.TryCreateAccountAsync(carol));
        });

        ChatMessage? m1 = null, m2 = null;

        await Run("AddMessage: alice -> bob returns populated message (ids, text, time)", async () =>
        {
            DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);
            m1 = await messages.AddMessageAsync(alice.Id, bob.Id, "Hi Bob!");
            Check(m1 != null);
            Check(m1!.Id != Guid.Empty);
            Check(m1.From == alice.Id && m1.To == bob.Id && m1.Text == "Hi Bob!");
            Check(m1.SentAt >= before && m1.SentAt <= DateTimeOffset.UtcNow.AddSeconds(1));
        });

        await Run("AddMessage: bob -> alice and alice -> carol", async () =>
        {
            m2 = await messages.AddMessageAsync(bob.Id, alice.Id, "Hello Alice!");
            Check(m2 != null);
            Check(await messages.AddMessageAsync(alice.Id, carol.Id, "Hey Carol") != null);
        });

        await Run("AddMessage: unknown sender id -> null (foreign key)", async () =>
            Check(await messages.AddMessageAsync(ghostId, bob.Id, "boo") == null));

        await Run("AddMessage: unknown recipient id -> null (foreign key)", async () =>
            Check(await messages.AddMessageAsync(alice.Id, ghostId, "boo") == null));

        // --- GetMessage Tests ---

        await Run("GetMessage: valid id returns matching message", async () =>
        {
            var fetched = await messages.GetMessageAsync(m1!.Id);
            Check(fetched != null);
            Check(fetched!.Id == m1.Id);
            Check(fetched.From == alice.Id);
            Check(fetched.To == bob.Id);
            Check(fetched.Text == "Hi Bob!");
            Check(fetched.SentAt == m1.SentAt);
            Check(!fetched.IsEdited && fetched.EditedAt == null);
        });

        await Run("GetMessage: unknown id -> null", async () =>
            Check(await messages.GetMessageAsync(ghostId) == null));

        await Run("GetMessage: Guid.Empty (without id) -> null", async () =>
            Check(await messages.GetMessageAsync(Guid.Empty) == null));

        // --- DeleteMessage Tests ---

        await Run("DeleteMessage: sender (alice) can delete own message", async () =>
        {
            var messageToDelete = await messages.AddMessageAsync(alice.Id, bob.Id, "I will delete this");
            Check(messageToDelete != null);
            Check(await messages.DeleteMessageAsync(messageToDelete!.Id, alice.Id) == true);
            Check(await messages.GetMessageAsync(messageToDelete.Id) == null);
        });

        await Run("DeleteMessage: ghost message id -> false", async () =>
        {
            Check(await messages.DeleteMessageAsync(ghostId, alice.Id) == false);
        });

        await Run("DeleteMessage: recipient (bob) cannot delete sender's message", async () =>
        {
            var messageToDelete = await messages.AddMessageAsync(alice.Id, bob.Id, "Bob cannot delete this");
            Check(messageToDelete != null);
            Check(await messages.DeleteMessageAsync(messageToDelete!.Id, bob.Id) == false);
            Check(await messages.GetMessageAsync(messageToDelete.Id) != null);
        });

        await Run("DeleteMessage: unrelated user (carol) cannot delete message", async () =>
        {
            var messageToDelete = await messages.AddMessageAsync(alice.Id, bob.Id, "Carol cannot delete this");
            Check(messageToDelete != null);
            Check(await messages.DeleteMessageAsync(messageToDelete!.Id, carol.Id) == false);
            Check(await messages.GetMessageAsync(messageToDelete.Id) != null);
        });

        await Run("DeleteMessage: ghost user cannot delete message", async () =>
        {
            var messageToDelete = await messages.AddMessageAsync(alice.Id, bob.Id, "Ghost cannot delete this");
            Check(messageToDelete != null);
            Check(await messages.DeleteMessageAsync(messageToDelete!.Id, ghostId) == false);
            Check(await messages.GetMessageAsync(messageToDelete.Id) != null);
        });

        // --- EditMessage Tests ---

        await Run("EditMessage: sender (alice) can edit own message", async () =>
        {
            var messageToEdit = await messages.AddMessageAsync(alice.Id, bob.Id, "Original text");
            Check(messageToEdit != null);

            var editedMessage = await messages.EditMessageAsync(messageToEdit!.Id, "Edited text", alice.Id);
            Check(editedMessage != null);
            Check(editedMessage!.Text == "Edited text");
            Check(editedMessage.IsEdited);
            Check(editedMessage.EditedAt != null);
            Check(editedMessage.EditedAt >= editedMessage.SentAt);

            var fetched = await messages.GetMessageAsync(messageToEdit.Id);
            Check(fetched != null && fetched.Text == "Edited text" && fetched.IsEdited);
        });

        await Run("EditMessage: ghost message id -> null", async () =>
        {
            Check(await messages.EditMessageAsync(ghostId, "What have I edited????", alice.Id) == null);
        });

        await Run("EditMessage: recipient (bob) cannot edit sender's message", async () =>
        {
            var messageToEdit = await messages.AddMessageAsync(alice.Id, bob.Id, "Do not edit");
            Check(messageToEdit != null);
            Check(await messages.EditMessageAsync(messageToEdit!.Id, "Hacked by Bob", bob.Id) == null);

            var fetched = await messages.GetMessageAsync(messageToEdit.Id);
            Check(fetched != null && fetched.Text == "Do not edit" && !fetched.IsEdited);
        });

        await Run("EditMessage: unrelated user (carol) cannot edit message", async () =>
        {
            var messageToEdit = await messages.AddMessageAsync(alice.Id, bob.Id, "Do not edit");
            Check(messageToEdit != null);
            Check(await messages.EditMessageAsync(messageToEdit!.Id, "Hacked by Carol", carol.Id) == null);
        });

        await Run("EditMessage: ghost user cannot edit message", async () =>
        {
            var messageToEdit = await messages.AddMessageAsync(alice.Id, bob.Id, "Do not edit");
            Check(messageToEdit != null);
            Check(await messages.EditMessageAsync(messageToEdit!.Id, "Hacked by Ghost", ghostId) == null);
        });

        // --- GetConversation Tests ---

        await Run("GetConversation(alice, bob): contains expected messages", async () =>
        {
            var conv = await messages.GetConversationAsync(alice.Id, bob.Id);
            Check(conv.Any(m => m.Id == m1!.Id && m.Text == "Hi Bob!"
                                && m.From == alice.Id && m.To == bob.Id));
            Check(conv.Any(m => m.Id == m2!.Id && m.Text == "Hello Alice!"
                                && m.From == bob.Id && m.To == alice.Id));
        });

        await Run("GetConversation: argument order doesn't matter", async () =>
        {
            var a = await messages.GetConversationAsync(alice.Id, bob.Id);
            var b = await messages.GetConversationAsync(bob.Id, alice.Id);
            Check(a.Count == b.Count && a.Select(m => m.Id).OrderBy(x => x)
                .SequenceEqual(b.Select(m => m.Id).OrderBy(x => x)));
        });

        await Run("GetConversation: messages are in chronological order", async () =>
        {
            var conv = await messages.GetConversationAsync(alice.Id, bob.Id);
            Check(conv.SequenceEqual(conv.OrderBy(m => m.SentAt)));
        });

        await Run("GetConversation(alice, carol): only 1 message", async () =>
            Check((await messages.GetConversationAsync(alice.Id, carol.Id)).Count == 1));

        await Run("GetConversation(bob, carol): empty", async () =>
            Check((await messages.GetConversationAsync(bob.Id, carol.Id)).Count == 0));

        await Run("GetConversation: unknown user id -> empty list", async () =>
            Check((await messages.GetConversationAsync(alice.Id, ghostId)).Count == 0));
    }
}

/*using UChat.Data;
using static UChat.ConsoleTests.TestKit;

namespace UChat.ConsoleTests;

/// <summary>
/// Card 4 verification: IMessageRepository, through the interface only.
/// Users are seeded through IUserRepository (Card 3), because messages need existing users.
/// </summary>
internal static class MessageChecks
{
    public static async Task RunAsync(IUserRepository users, IMessageRepository messages)
    {
        Section("IMessageRepository");

        string s = TestData.Suffix();
        StoredAccount alice = TestData.MakeAccount("msg_alice_" + s);
        StoredAccount bob = TestData.MakeAccount("msg_bob_" + s);
        StoredAccount carol = TestData.MakeAccount("msg_carol_" + s);
        Guid ghostId = Guid.NewGuid(); // never stored

        await Run("Seed: create alice, bob, carol", async () =>
        {
            Check(await users.TryCreateAccountAsync(alice));
            Check(await users.TryCreateAccountAsync(bob));
            Check(await users.TryCreateAccountAsync(carol));
        });

        ChatMessage? m1 = null, m2 = null;

        await Run("AddMessage: alice -> bob returns populated message (ids, text, time)", async () =>
        {
            DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);
            m1 = await messages.AddMessageAsync(alice.Id, bob.Id, "Hi Bob!");
            Check(m1 != null);
            Check(m1!.Id != Guid.Empty);
            Check(m1.From == alice.Id && m1.To == bob.Id && m1.Text == "Hi Bob!");
            Check(m1.SentAt >= before && m1.SentAt <= DateTimeOffset.UtcNow.AddSeconds(1));
        });

        await Run("AddMessage: bob -> alice and alice -> carol", async () =>
        {
            m2 = await messages.AddMessageAsync(bob.Id, alice.Id, "Hello Alice!");
            Check(m2 != null);
            Check(await messages.AddMessageAsync(alice.Id, carol.Id, "Hey Carol") != null);
        });

        await Run("AddMessage: unknown sender id -> null (foreign key)", async () =>
            Check(await messages.AddMessageAsync(ghostId, bob.Id, "boo") == null));

        await Run("AddMessage: unknown recipient id -> null (foreign key)", async () =>
            Check(await messages.AddMessageAsync(alice.Id, ghostId, "boo") == null));


        await Run("DeleteMessage: alice -> bob", async () =>
        {
            var messageToDelete = await messages.AddMessageAsync(alice.Id, bob.Id, "I will delete this");
            //Check(await messages.DeleteMessageAsync(messageToDelete.Id, alice.Id) == true);
        });

        await Run("DeleteMessage: ghostId", async () =>
        {
            Check(await messages.DeleteMessageAsync(ghostId, ghostId) == false);
        });

        await Run("DeleteMessage: alice -> bob - can't be deleted by recipient", async () =>
        {
            var messageToDelete = await messages.AddMessageAsync(alice.Id, bob.Id, "I will delete this");
            Check(await messages.DeleteMessageAsync(messageToDelete.Id, bob.Id) == false);
        });

        await Run("DeleteMessage: alice -> bob - can't be deleted by ghost", async () =>
        {
            var messageToDelete = await messages.AddMessageAsync(alice.Id, bob.Id, "I will delete this");
            Check(await messages.DeleteMessageAsync(messageToDelete.Id, ghostId) == false);
        });

        await Run("EditMessage: alice -> bob", async () =>
        {
            var messageToEdit = await messages.AddMessageAsync(alice.Id, bob.Id, "I will edit this");
            var editedMessage = await messages.EditMessageAsync(messageToEdit.Id, "I edited it", alice.Id);
            Check(editedMessage != null);
            Check(editedMessage.IsEdited);
            Check(editedMessage.EditedAt != null);
            Check(editedMessage.EditedAt != editedMessage.SentAt);
        });

        await Run("EditMessage: ghost", async () =>
        {
            Check(await messages.EditMessageAsync(ghostId, "What have I edited????", alice.Id) == null);
        });

        await Run("EditMessage: alice -> bob - can't be edited by recipient", async () =>
        {
            var messageToEdit = await messages.AddMessageAsync(alice.Id, bob.Id, "I will edit this");
            var editedMessage = await messages.EditMessageAsync(messageToEdit.Id, "I edited it", bob.Id);
            Check(editedMessage == null);
        });

        await Run("EditMessage: alice -> bob - can't be edited by ghost", async () =>
        {
            var messageToEdit = await messages.AddMessageAsync(alice.Id, bob.Id, "I will edit this");
            var editedMessage = await messages.EditMessageAsync(messageToEdit.Id, "I edited it", ghostId);
            Check(editedMessage == null);
        });


        await Run("GetConversation(alice, bob): exactly 2 messages", async () =>
        {
            var conv = await messages.GetConversationAsync(alice.Id, bob.Id);
            Check(conv.Count == 2);
            Check(conv.Any(m => m.Id == m1!.Id && m.Text == "Hi Bob!"
                                && m.From == alice.Id && m.To == bob.Id));
            Check(conv.Any(m => m.Id == m2!.Id && m.Text == "Hello Alice!"
                                && m.From == bob.Id && m.To == alice.Id));
        });

        await Run("GetConversation: argument order doesn't matter", async () =>
        {
            var a = await messages.GetConversationAsync(alice.Id, bob.Id);
            var b = await messages.GetConversationAsync(bob.Id, alice.Id);
            Check(a.Count == b.Count && a.Select(m => m.Id).OrderBy(x => x)
                .SequenceEqual(b.Select(m => m.Id).OrderBy(x => x)));
        });

        await Run("GetConversation: messages are in chronological order", async () =>
        {
            var conv = await messages.GetConversationAsync(alice.Id, bob.Id);
            Check(conv.SequenceEqual(conv.OrderBy(m => m.SentAt)));
        });


        await Run("GetConversation(alice, carol): only 1 message", async () =>
            Check((await messages.GetConversationAsync(alice.Id, carol.Id)).Count == 1));

        await Run("GetConversation(bob, carol): empty", async () =>
            Check((await messages.GetConversationAsync(bob.Id, carol.Id)).Count == 0));

        await Run("GetConversation: unknown user id -> empty list", async () =>
            Check((await messages.GetConversationAsync(alice.Id, ghostId)).Count == 0));       
    }
}
*/