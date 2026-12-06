using UChat.Data;

namespace UChat.ConsoleTests;

public class UchatDataTest
{
    private static int _passed;
    private static int _failed;

    // Only the interfaces are used from here on; the concrete class is created once.
    private static IAccountRepository _accounts = null!;
    private static IMessageRepository _messages = null!;

    static async Task<int> Main()
    {
        var repo = new SqliteChatRepository();
        await repo.InitializeAsync(); // creates the directory + applies migrations
        _accounts = repo;
        _messages = repo;

        // Unique suffix so the tests can be re-run against the same database file
        string s = Guid.NewGuid().ToString("N")[..6];

        // Ids are generated here, by the "caller", not by the repository.
        StoredAccount alice = MakeAccount("alice_" + s, "+380501111111");
        StoredAccount bob = MakeAccount("bob_" + s, "+380502222222");
        StoredAccount carol = MakeAccount("carol_" + s, "+380503333333");
        Guid ghostId = Guid.NewGuid();   // never stored
        string ghostName = "ghost_" + s; // never stored

        Console.WriteLine("=== IAccountRepository ===");

        await Run("TryCreateAccount: new user 'alice' -> true", async () =>
            Check(await _accounts.TryCreateAccountAsync(alice)));

        await Run("TryCreateAccount: new users 'bob', 'carol' -> true", async () =>
        {
            Check(await _accounts.TryCreateAccountAsync(bob));
            Check(await _accounts.TryCreateAccountAsync(carol));
        });

        await Run("TryCreateAccount: duplicate username (different id) -> false", async () =>
            Check(!await _accounts.TryCreateAccountAsync(MakeAccount(alice.Username, "+380509999999"))));

        await Run("TryCreateAccount: duplicate id (different username) -> false, nothing stored", async () =>
        {
            string otherName = "other_" + s;
            Check(!await _accounts.TryCreateAccountAsync(alice with { Username = otherName }));
            Check(await _accounts.FindAccountByNameAsync(otherName) == null);
        });

        await Run("TryCreateAccount: Guid.Empty id -> ArgumentException", async () =>
        {
            bool thrown = false;
            try
            {
                await _accounts.TryCreateAccountAsync(MakeAccount("empty_" + s, "+380500000000") with { Id = Guid.Empty });
            }
            catch (ArgumentException)
            {
                thrown = true;
            }
            Check(thrown);
        });

        await Run("FindAccount(id): returns the account with the id that was supplied", async () =>
        {
            var acc = await _accounts.FindAccountAsync(alice.Id);
            Check(acc != null);
            Check(acc!.Id == alice.Id);
            Check(acc.Username == alice.Username);
            Check(acc.PhoneNumber == "+380501111111");
            Check(acc.Password.Salt == "salt-" + alice.Username);
            Check(acc.Password.Hash == "hash-" + alice.Username);
            Check((acc.CreatedAt - alice.CreatedAt).Duration() < TimeSpan.FromSeconds(1));
        });

        await Run("FindAccount(id): unknown id -> null", async () =>
            Check(await _accounts.FindAccountAsync(ghostId) == null));

        await Run("FindAccountByName: existing user returns the same id", async () =>
        {
            var acc = await _accounts.FindAccountByNameAsync(bob.Username);
            Check(acc != null);
            Check(acc!.Id == bob.Id);
            Check(acc.Username == bob.Username);
        });

        await Run("FindAccountByName: unknown user -> null", async () =>
            Check(await _accounts.FindAccountByNameAsync(ghostName) == null));

        await Run("ListUsernames: excludes the given user id, includes others", async () =>
        {
            var names = await _accounts.ListUsernamesAsync(alice.Id);
            Check(!names.Contains(alice.Username));
            Check(names.Contains(bob.Username));
            Check(names.Contains(carol.Username));
        });

        await Run("ListUsernames: excluding unknown id returns everyone", async () =>
        {
            var names = await _accounts.ListUsernamesAsync(ghostId);
            Check(names.Contains(alice.Username) && names.Contains(bob.Username) && names.Contains(carol.Username));
        });

        Console.WriteLine();
        Console.WriteLine("=== IMessageRepository ===");

        ChatMessage? m1 = null, m2 = null;

        await Run("AddMessage: alice -> bob returns populated message", async () =>
        {
            m1 = await _messages.AddMessageAsync(alice.Id, bob.Id, "Hi Bob!");
            Check(m1 != null);
            Check(m1!.Id != Guid.Empty);
            Check(m1.From == alice.Username && m1.To == bob.Username && m1.Text == "Hi Bob!");
        });

        await Run("AddMessage: bob -> alice and alice -> carol", async () =>
        {
            m2 = await _messages.AddMessageAsync(bob.Id, alice.Id, "Hello Alice!");
            Check(m2 != null);
            Check(await _messages.AddMessageAsync(alice.Id, carol.Id, "Hey Carol") != null);
        });

        await Run("AddMessage: unknown sender id -> null", async () =>
            Check(await _messages.AddMessageAsync(ghostId, bob.Id, "boo") == null));

        await Run("AddMessage: unknown recipient id -> null", async () =>
            Check(await _messages.AddMessageAsync(alice.Id, ghostId, "boo") == null));

        await Run("GetConversation(alice, bob): exactly 2 messages", async () =>
        {
            var conv = await _messages.GetConversationAsync(alice.Id, bob.Id);
            Check(conv.Count == 2);
            Check(conv.Any(m => m.Id == m1!.Id && m.Text == "Hi Bob!"
                                && m.From == alice.Username && m.To == bob.Username));
            Check(conv.Any(m => m.Id == m2!.Id && m.Text == "Hello Alice!"
                                && m.From == bob.Username && m.To == alice.Username));
        });

        await Run("GetConversation: argument order doesn't matter", async () =>
        {
            var a = await _messages.GetConversationAsync(alice.Id, bob.Id);
            var b = await _messages.GetConversationAsync(bob.Id, alice.Id);
            Check(a.Count == b.Count && a.Select(m => m.Id).OrderBy(x => x)
                .SequenceEqual(b.Select(m => m.Id).OrderBy(x => x)));
        });

        await Run("GetConversation: messages are in chronological order", async () =>
        {
            var conv = await _messages.GetConversationAsync(alice.Id, bob.Id);
            Check(conv.SequenceEqual(conv.OrderBy(m => m.SentAt)));
        });

        await Run("GetConversation(alice, carol): only 1 message", async () =>
            Check((await _messages.GetConversationAsync(alice.Id, carol.Id)).Count == 1));

        await Run("GetConversation(bob, carol): empty", async () =>
            Check((await _messages.GetConversationAsync(bob.Id, carol.Id)).Count == 0));

        await Run("GetConversation: unknown user id -> empty list", async () =>
            Check((await _messages.GetConversationAsync(alice.Id, ghostId)).Count == 0));

        Console.WriteLine();
        Console.WriteLine("=== Persistence (fresh repository instance) ===");

        await Run("Data survives a new repository instance", async () =>
        {
            IAccountRepository fresh1 = new SqliteChatRepository();
            IMessageRepository fresh2 = new SqliteChatRepository();
            var acc = await fresh1.FindAccountAsync(alice.Id);
            Check(acc != null && acc.Id == alice.Id);
            Check((await fresh2.GetConversationAsync(alice.Id, bob.Id)).Count == 2);
        });

        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}, Failed: {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    // The id is generated here, outside the repository.
    private static StoredAccount MakeAccount(string username, string phone) =>
        new(Guid.NewGuid(), username,
            new PasswordDigest("salt-" + username, "hash-" + username),
            phone, DateTime.UtcNow);

    private sealed class CheckFailedException : Exception { }

    private static void Check(bool condition)
    {
        if (!condition) throw new CheckFailedException();
    }

    private static async Task Run(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (CheckFailedException)
        {
            _failed++;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FAIL] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FAIL] {name} -> {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Console.ResetColor();
        }
    }
}