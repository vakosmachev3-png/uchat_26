namespace UChat.Security;

public sealed class RoomAccessPolicy : IRoomAccessPolicy
{
    public RoomAccessDecision CanAccessRoom(
        Guid requesterId,
        RoomAccessAction action,
        IEnumerable<Guid> roomMemberIds)
    {
        ArgumentNullException.ThrowIfNull(roomMemberIds);

        if (requesterId == Guid.Empty)
        {
            return RoomAccessDecision.Deny("Requester ID cannot be empty.");
        }

        if (!roomMemberIds.Contains(requesterId))
        {
            return RoomAccessDecision.Deny($"User is not a member of the room and is not allowed to perform '{action}'.");
        }

        return RoomAccessDecision.Allow();
    }

    public RoomAccessDecision CanRead(Guid requesterId, IEnumerable<Guid> roomMemberIds) =>
        CanAccessRoom(requesterId, RoomAccessAction.Read, roomMemberIds);

    public RoomAccessDecision CanSend(Guid requesterId, IEnumerable<Guid> roomMemberIds) =>
        CanAccessRoom(requesterId, RoomAccessAction.Send, roomMemberIds);

    public RoomAccessDecision CanSearch(Guid requesterId, IEnumerable<Guid> roomMemberIds) =>
        CanAccessRoom(requesterId, RoomAccessAction.Search, roomMemberIds);

    public RoomAccessDecision CanInviteMembers(
        Guid requesterId,
        IEnumerable<Guid> roomMemberIds,
        IEnumerable<Guid> requesterContactIds,
        IEnumerable<Guid> invitedUserIds)
    {
        ArgumentNullException.ThrowIfNull(roomMemberIds);
        ArgumentNullException.ThrowIfNull(requesterContactIds);
        ArgumentNullException.ThrowIfNull(invitedUserIds);

        RoomAccessDecision membershipCheck = CanAccessRoom(requesterId, RoomAccessAction.Invite, roomMemberIds);
        if (!membershipCheck.IsAllowed)
        {
            return membershipCheck;
        }

        List<Guid> invitedList = invitedUserIds.ToList();
        if (invitedList.Count == 0)
        {
            return RoomAccessDecision.Deny("At least one user must be specified to invite.");
        }

        HashSet<Guid> contactSet = requesterContactIds
            .Where(id => id != Guid.Empty)
            .ToHashSet();

        foreach (Guid invitedId in invitedList)
        {
            if (invitedId == Guid.Empty)
            {
                return RoomAccessDecision.Deny("Invited user ID cannot be empty.");
            }

            if (invitedId == requesterId)
            {
                return RoomAccessDecision.Deny("Requester cannot invite themselves to a room.");
            }

            if (!contactSet.Contains(invitedId))
            {
                return RoomAccessDecision.Deny("All invited members must exist in the requester's contacts.");
            }
        }

        return RoomAccessDecision.Allow();
    }
}