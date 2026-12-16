namespace Uchat.Protocol.Contracts;

public sealed record RegisterRequest(string Username, string Password);
public sealed record LoginRequest(string Username, string Password);

public sealed record AuthResponse(string Token, string Username);
public sealed record UserDto(string Username);

public sealed record SendMessageRequest(string To, string Text);
public sealed record MessageDto(
    Guid Id,
    string From,
    string To,
    string Text,
    DateTimeOffset SentAt,
    dateTimeOffset? EditedAt = null,
    bool IsDeleted = false
);

public sealed record EditMessageRequest(string Text);
public sealed record MessageDeletedEvent(Guid Id);
public sealed record ErrorResponse(string Code, string Message);