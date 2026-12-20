namespace UChat.Protocol.Routing;

public static class ApiRoutes
{
    public const string Register = "/api/auth/register";
    public const string Login = "/api/auth/login";
    public const string Logout = "/api/auth/logout";

    public const string Users = "/api/users";
    public const string Messages = "/api/messages";
    public const string MyProfile = "/api/users/me/profile";
    public const string MyPinnedUsers = "/api/users/me/pinned";

    public static string UserProfile(string username) =>
        $"{Users}/{Uri.EscapeDataString(username)}/profile";

    public static string Convo(string username) =>
        $"{Messages}?withUsername={Uri.EscapeDataString(username)}";

    public static string Message(Guid id) =>
        $"{Messages}/{id:D}";

    public const string ChatHub = "/hubs/chat";
}
