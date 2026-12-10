using UChat.Data;
using static UChat.ConsoleTests.TestKit;

namespace UChat.ConsoleTests;

internal static class PersistenceChecks
{
    private const string AliceName = "persist_alice";
    private const string BobName = "persist_bob";
    private const string AlicePhone = "+380501234567";
    private const string BobPhone = "+380507654321";
    private const string Marker = "persistence-check";

    public static async Task SeedAsync(IUserRepository users, IMessageRepository messages)
    {
        Section("Persistence: seed");

        await Run("Seed: accounts exist and a message is stored", async () =>
        {
            var alice = await EnsureAccountAsync(users, AliceName, AlicePhone);
            var bob = await EnsureAccountAsync(users, BobName, BobPhone);

            var message = await messages.AddMessageAsync(alice.Id, bob.Id, Marker);
            Check(message != null);
        });
    }

    public static async Task VerifyAsync(IUserRepository users, IMessageRepository messages)
    {
        Section("Persistence: verify (after restart)");

        await Run("Accounts reload intact", async () =>
        {
            var alice = await users.FindAccountByNameAsync(AliceName);
            var bob = await users.FindAccountByNameAsync(BobName);
            Check(alice != null && bob != null);
            Check(alice!.PhoneNumber == AlicePhone && bob!.PhoneNumber == BobPhone);
            Check(alice.Password.Hash == "hash-" + AliceName && alice.Password.Salt == "salt-" + AliceName);
            Check(bob.Password.Hash == "hash-" + BobName && bob.Password.Salt == "salt-" + BobName);

            // ids are stable too: lookup by id returns the same account
            var again = await users.FindAccountByIdAsync(alice.Id);
            Check(again != null && again.Username == AliceName);
        });

        await Run("Message history reloads intact", async () =>
        {
            var alice = await users.FindAccountByNameAsync(AliceName);
            var bob = await users.FindAccountByNameAsync(BobName);
            Check(alice != null && bob != null);

            var conv = await messages.GetConversationAsync(alice!.Id, bob!.Id);
            Check(conv.Count >= 1);
            Check(conv.All(m => m.Text == Marker && m.From == AliceName && m.To == BobName));
            Check(conv.SequenceEqual(conv.OrderBy(m => m.SentAt)));
        });
    }

    private static async Task<StoredAccount> EnsureAccountAsync(IUserRepository accounts, string name, string phone)
    {
        var existing = await accounts.FindAccountByNameAsync(name);
        if (existing != null)
            return existing;

        var account = TestData.MakeAccount(name, phone);
        Check(await accounts.TryCreateAccountAsync(account));
        return account;
    }
}
