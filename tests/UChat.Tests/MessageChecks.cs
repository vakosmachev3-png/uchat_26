using UChat.Data;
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
