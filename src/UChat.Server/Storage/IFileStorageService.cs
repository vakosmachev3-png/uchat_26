using UChat.Data;

namespace UChat.Server.Storage;

public sealed record AvatarSaveResult(
    bool Succeeded,
    string? AvatarUrl = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static AvatarSaveResult Success(string avatarUrl) => new(true, avatarUrl);

    public static AvatarSaveResult Failure(string errorCode, string errorMessage) =>
        new(false, null, errorCode, errorMessage);
}

public sealed record AttachmentSaveResult(
    bool Succeeded,
    StoredAttachment? Attachment = null,
    string? Sha256 = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static AttachmentSaveResult Success(StoredAttachment attachment, string sha256) =>
        new(true, attachment, sha256);

    public static AttachmentSaveResult Failure(string errorCode, string errorMessage) =>
        new(false, null, null, errorCode, errorMessage);
}

public interface IFileStorageService
{
    string AvatarsDirectory { get; }

    string AttachmentsDirectory { get; }

    Task<AvatarSaveResult> SaveAvatarAsync(
        Guid userId,
        Stream content,
        string fileName,
        string? declaredContentType,
        long? declaredLength,
        string? previousAvatarUrl,
        CancellationToken ct = default);

    Task<bool> DeleteAvatarAsync(
        Guid userId,
        string? previousAvatarUrl,
        CancellationToken ct = default);

    AvatarDownload? OpenAvatar(string url);

    Task<AttachmentSaveResult> SaveAttachmentAsync(
        Guid uploaderId,
        Stream content,
        string fileName,
        string? declaredContentType,
        long? declaredLength,
        CancellationToken ct = default);

    Task<AttachmentDownload?> OpenAttachmentAsync(
        Guid attachmentId,
        Guid userId,
        CancellationToken ct = default);

    Task<bool> DeleteAttachmentAsync(
        Guid attachmentId,
        Guid userId,
        CancellationToken ct = default);
}
