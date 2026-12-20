using System.Text.Json.Serialization;

namespace UChat.Protocol.Contracts;

public sealed record RegisterRequest(string Username, string Password, string? Email = null);
public sealed record LoginRequest(string Username, string Password);

public sealed record AuthResponse(string Token, string Username);

// email is kept out of the public user list. use SearchUsersRequest to find an account by email
public sealed record UserDto(string Username, string? DisplayName = null, string? AvatarUrl = null)
{
    [JsonIgnore]
    public string? Email { get; init; }
}
public sealed record UserSearchRequest(string Query);

[method: JsonConstructor]
public sealed record UserProfileDto(
    string Username,
    string? DisplayName = null,
    string? Email = null,
    string? Bio = null,
    string? AvatarColor = null,
    string? AvatarUrl = null
)
{
    // local-only compatibility while the app migrates avatar bytes to the upload route
    [JsonIgnore]
    public byte[]? AvatarData { get; init; }

    public UserProfileDto(
        string username,
        string? displayName,
        string? email,
        string? bio,
        string? avatarColor,
        byte[]? avatarData)
        : this(username, displayName, email, bio, avatarColor, (string?)null)
    {
        AvatarData = avatarData;
    }
}

[method: JsonConstructor]
public sealed record UpdateProfileRequest(
    string? Username,
    string? DisplayName,
    string? Email,
    string? Bio,
    string? AvatarColor)
{
    public string? AvatarUrl { get; init; }

    [JsonIgnore]
    public byte[]? AvatarData { get; init; }

    public UpdateProfileRequest(
        string? username,
        string? displayName,
        string? email,
        string? bio,
        string? avatarColor,
        byte[]? avatarData)
        : this(username, displayName, email, bio, avatarColor)
    {
        AvatarData = avatarData;
    }
}

public sealed record PinnedUsersResponse(string[] Usernames);
public sealed record UpdatePinnedUsersRequest(string[] Usernames);

[method: JsonConstructor]
public sealed record SendMessageRequest(
    [property: JsonPropertyName("To")] string? RecipientUsername,
    Guid? RoomId,
    [property: JsonPropertyName("Text")] string? Content,
    Guid[]? AttachmentIds = null)
{
    // kept so existing server code can move to the new field names without a large rewrite
    public SendMessageRequest(string recipientUsername, string content)
        : this(recipientUsername, null, content, null) { }

    [JsonIgnore]
    public string To => RecipientUsername ?? "";

    [JsonIgnore]
    public string Text => Content ?? "";
}

[method: JsonConstructor]
public sealed record MessageDto(
    Guid Id,
    string From,
    [property: JsonPropertyName("To")] string? RecipientUsername,
    Guid? RoomId,
    [property: JsonPropertyName("Text")] string? Content,
    DateTimeOffset SentAt,
    DateTimeOffset? EditedAt = null,
    bool IsDeleted = false,
    AttachmentDto[]? Attachments = null,
    MessageReactionDto[]? Reactions = null)
{
    // compatibility constructor for the existing direct-message server mapper
    public MessageDto(
        Guid id,
        string from,
        string to,
        string text,
        DateTimeOffset sentAt,
        DateTimeOffset? editedAt = null,
        bool IsDeleted = false)
        : this(id, from, to, null, text, sentAt, editedAt, IsDeleted) { }

    [JsonIgnore]
    public string To => RecipientUsername ?? "";

    [JsonIgnore]
    public string Text
    {
        get => Content ?? "";
        init => Content = value;
    }
}

public sealed record EditMessageRequest([property: JsonPropertyName("Text")] string Content)
{
    [JsonIgnore]
    public string Text => Content;
}

public sealed record MessageDeletedEvent(Guid Id);
public sealed record ErrorResponse(string Code, string Message);

public sealed record AttachmentDto(
    Guid Id,
    string FileName,
    string ContentType,
    long Size,
    string DownloadUrl,
    string? PreviewUrl = null,
    string? Sha256 = null
);

public sealed record AvatarResponse(string AvatarUrl);
public sealed record MessageReactionDto(string Emoji, int Count, bool ReactedByMe);
public sealed record ToggleMessageReactionRequest(string Emoji);
public sealed record MessageReactionUpdatedEvent(
    Guid MessageId,
    string Emoji,
    string Username,
    bool Added,
    int Count
);

public sealed record ContactDto(string Username, string? DisplayName = null, string? AvatarUrl = null);
public sealed record AddContactRequest(string Username);

public sealed record RoomMemberDto(string Username, string Role);
public sealed record RoomDto(
    Guid Id,
    string Name,
    string? Description,
    string CreatedBy,
    bool IsPublic,
    DateTimeOffset CreatedAt,
    RoomMemberDto[]? Members = null
);
public sealed record CreateRoomRequest(string Name, string? Description, bool IsPublic);
public sealed record AddRoomMemberRequest(string Username);
public sealed record RoomCreatedOrUpdatedEvent(RoomDto Room);

public sealed record MessageSearchRequest(string Query, string? WithUsername = null, Guid? RoomId = null);
public sealed record MessageSearchResultDto(MessageDto Message);
