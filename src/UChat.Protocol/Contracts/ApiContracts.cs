namespace UChat.Protocol.Contracts;

public sealed record RegisterRequest(string Username, string Password);
public sealed record LoginRequest(string Username, string Password);

public sealed record AuthResponse(string Token, string Username);
public sealed record UserDto(string Username, string? DisplayName = null, string? Email = null);
public sealed record UserProfileDto(
    string Username,
    string? DisplayName = null,
    string? Email = null,
    string? Bio = null,
    string? AvatarColor = null,
    byte[]? AvatarData = null
);
public sealed record UpdateProfileRequest(
    string Username,
    string? DisplayName,
    string? Email,
    string? Bio,
    string? AvatarColor,
    byte[]? AvatarData
);
public sealed record PinnedUsersResponse(string[] Usernames);
public sealed record UpdatePinnedUsersRequest(string[] Usernames);

public sealed record SendMessageRequest(string To, string Text);
public sealed record MessageDto(
    Guid Id,
    string From,
    string To,
    string Text,
    DateTimeOffset SentAt,
    DateTimeOffset? EditedAt = null,
    bool IsDeleted = false
);

public sealed record EditMessageRequest(string Text);
public sealed record MessageDeletedEvent(Guid Id);
public sealed record ErrorResponse(string Code, string Message);
