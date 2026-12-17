using UChat.Data;

namespace UChat.ConsoleTests;

internal static class TestData
{
    // Unique suffix so the checks can be re-run against the same database file.
    public static string Suffix() => Guid.NewGuid().ToString("N")[..6];

    // Unique, valid email on a reserved test domain (the email column is unique).
    public static string RandomEmail() => $"user_{Guid.NewGuid():N}@example.test";

    // The id is generated here, outside the repository.
    public static StoredAccount MakeAccount(string username, string? email = null) =>
        new(Guid.NewGuid(), username,
            new PasswordDigest("salt-" + username, "hash-" + username),
            email ?? RandomEmail(), DateTimeOffset.UtcNow);
}
