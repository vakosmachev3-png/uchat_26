namespace UChat.Server.Realtime;

public sealed record UserAvatarUpdatedEvent(string Username, string? AvatarUrl);
