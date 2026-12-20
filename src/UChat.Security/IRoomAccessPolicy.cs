namespace UChat.Security;

public enum RoomAccessAction
{
    Read,
    Send,
    Search,
    Invite,
}

public sealed record RoomAccessDecision(bool IsAllowed, string? DenialReason = null)
{
    public static RoomAccessDecision Allow() => new(true);

    public static RoomAccessDecision Deny(string reason) => new(false, reason);
}

public interface IRoomAccessPolicy
{
    RoomAccessDecision CanAccessRoom(
        Guid requesterId,
        RoomAccessAction action,
        IEnumerable<Guid> roomMemberIds);

    RoomAccessDecision CanRead(Guid requesterId, IEnumerable<Guid> roomMemberIds);

    RoomAccessDecision CanSend(Guid requesterId, IEnumerable<Guid> roomMemberIds);

    RoomAccessDecision CanSearch(Guid requesterId, IEnumerable<Guid> roomMemberIds);

    RoomAccessDecision CanInviteMembers(
        Guid requesterId,
        IEnumerable<Guid> roomMemberIds,
        IEnumerable<Guid> requesterContactIds,
        IEnumerable<Guid> invitedUserIds);
}