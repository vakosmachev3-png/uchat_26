using System.Text;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

internal static class TestData
{
    public static string Suffix() => Guid.NewGuid().ToString("N")[..6];

    public static string RandomEmail() => $"user_{Guid.NewGuid():N}@example.test";

    public static async Task<StoredAttachment> UploadAsync(
        Guid uploaderId,
        string content,
        CancellationToken cancellationToken,
        string fileName = "file.txt",
        string contentType = "text/plain")
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        var saved = await new AttachmentStorage().SaveAsync(uploaderId, stream, fileName, contentType, cancellationToken);
        Assert.NotNull(saved);
        return saved;
    }

    public static async Task<string> ReadAsync(AttachmentDownload? download, CancellationToken cancellationToken)
    {
        Assert.NotNull(download);
        using var reader = new StreamReader(download.Content);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    public static StoredAccount MakeAccount(
        string username,
        string? email = null,
        DateTimeOffset? createdAt = null) =>
        new(
            Guid.NewGuid(),
            username,
            new PasswordDigest("salt-" + username, "hash-" + username),
            createdAt ?? DateTimeOffset.UtcNow,
            email ?? RandomEmail());
}