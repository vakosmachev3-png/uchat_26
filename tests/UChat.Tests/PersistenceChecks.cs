using UChat.Data;
using static UChat.ConsoleTests.TestKit;

namespace UChat.ConsoleTests;

/// <summary>
/// Card 5 verification, two phases run as two separate processes:
///   dotnet run -- seed     (writes accounts + a message)
///   ... stop / restart ...
///   dotnet run -- verify   (reads them back from the same database file)
/// Use the same UCHAT_DATA (or none) for both runs.
/// </summary>
internal static class PersistenceChecks
{
    private const string AliceName = "persist_alice";
    private const string BobName = "persist_bob";
    private const string AliceEmail = "persist_alice@example.test";
    private const string BobEmail = "persist_bob@example.test";
    private const string Marker = "persistence-check";

    public static async Task SeedAsync(IUserRepository users, IMessageRepository messages)
    {
        Section("Persistence: seed");

        await Run("Seed: accounts exist and a message is stored", async () =>
        {
            var alice = await EnsureAccountAsync(users, AliceName, AliceEmail);
            var bob = await EnsureAccountAsync(users, BobName, BobEmail);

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
            Check(alice!.Email == AliceEmail && bob!.Email == BobEmail);
            Check(alice.Password.Hash == "hash-" + AliceName && alice.Password.Salt == "salt-" + AliceName);
            Check(bob.Password.Hash == "hash-" + BobName && bob.Password.Salt == "salt-" + BobName);

            // ids are stable too: lookups by id and by email return the same account
            var byId = await users.FindAccountByIdAsync(alice.Id);
            Check(byId != null && byId.Username == AliceName);
            var byEmail = await users.FindAccountByEmailAsync(AliceEmail);
            Check(byEmail != null && byEmail.Id == alice.Id);
        });

        await Run("Message history reloads intact", async () =>
        {
            var alice = await users.FindAccountByNameAsync(AliceName);
            var bob = await users.FindAccountByNameAsync(BobName);
            Check(alice != null && bob != null);
            Guid aliceId = alice!.Id, bobId = bob!.Id;

            var conv = await messages.GetConversationAsync(aliceId, bobId);
            Check(conv.Count >= 1);
            Check(conv.All(m => m.Text == Marker && m.From == aliceId && m.To == bobId));
            Check(conv.SequenceEqual(conv.OrderBy(m => m.SentAt)));
        });
    }

    private static async Task<StoredAccount> EnsureAccountAsync(IUserRepository users, string name, string email)
    {
        var existing = await users.FindAccountByNameAsync(name);
        if (existing != null)
            return existing;

        var account = TestData.MakeAccount(name, email);
        Check(await users.TryCreateAccountAsync(account));
        return account;
    }
}
