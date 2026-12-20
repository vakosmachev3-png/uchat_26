using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace UChat.Data;

public interface IAttachmentStorage
{
    Task<StoredAttachment?> SaveAsync(Guid uploaderId, Stream content, string fileName, string contentType, CancellationToken cancellationToken = default);
    Task<AttachmentDownload?> OpenReadAsync(Guid attachmentId, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid attachmentId, Guid userId, CancellationToken cancellationToken = default);
    bool DeleteFile(Guid attachmentId);
}

public sealed class AttachmentStorage : IAttachmentStorage
{
    public const long MaxFileSizeBytes = 20 * 1024 * 1024;

    internal const string FolderName = "uploads";
    internal const string PartialExtension = ".tmp";
    internal const int BufferSize = 81920;
    private const int SqliteForeignKeyError = 787;

    public static string StorageDirectory => Path.Combine(AppDbContext.DatabaseDirectory, FolderName);

    public async Task<StoredAttachment?> SaveAsync(Guid uploaderId, Stream content, string fileName, string contentType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        string displayName = Path.GetFileName(fileName.Replace('\\', '/')).Trim();
        ArgumentException.ThrowIfNullOrEmpty(displayName, nameof(fileName));

        var attachment = new AttachmentData
        {
            UploaderId = uploaderId,
            FileName = displayName,
            ContentType = contentType
        };
        string path = GetPath(attachment.Id);
        attachment.SizeBytes = await WriteFileAsync(path, content, cancellationToken);

        try
        {
            await using var db = new AppDbContext();
            db.Attachments.Add(attachment);
            await db.SaveChangesAsync(cancellationToken);
            return new StoredAttachment(attachment.Id, displayName, contentType, attachment.SizeBytes);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteForeignKeyError })
        {
            File.Delete(path);
            return null;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    public async Task<AttachmentDownload?> OpenReadAsync(Guid attachmentId, Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = new AppDbContext();
        var attachment = await db.Attachments
            .AsNoTracking()
            .Where(a => a.Id == attachmentId)
            .Where(a => (a.MessageId == null && a.UploaderId == userId)
                || (a.Message!.RecipientId != null && (a.Message.SenderId == userId || a.Message.RecipientId == userId))
                || db.RoomMembers.Any(m => m.RoomId == a.Message!.RoomId && m.UserId == userId))
            .FirstOrDefaultAsync(cancellationToken);

        string path = GetPath(attachmentId);
        if (attachment is null || !File.Exists(path))
            return null;

        return new AttachmentDownload(
            OpenFile(path),
            new StoredAttachment(attachment.Id, attachment.FileName, attachment.ContentType, attachment.SizeBytes));
    }

    public async Task<bool> DeleteAsync(Guid attachmentId, Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = new AppDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        int rows = await db.Attachments
            .Where(a => a.Id == attachmentId && a.UploaderId == userId
                && (a.MessageId == null || a.Message!.Content != null || a.Message.Attachments.Count > 1))
            .ExecuteDeleteAsync(cancellationToken);
        if (rows == 0)
            return false;

        DeleteFile(attachmentId);
        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    public bool DeleteFile(Guid attachmentId)
    {
        string path = GetPath(attachmentId);
        if (!File.Exists(path))
            return false;

        File.Delete(path);
        return true;
    }

    internal static FileStream OpenFile(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, BufferSize, useAsync: true);

    internal static async Task<long> WriteFileAsync(string path, Stream content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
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
                    if (size > MaxFileSizeBytes)
                        throw new InvalidDataException($"The file exceeds the {MaxFileSizeBytes / (1024 * 1024)} MB limit.");
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            if (size == 0)
                throw new ArgumentException("The file is empty.", nameof(content));

            File.Move(partialPath, path);
            return size;
        }
        catch
        {
            File.Delete(partialPath);
            throw;
        }
    }

    private static string GetPath(Guid attachmentId) => Path.Combine(StorageDirectory, attachmentId.ToString("N"));
}
