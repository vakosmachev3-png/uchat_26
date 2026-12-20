using Microsoft.EntityFrameworkCore;

namespace UChat.Data;

public interface IAttachmentStorage
{
    Task<StoredAttachment> SaveAsync(Stream content, string fileName, string contentType, CancellationToken cancellationToken = default);
    Task<AttachmentDownload?> OpenReadAsync(string url, Guid userId, CancellationToken cancellationToken = default);
    bool Delete(string url);
}

public sealed class AttachmentStorage : IAttachmentStorage
{
    public const long MaxFileSizeBytes = 20 * 1024 * 1024;

    internal const string FolderName = "uploads";
    internal const string PartialExtension = ".tmp";
    private const string UrlPrefix = "/" + FolderName + "/";
    private const int BufferSize = 81920;

    public static string StorageDirectory => Path.Combine(AppDbContext.DatabaseDirectory, FolderName);

    public async Task<StoredAttachment> SaveAsync(Stream content, string fileName, string contentType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        string displayName = Path.GetFileName(fileName.Replace('\\', '/')).Trim();
        ArgumentException.ThrowIfNullOrEmpty(displayName, nameof(fileName));

        Directory.CreateDirectory(StorageDirectory);
        string storedName = Guid.NewGuid().ToString("N");
        string path = Path.Combine(StorageDirectory, storedName);
        string partialPath = path + PartialExtension;

        try
        {
            long size = 0;
            await using (var file = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[BufferSize];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    size += read;
                    EnsureSizeAllowed(size);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            if (size == 0)
                throw new ArgumentException("Attachment is empty.", nameof(content));

            File.Move(partialPath, path);
            return new StoredAttachment(UrlPrefix + storedName, displayName, contentType, size);
        }
        catch
        {
            File.Delete(partialPath);
            throw;
        }
    }

    public async Task<AttachmentDownload?> OpenReadAsync(string url, Guid userId, CancellationToken cancellationToken = default)
    {
        string? path = ResolvePath(url);
        if (path is null)
            return null;

        await using var db = new AppDbContext();
        var message = await db.Messages
            .AsNoTracking()
            .FirstOrDefaultAsync(
                m => m.AttachmentUrl == url && (m.SenderId == userId || m.RecipientId == userId),
                cancellationToken);

        if (message is null || !File.Exists(path))
            return null;

        var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, BufferSize, useAsync: true);
        return new AttachmentDownload(
            content,
            new StoredAttachment(url, message.AttachmentName!, message.AttachmentContentType!, message.AttachmentSizeBytes!.Value));
    }

    public bool Delete(string url)
    {
        string? path = ResolvePath(url);
        if (path is null || !File.Exists(path))
            return false;

        File.Delete(path);
        return true;
    }

    internal static void EnsureSizeAllowed(long sizeBytes)
    {
        if (sizeBytes > MaxFileSizeBytes)
            throw new InvalidDataException($"The file exceeds the {MaxFileSizeBytes / (1024 * 1024)} MB limit.");
    }

    private static string? ResolvePath(string url) =>
        url is not null
        && url.StartsWith(UrlPrefix, StringComparison.Ordinal)
        && Guid.TryParseExact(url[UrlPrefix.Length..], "N", out var id)
            ? Path.Combine(StorageDirectory, id.ToString("N"))
            : null;
}
