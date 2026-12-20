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
    public const string UserSearch = "/api/users/search";
    public const string MyAvatar = "/api/users/me/avatar";
    public const string Attachments = "/api/attachments";
    public const string Contacts = "/api/contacts";
    public const string Rooms = "/api/rooms";
    public const string MessageSearch = "/api/messages/search";

    public static string UserProfile(string username) =>
        $"{Users}/{Uri.EscapeDataString(username)}/profile";

    public static string Contact(string username) =>
        $"{Contacts}/{Uri.EscapeDataString(username)}";

    public static string Room(Guid id) =>
        $"{Rooms}/{id:D}";

    public static string RoomMembers(Guid id) =>
        $"{Room(id)}/members";

    public static string RoomMember(Guid id, string username) =>
        $"{RoomMembers(id)}/{Uri.EscapeDataString(username)}";

    public static string JoinRoom(Guid id) =>
        $"{Room(id)}/join";

    public static string Attachment(Guid id) =>
        $"{Attachments}/{id:D}";

    public static string MessageReactions(Guid id) =>
        $"{Message(id)}/reactions";

    public static string Convo(string username) =>
        $"{Messages}?withUsername={Uri.EscapeDataString(username)}";

    public static string Message(Guid id) =>
        $"{Messages}/{id:D}";

    public const string ChatHub = "/hubs/chat";
}

public static class SignalREvents
{
    public const string ReceiveMessage = "ReceiveMessage";
    public const string MessageUpdated = "MessageUpdated";
    public const string MessageDeleted = "MessageDeleted";
    public const string MessageReactionUpdated = "MessageReactionUpdated";
    public const string RoomCreatedOrUpdated = "RoomCreatedOrUpdated";
}
