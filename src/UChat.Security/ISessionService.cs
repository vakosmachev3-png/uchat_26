namespace UChat.Security;

public interface ISessionService
{
    // Issue a token after registration or successful password verification.
    string CreateSession(Guid userId);
    bool TryValidateSession(string? token, out Guid userId);
    bool RevokeSession(string? token);
}