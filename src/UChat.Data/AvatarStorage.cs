using Microsoft.EntityFrameworkCore;

namespace UChat.Data;

public interface IAvatarStorage
{
    Task<string?> SaveAsync(Guid userId, Stream content, string contentType, CancellationToken cancellationToken = default);
    AvatarDownload? OpenRead(string url);
    Task<bool> DeleteAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed class AvatarStorage : IAvatarStorage
{
    internal const string FolderName = "avatars";
    private const string UrlPrefix = "/" + FolderName + "/";

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = ".png",
        ["image/jpeg"] = ".jpg",
        ["image/gif"] = ".gif",
        ["image/webp"] = ".webp"
    };

    public static string StorageDirectory => Path.Combine(AppDbContext.DatabaseDirectory, FolderName);

    public async Task<string?> SaveAsync(Guid userId, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(contentType);
        if (!Extensions.TryGetValue(contentType, out string? extension))
            throw new ArgumentException("The avatar must be a PNG, JPEG, GIF or WebP image.", nameof(contentType));

        string name = Guid.NewGuid().ToString("N") + extension;
        string path = Path.Combine(StorageDirectory, name);
        await AttachmentStorage.WriteFileAsync(path, content, cancellationToken);

        bool saved = false;
        try
        {
            saved = await ReplaceAsync(userId, UrlPrefix + name, cancellationToken);
            return saved ? UrlPrefix + name : null;
        }
        finally
        {
            if (!saved)
                File.Delete(path);
        }
    }

    public AvatarDownload? OpenRead(string url)
    {
        string? path = ResolvePath(url);
        if (path is null || !File.Exists(path))
            return null;

        string extension = Path.GetExtension(path);
        return new AvatarDownload(
            AttachmentStorage.OpenFile(path),
            Extensions.First(e => e.Value == extension).Key);
    }

    public Task<bool> DeleteAsync(Guid userId, CancellationToken cancellationToken = default) =>
        ReplaceAsync(userId, null, cancellationToken);

    private static async Task<bool> ReplaceAsync(Guid userId, string? url, CancellationToken cancellationToken)
    {
        await using var db = new AppDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
            return false;

        string? previousPath = ResolvePath(user.AvatarUrl);
        user.AvatarUrl = url;
        await db.SaveChangesAsync(cancellationToken);

        if (File.Exists(previousPath))
            File.Delete(previousPath);

        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    private static string? ResolvePath(string? url)
    {
        if (url is null || !url.StartsWith(UrlPrefix, StringComparison.Ordinal))
            return null;

        string name = url[UrlPrefix.Length..];
        string extension = Path.GetExtension(name);
        return Extensions.ContainsValue(extension)
            && Guid.TryParseExact(name[..^extension.Length], "N", out var id)
                ? Path.Combine(StorageDirectory, id.ToString("N") + extension)
                : null;
    }
}
