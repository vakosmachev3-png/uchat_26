using Microsoft.AspNetCore.SignalR;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Server.Realtime;

public sealed class SignalRMessageNotifier(
    IHubContext<ChatHub> hubContext,
    HubConnectionTracker connectionTracker) : IMessageNotifier
{
    public const string UserAvatarUpdatedEventName = "UserAvatarUpdated";
    public const string UserProfileUpdatedEventName = "UserProfileUpdated";
    public const string MessageReactionsUpdatedEventName = "MessageReactionsUpdated";

    public static string RoomGroupName(Guid roomId) => $"room:{roomId:D}";

    public Task NotifyMessageCreatedAsync(
        MessageDto message,
        CancellationToken ct = default)
    {
        if (message.RoomId is { } roomId)
        {
            return hubContext.Clients
                .Group(RoomGroupName(roomId))
                .SendAsync(SignalREvents.ReceiveMessage, message, ct);
        }

        return hubContext.Clients
            .User(message.To)
            .SendAsync(SignalREvents.ReceiveMessage, message, ct);
    }

    public Task NotifyMessageUpdatedAsync(
        MessageDto message,
        CancellationToken ct = default)
    {
        if (message.RoomId is { } roomId)
        {
            return hubContext.Clients
                .Group(RoomGroupName(roomId))
                .SendAsync(SignalREvents.MessageUpdated, message, ct);
        }

        return hubContext.Clients
            .Users(GetTargets(message.From, message.To))
            .SendAsync(SignalREvents.MessageUpdated, message, ct);
    }

    public Task NotifyMessageDeletedAsync(
        string fromUsername,
        string toUsername,
        MessageDeletedEvent deletedEvent,
        CancellationToken ct = default)
    {
        return hubContext.Clients
            .Users(GetTargets(fromUsername, toUsername))
            .SendAsync(SignalREvents.MessageDeleted, deletedEvent, ct);
    }

    public Task NotifyRoomMessageDeletedAsync(
        Guid roomId,
        MessageDeletedEvent deletedEvent,
        CancellationToken ct = default)
    {
        return hubContext.Clients
            .Group(RoomGroupName(roomId))
            .SendAsync(SignalREvents.MessageDeleted, deletedEvent, ct);
    }

    public Task NotifyUserAvatarUpdatedAsync(
        UserAvatarUpdatedEvent avatarEvent,
        CancellationToken ct = default)
    {
        return hubContext.Clients.All
            .SendAsync(UserAvatarUpdatedEventName, avatarEvent, ct);
    }

    public Task NotifyUserProfileUpdatedAsync(
        string previousUsername,
        UserProfileDto profile,
        CancellationToken ct = default)
    {
        return hubContext.Clients.All
            .SendAsync(UserProfileUpdatedEventName, previousUsername, profile, ct);
    }

    public async Task NotifyMessageReactionUpdatedAsync(
        MessageReactionUpdatedEvent reactionEvent,
        Guid? roomId,
        string? fromUsername,
        string? toUsername,
        CancellationToken ct = default)
    {
        IClientProxy target;
        if (roomId is { } rid)
        {
            target = hubContext.Clients.Group(RoomGroupName(rid));
        }
        else if (!string.IsNullOrWhiteSpace(fromUsername) && !string.IsNullOrWhiteSpace(toUsername))
        {
            target = hubContext.Clients.Users(GetTargets(fromUsername, toUsername));
        }
        else
        {
            return;
        }

        await target.SendAsync(SignalREvents.MessageReactionUpdated, reactionEvent, ct);
        await target.SendAsync(MessageReactionsUpdatedEventName, reactionEvent, ct);
    }

    public async Task NotifyRoomCreatedOrUpdatedAsync(
        RoomCreatedOrUpdatedEvent roomEvent,
        IReadOnlyList<string> memberUsernames,
        CancellationToken ct = default)
    {
        if (memberUsernames.Count > 0)
        {
            await hubContext.Clients
                .Users(memberUsernames)
                .SendAsync(SignalREvents.RoomCreatedOrUpdated, roomEvent, ct);
            return;
        }

        await hubContext.Clients
            .Group(RoomGroupName(roomEvent.Room.Id))
            .SendAsync(SignalREvents.RoomCreatedOrUpdated, roomEvent, ct);
    }

    public async Task AddUserToRoomGroupAsync(
        string username,
        Guid roomId,
        CancellationToken ct = default)
    {
        var groupName = RoomGroupName(roomId);
        foreach (var connectionId in connectionTracker.GetConnections(username))
        {
            await hubContext.Groups.AddToGroupAsync(connectionId, groupName, ct);
        }
    }

    public async Task RemoveUserFromRoomGroupAsync(
        string username,
        Guid roomId,
        CancellationToken ct = default)
    {
        var groupName = RoomGroupName(roomId);
        foreach (var connectionId in connectionTracker.GetConnections(username))
        {
            await hubContext.Groups.RemoveFromGroupAsync(connectionId, groupName, ct);
        }
    }

    private static string[] GetTargets(string fromUsername, string toUsername) =>
        string.Equals(fromUsername, toUsername, StringComparison.Ordinal)
            ? [fromUsername]
            : [fromUsername, toUsername];
}
