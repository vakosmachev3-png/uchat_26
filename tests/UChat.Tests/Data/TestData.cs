using UChat.Data;

namespace UChat.Tests.Data;

internal static class TestData
{
    public static string Suffix() => Guid.NewGuid().ToString("N")[..6];

    public static string RandomEmail() => $"user_{Guid.NewGuid():N}@example.test";

    public static StoredAccount MakeAccount(
        string username,
        string? email = null,
        DateTimeOffset? createdAt = null) =>
        new(
            Guid.NewGuid(),
            username,
            new PasswordDigest("salt-" + username, "hash-" + username),
            email ?? RandomEmail(),
            createdAt ?? DateTimeOffset.UtcNow);
}