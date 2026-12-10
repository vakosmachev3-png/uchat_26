using UChat.Data;
using static UChat.ConsoleTests.TestKit;

namespace UChat.ConsoleTests;

/// <summary>Card 3 verification: IAccountRepository, through the interface only.</summary>
internal static class AccountChecks
{
    public static async Task RunAsync(IUserRepository accounts)
    {
        Section("IAccountRepository");

        string s = TestData.Suffix();
        StoredAccount alice = TestData.MakeAccount("alice_" + s);
        StoredAccount bob = TestData.MakeAccount("bob_" + s);
        StoredAccount carol = TestData.MakeAccount("carol_" + s);
        StoredAccount tim = TestData.MakeAccount("tim_" + s);
        Guid ghostId = Guid.NewGuid();   // never stored
        string ghostName = "ghost_" + s; // never stored
        string ghostPhone = TestData.RandomPhone(); // never stored

        await Run("TryCreateAccount: new user 'alice' -> true", async () =>
            Check(await accounts.TryCreateAccountAsync(alice)));

        await Run("TryCreateAccount: new users 'bob', 'carol', 'tim' -> true", async () =>
        {
            Check(await accounts.TryCreateAccountAsync(bob));
            Check(await accounts.TryCreateAccountAsync(carol));
            Check(await accounts.TryCreateAccountAsync(tim));
        });

        await Run("TryCreateAccount: duplicate username (different id) -> false", async () =>
            Check(!await accounts.TryCreateAccountAsync(TestData.MakeAccount(alice.Username))));
        await Run("TryCreateAccount: duplicate phone number (different id) -> false", async () =>
            Check(!await accounts.TryCreateAccountAsync(TestData.MakeAccount("new_name", alice.PhoneNumber))));

        await Run("TryCreateAccount: duplicate id (different username) -> false, nothing stored", async () =>
        {
            string otherName = "other_" + s;
            Check(!await accounts.TryCreateAccountAsync(alice with { Username = otherName }));
            Check(await accounts.FindAccountByNameAsync(otherName) == null);
        });

        await Run("TryCreateAccount: Guid.Empty id -> ArgumentException", async () =>
        {
            bool thrown = false;
            try
            {
                await accounts.TryCreateAccountAsync(
                    TestData.MakeAccount("empty_" + s) with { Id = Guid.Empty });
            }
            catch (ArgumentException)
            {
                thrown = true;
            }
            Check(thrown);
        });

        await Run("FindAccount(id): returns the account with the id that was supplied", async () =>
        {
            var acc = await accounts.FindAccountByIdAsync(alice.Id);
            Check(acc != null);
            Check(acc!.Id == alice.Id);
            Check(acc.Username == alice.Username);
            Check(acc.PhoneNumber == alice.PhoneNumber);
            Check(acc.Password.Salt == "salt-" + alice.Username);
            Check(acc.Password.Hash == "hash-" + alice.Username);
            Check((acc.CreatedAt - alice.CreatedAt).Duration() < TimeSpan.FromSeconds(1));
        });

        await Run("FindAccount(id): unknown id -> null", async () =>
            Check(await accounts.FindAccountByIdAsync(ghostId) == null));

        await Run("FindAccountByName: existing user returns the same id", async () =>
        {
            var acc = await accounts.FindAccountByNameAsync(bob.Username);
            Check(acc != null);
            Check(acc!.Id == bob.Id);
            Check(acc.Username == bob.Username);
        });

        await Run("FindAccountByName: unknown user -> null", async () =>
            Check(await accounts.FindAccountByNameAsync(ghostName) == null));

        await Run("FindAccountByPhone: existing user returns the same id", async () =>
        {
            var acc = await accounts.FindAccountByPhoneAsync(alice.PhoneNumber);
            Check(acc != null);
            Check(acc!.Id == alice.Id);
            Check(acc.Username == alice.Username);
        });

        await Run("FindAccountByPhone: unknown user -> null", async () =>
            Check(await accounts.FindAccountByNameAsync(ghostPhone) == null));

        await Run("ListUsernames: excludes the given user id, includes others", async () =>
        {
            var names = await accounts.ListUsernamesAsync(alice.Id);
            Check(!names.Contains(alice.Username));
            Check(names.Contains(bob.Username));
            Check(names.Contains(carol.Username));
        });

        await Run("ListUsernames: excluding unknown id returns everyone", async () =>
        {
            var names = await accounts.ListUsernamesAsync(ghostId);
            Check(names.Contains(alice.Username) && names.Contains(bob.Username) && names.Contains(carol.Username));
        });
    }
}
