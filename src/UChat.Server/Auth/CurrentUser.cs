namespace UChat.Server.Auth;

public interface ICurrentUser
{
    Guid? UserId { get; }
}

public sealed class CurrentUserContext : ICurrentUser
{
    public Guid? UserId { get; set; }
}