using UChat.Data;

namespace UChat.ConsoleTests;

internal static class TestData
{
    // Unique suffix so the checks can be re-run against the same database file.
    public static string Suffix() => Guid.NewGuid().ToString("N")[..6];

    // The id is generated here, outside the repository.
    public static string RandomPhone() => "+380" + Random.Shared.NextInt64(100_000_000, 1_000_000_000);

    public static StoredAccount MakeAccount(string username, string? phone = null) =>
        new(Guid.NewGuid(), username,
            new PasswordDigest("salt-" + username, "hash-" + username),
            phone ?? RandomPhone(), DateTime.UtcNow);
}
