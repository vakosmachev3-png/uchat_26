
namespace UChat.Data
{
    public sealed record ChatMessage(
    Guid Id,
    Guid From,
    Guid To,
    DateTimeOffset SentAt,
    string? Text = null,
    bool IsEdited = false,
    DateTimeOffset? EditedAt = null,
    StoredAttachment? Attachment = null,
    IReadOnlyList<StoredReaction>? Reactions = null
    );

    public sealed record StoredAccount(
        Guid Id,
        string Username,
        PasswordDigest Password,
        DateTimeOffset CreatedAt,
        string? Email = "",
        string? DisplayName = null,
        string? Bio = null,
        string? AvatarColor = null,
        byte[]? AvatarData = null
    );

    public sealed record PasswordDigest(string Salt, string Hash);

    public sealed record MessageReaction(
        Guid MessageId,
        Guid UserId,
        string Emoji
    );

    public sealed record StoredAttachment(string Url, string FileName, string ContentType, long SizeBytes);
    public sealed record AttachmentDownload(Stream Content, StoredAttachment Attachment);
    public sealed record StoredReaction(string Emoji, int Count, IReadOnlyList<string> Usernames);
}

