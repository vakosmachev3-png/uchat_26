
namespace UChat.Data
{
    public sealed record ChatMessage(
    Guid Id,
    Guid From,
    Guid To,
    DateTimeOffset SentAt,
    string Text = "",
    bool IsEdited = false,
    DateTimeOffset? EditedAt = null,
    IReadOnlyList<StoredAttachment>? Attachments = null,
    IReadOnlyList<StoredReaction>? Reactions = null,
    Guid? RoomId = null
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
        string? AvatarUrl = null
    );

    public sealed record PasswordDigest(string Salt, string Hash);

    public sealed record MessageReaction(
        Guid MessageId,
        Guid UserId,
        string Emoji
    );

    public sealed record StoredAttachment(Guid Id, string FileName, string ContentType, long SizeBytes);
    public sealed record AttachmentDownload(Stream Content, StoredAttachment Attachment);
    public sealed record AvatarDownload(Stream Content, string ContentType);
    public sealed record StoredReaction(string Emoji, int Count, IReadOnlyList<string> Usernames);

    public sealed record StoredUser(
        Guid Id,
        string Username,
        string? DisplayName,
        string? AvatarColor,
        string? AvatarUrl
    );

    public sealed record StoredRoom(
        Guid Id,
        string Name,
        string? Description,
        Guid OwnerId,
        bool IsPublic,
        DateTimeOffset CreatedAt,
        IReadOnlyList<StoredUser> Members
    );
}

