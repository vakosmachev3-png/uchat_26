using UChat.Data;
using UChat.Security;

namespace UChat.Server.Storage;

public sealed class FileStorageService(
    UChatConfig config,
    IAvatarStorage avatarStorage,
    IAttachmentStorage attachmentStorage,
    IFileValidator fileValidator) : IFileStorageService
{
    private const int BufferSize = 81920;

    private string UploadsRoot => Path.Combine(config.DatabaseDirectory, "uploads");

    public string AvatarsDirectory => Path.Combine(UploadsRoot, "avatars");

    public string AttachmentsDirectory => Path.Combine(UploadsRoot, "attachments");

    public async Task<AvatarSaveResult> SaveAvatarAsync(
        Guid userId,
        Stream content,
        string fileName,
        string? declaredContentType,
        long? declaredLength,
        string? previousAvatarUrl,
        CancellationToken ct = default)
    {
        if (declaredLength is > FileValidator.MaxAvatarSizeBytes)
        {
            return AvatarSaveResult.Failure(
                "file_too_large",
                $"Avatar size exceeds maximum allowed limit of {FileValidator.MaxAvatarSizeBytes} bytes.");
        }

        using var buffer = new MemoryStream();
        var (copiedBytes, exceeded) = await CopyBoundedAsync(content, buffer, FileValidator.MaxAvatarSizeBytes, ct);
        if (exceeded)
        {
            return AvatarSaveResult.Failure(
                "file_too_large",
                $"Avatar size exceeds maximum allowed limit of {FileValidator.MaxAvatarSizeBytes} bytes.");
        }

        buffer.Position = 0;
        var validation = fileValidator.ValidateAvatar(buffer, fileName, declaredContentType, copiedBytes);
        if (!validation.IsValid || validation.DetectedContentType is null)
        {
            var code = IsSizeError(validation.ErrorMessage) ? "file_too_large" : "invalid_file";
            return AvatarSaveResult.Failure(code, validation.ErrorMessage ?? "Invalid avatar file.");
        }

        buffer.Position = 0;
        var avatarUrl = await avatarStorage.SaveAsync(userId, buffer, validation.DetectedContentType, ct);
        if (avatarUrl is null)
        {
            return AvatarSaveResult.Failure("user_not_found", "Authenticated account no longer exists.");
        }

        Directory.CreateDirectory(AvatarsDirectory);
        var storedName = Path.GetFileName(avatarUrl);
        if (!string.IsNullOrWhiteSpace(storedName))
        {
            var mirrorPath = Path.Combine(AvatarsDirectory, storedName);
            buffer.Position = 0;
            await using var target = new FileStream(mirrorPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
            await buffer.CopyToAsync(target, BufferSize, ct);
        }

        DeleteAvatarFileIfExists(previousAvatarUrl);

        return AvatarSaveResult.Success(avatarUrl);
    }

    public async Task<bool> DeleteAvatarAsync(
        Guid userId,
        string? previousAvatarUrl,
        CancellationToken ct = default)
    {
        var deleted = await avatarStorage.DeleteAsync(userId, ct);
        if (deleted)
        {
            DeleteAvatarFileIfExists(previousAvatarUrl);
        }

        return deleted;
    }

    public AvatarDownload? OpenAvatar(string url) => avatarStorage.OpenRead(url);

    public async Task<AttachmentSaveResult> SaveAttachmentAsync(
        Guid uploaderId,
        Stream content,
        string fileName,
        string? declaredContentType,
        long? declaredLength,
        CancellationToken ct = default)
    {
        long maxAllowedBytes = Math.Min(FileValidator.MaxGeneralFileSizeBytes, AttachmentStorage.MaxFileSizeBytes);

        if (declaredLength is > 0 && declaredLength.Value > maxAllowedBytes)
        {
            return AttachmentSaveResult.Failure(
                "file_too_large",
                $"File size exceeds maximum allowed limit of {maxAllowedBytes} bytes.");
        }

        Directory.CreateDirectory(AttachmentsDirectory);
        var tempPath = Path.Combine(AttachmentsDirectory, $"{Guid.NewGuid():N}.tmp");

        try
        {
            long totalBytes;
            bool exceeded;
            await using (var tempWrite = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                (totalBytes, exceeded) = await CopyBoundedAsync(content, tempWrite, maxAllowedBytes, ct);
            }

            if (exceeded)
            {
                DeleteFileIfExists(tempPath);
                return AttachmentSaveResult.Failure(
                    "file_too_large",
                    $"File size exceeds maximum allowed limit of {maxAllowedBytes} bytes.");
            }

            StoredAttachment? saved;
            string sha256;
            await using (var tempRead = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true))
            {
                var validation = fileValidator.ValidateGeneralFile(tempRead, fileName, declaredContentType, totalBytes);
                if (!validation.IsValid || validation.SanitizedFileName is null || validation.DetectedContentType is null)
                {
                    var code = IsSizeError(validation.ErrorMessage) ? "file_too_large" : "invalid_file";
                    return AttachmentSaveResult.Failure(code, validation.ErrorMessage ?? "Invalid attachment file.");
                }

                tempRead.Position = 0;
                sha256 = await fileValidator.ComputeSha256Async(tempRead, ct);

                tempRead.Position = 0;
                saved = await attachmentStorage.SaveAsync(
                    uploaderId,
                    tempRead,
                    validation.SanitizedFileName,
                    validation.DetectedContentType,
                    ct);
            }

            if (saved is null)
            {
                DeleteFileIfExists(tempPath);
                return AttachmentSaveResult.Failure("user_not_found", "Authenticated account no longer exists.");
            }

            var finalPath = Path.Combine(AttachmentsDirectory, saved.Id.ToString("N"));
            File.Move(tempPath, finalPath, overwrite: true);

            return AttachmentSaveResult.Success(saved, sha256);
        }
        catch (InvalidDataException ex)
        {
            DeleteFileIfExists(tempPath);
            return AttachmentSaveResult.Failure("file_too_large", ex.Message);
        }
        catch
        {
            DeleteFileIfExists(tempPath);
            throw;
        }
    }

    public Task<AttachmentDownload?> OpenAttachmentAsync(
        Guid attachmentId,
        Guid userId,
        CancellationToken ct = default) =>
        attachmentStorage.OpenReadAsync(attachmentId, userId, ct);

    public async Task<bool> DeleteAttachmentAsync(
        Guid attachmentId,
        Guid userId,
        CancellationToken ct = default)
    {
        var deleted = await attachmentStorage.DeleteAsync(attachmentId, userId, ct);
        if (deleted)
        {
            DeleteFileIfExists(Path.Combine(AttachmentsDirectory, attachmentId.ToString("N")));
        }

        return deleted;
    }

    private void DeleteAvatarFileIfExists(string? avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(avatarUrl))
        {
            return;
        }

        var fileName = Path.GetFileName(avatarUrl);
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            DeleteFileIfExists(Path.Combine(AvatarsDirectory, fileName));
        }
    }

    private static void DeleteFileIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static bool IsSizeError(string? message) =>
        message is not null && message.Contains("exceeds maximum allowed limit", StringComparison.OrdinalIgnoreCase);

    private static async Task<(long TotalBytes, bool Exceeded)> CopyBoundedAsync(
        Stream source,
        Stream destination,
        long maxBytes,
        CancellationToken ct)
    {
        var buffer = new byte[BufferSize];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                return (total, true);
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        return (total, false);
    }
}
