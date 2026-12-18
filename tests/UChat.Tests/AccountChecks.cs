
using UChat.Data;
using static UChat.ConsoleTests.TestKit;
namespace UChat.ConsoleTests;
/// Card 3 verification: IUserRepository, through the interface only.
internal static class AccountChecks
{
    public static async Task RunAsync(IUserRepository users)
    {
        Section("IUserRepository");
        string s = TestData.Suffix();
        StoredAccount alice = TestData.MakeAccount("alice_" + s);
        StoredAccount bob = TestData.MakeAccount("bob_" + s);
        StoredAccount carol = TestData.MakeAccount("carol_" + s);
        StoredAccount tim = TestData.MakeAccount("tim_" + s);
        Guid ghostId = Guid.NewGuid();              // never stored
        string ghostName = "ghost_" + s;            // never stored
        string ghostEmail = TestData.RandomEmail(); // never stored

        await Run("TryCreateAccount: new user 'alice' -> true", async () =>
            Check(await users.TryCreateAccountAsync(alice)));

        await Run("TryCreateAccount: new users 'bob', 'carol', 'tim' -> true", async () =>
        {
            Check(await users.TryCreateAccountAsync(bob));
            Check(await users.TryCreateAccountAsync(carol));
            Check(await users.TryCreateAccountAsync(tim));
        });

        await Run("TryCreateAccount: user with empty email -> true and retrievable", async () =>
        {
            var noEmailUser = TestData.MakeAccount("noemail_empty_" + s, "");
            Check(await users.TryCreateAccountAsync(noEmailUser));

            var fetched = await users.FindAccountByIdAsync(noEmailUser.Id);
            Check(fetched != null && fetched.Email == "");
        });

        await Run("TryCreateAccount: multiple users with empty email -> allowed", async () =>
        {
            var secondNoEmailUser = TestData.MakeAccount("noemail_empty2_" + s, "");
            Check(await users.TryCreateAccountAsync(secondNoEmailUser));
        });

        await Run("TryCreateAccount: duplicate username (different id, email) -> false", async () =>
            Check(!await users.TryCreateAccountAsync(TestData.MakeAccount(alice.Username))));

        await Run("TryCreateAccount: duplicate email (different id, username) -> false, nothing stored", async () =>
        {
            string otherName = "new_name_" + s;
            Check(!await users.TryCreateAccountAsync(TestData.MakeAccount(otherName, alice.Email)));
            Check(await users.FindAccountByNameAsync(otherName) == null);
        });

        await Run("TryCreateAccount: duplicate id (different username, email) -> false, nothing stored", async () =>
        {
            string otherName = "other_" + s;
            Check(!await users.TryCreateAccountAsync(
                alice with { Username = otherName, Email = TestData.RandomEmail() }));
            Check(await users.FindAccountByNameAsync(otherName) == null);
        });

        await Run("TryCreateAccount: Guid.Empty id -> ArgumentException", async () =>
        {
            bool thrown = false;
            try
            {
                await users.TryCreateAccountAsync(
                    TestData.MakeAccount("empty_" + s) with { Id = Guid.Empty });
            }
            catch (ArgumentException)
            {
                thrown = true;
            }
            Check(thrown);
        });

        await Run("FindAccountById: returns the stored account, incl. the supplied id and CreatedAt", async () =>
        {
            var acc = await users.FindAccountByIdAsync(alice.Id);
            Check(acc != null);
            Check(acc!.Id == alice.Id);
            Check(acc.Username == alice.Username);
            Check(acc.Email == alice.Email);
            Check(acc.Password.Salt == "salt-" + alice.Username);
            Check(acc.Password.Hash == "hash-" + alice.Username);
            Check(acc.CreatedAt == alice.CreatedAt); // same instant; fails if the repository ignores account.CreatedAt
        });

        await Run("FindAccountById: unknown id -> null", async () =>
            Check(await users.FindAccountByIdAsync(ghostId) == null));

        await Run("FindAccountByName: existing user returns the same id", async () =>
        {
            var acc = await users.FindAccountByNameAsync(bob.Username);
            Check(acc != null);
            Check(acc!.Id == bob.Id);
            Check(acc.Username == bob.Username);
        });

        await Run("FindAccountByName: unknown user -> null", async () =>
            Check(await users.FindAccountByNameAsync(ghostName) == null));

        await Run("FindAccountByEmail: existing user returns the same id", async () =>
        {
            var acc = await users.FindAccountByEmailAsync(alice.Email);
            Check(acc != null);
            Check(acc!.Id == alice.Id);
            Check(acc.Username == alice.Username);
            Check(acc.Email == alice.Email);
        });

        await Run("FindAccountByEmail: unknown email -> null", async () =>
            Check(await users.FindAccountByEmailAsync(ghostEmail) == null));

        await Run("ListUsernames: excludes the given user id, includes others", async () =>
        {
            var names = await users.ListUsernamesAsync(alice.Id);
            Check(!names.Contains(alice.Username));
            Check(names.Contains(bob.Username));
            Check(names.Contains(carol.Username));
        });

        await Run("FindAccountByEmail: empty or whitespace email -> null (even when no-email users exist)", async () =>
        {
            var noEmail = TestData.MakeAccount("noemail_lookup_" + s, "");
            Check(await users.TryCreateAccountAsync(noEmail));
            Check(await users.FindAccountByEmailAsync("") == null);
            Check(await users.FindAccountByEmailAsync("   ") == null);
        });

        await Run("ListUsernames: excluding unknown id returns everyone", async () =>
        {
            var names = await users.ListUsernamesAsync(ghostId);
            Check(names.Contains(alice.Username) && names.Contains(bob.Username) && names.Contains(carol.Username));
        });
    }
}

/*using UChat.Data;
using static UChat.ConsoleTests.TestKit;

namespace UChat.ConsoleTests;

/// <summary>Card 3 verification: IUserRepository, through the interface only.</summary>
internal static class AccountChecks
{
    public static async Task RunAsync(IUserRepository users)
    {
        Section("IUserRepository");

        string s = TestData.Suffix();
        StoredAccount alice = TestData.MakeAccount("alice_" + s);
        StoredAccount bob = TestData.MakeAccount("bob_" + s);
        StoredAccount carol = TestData.MakeAccount("carol_" + s);
        StoredAccount tim = TestData.MakeAccount("tim_" + s);
        Guid ghostId = Guid.NewGuid();              // never stored
        string ghostName = "ghost_" + s;            // never stored
        string ghostEmail = TestData.RandomEmail(); // never stored

        await Run("TryCreateAccount: new user 'alice' -> true", async () =>
            Check(await users.TryCreateAccountAsync(alice)));

        await Run("TryCreateAccount: new users 'bob', 'carol', 'tim' -> true", async () =>
        {
            Check(await users.TryCreateAccountAsync(bob));
            Check(await users.TryCreateAccountAsync(carol));
            Check(await users.TryCreateAccountAsync(tim));
        });

        await Run("TryCreateAccount: duplicate username (different id, email) -> false", async () =>
            Check(!await users.TryCreateAccountAsync(TestData.MakeAccount(alice.Username))));

        await Run("TryCreateAccount: duplicate email (different id, username) -> false, nothing stored", async () =>
        {
            string otherName = "new_name_" + s;
            Check(!await users.TryCreateAccountAsync(TestData.MakeAccount(otherName, alice.Email)));
            Check(await users.FindAccountByNameAsync(otherName) == null);
        });

        await Run("TryCreateAccount: duplicate id (different username, email) -> false, nothing stored", async () =>
        {
            string otherName = "other_" + s;
            Check(!await users.TryCreateAccountAsync(
                alice with { Username = otherName, Email = TestData.RandomEmail() }));
            Check(await users.FindAccountByNameAsync(otherName) == null);
        });

        await Run("TryCreateAccount: Guid.Empty id -> ArgumentException", async () =>
        {
            bool thrown = false;
            try
            {
                await users.TryCreateAccountAsync(
                    TestData.MakeAccount("empty_" + s) with { Id = Guid.Empty });
            }
            catch (ArgumentException)
            {
                thrown = true;
            }
            Check(thrown);
        });

        await Run("FindAccountById: returns the stored account, incl. the supplied id and CreatedAt", async () =>
        {
            var acc = await users.FindAccountByIdAsync(alice.Id);
            Check(acc != null);
            Check(acc!.Id == alice.Id);
            Check(acc.Username == alice.Username);
            Check(acc.Email == alice.Email);
            Check(acc.Password.Salt == "salt-" + alice.Username);
            Check(acc.Password.Hash == "hash-" + alice.Username);
            Check(acc.CreatedAt == alice.CreatedAt); // same instant; fails if the repository ignores account.CreatedAt
        });

        await Run("FindAccountById: unknown id -> null", async () =>
            Check(await users.FindAccountByIdAsync(ghostId) == null));

        await Run("FindAccountByName: existing user returns the same id", async () =>
        {
            var acc = await users.FindAccountByNameAsync(bob.Username);
            Check(acc != null);
            Check(acc!.Id == bob.Id);
            Check(acc.Username == bob.Username);
        });

        await Run("FindAccountByName: unknown user -> null", async () =>
            Check(await users.FindAccountByNameAsync(ghostName) == null));

        await Run("FindAccountByEmail: existing user returns the same id", async () =>
        {
            var acc = await users.FindAccountByEmailAsync(alice.Email);
            Check(acc != null);
            Check(acc!.Id == alice.Id);
            Check(acc.Username == alice.Username);
            Check(acc.Email == alice.Email);
        });

        await Run("FindAccountByEmail: unknown email -> null", async () =>
            Check(await users.FindAccountByEmailAsync(ghostEmail) == null));

        await Run("ListUsernames: excludes the given user id, includes others", async () =>
        {
            var names = await users.ListUsernamesAsync(alice.Id);
            Check(!names.Contains(alice.Username));
            Check(names.Contains(bob.Username));
            Check(names.Contains(carol.Username));
        });

        await Run("ListUsernames: excluding unknown id returns everyone", async () =>
        {
            var names = await users.ListUsernamesAsync(ghostId);
            Check(names.Contains(alice.Username) && names.Contains(bob.Username) && names.Contains(carol.Username));
        });
    }
}
*/