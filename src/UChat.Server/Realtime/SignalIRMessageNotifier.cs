using Microsoft.AspNetCore.SignalR;
using UChat.Protocol.Contracts;

namespace UChat.Server.Realtime;

public sealed class SignalRMessageNotifier(IHubContext<ChatHub> hubContext) : IMessageNotifier
{
    public Task NotifyMessageCreatedAsync(
        MessageDto message,
        CancellationToken ct = default)
    {
        return hubContext.Clients
            .User(message.To)
            .SendAsync("ReceiveMessage", message, ct);
    }

    public Task NotifyMessageUpdatedAsync(
        MessageDto message,
        CancellationToken ct = default)
    {
        return hubContext.Clients
            .Users(GetTargets(message.From, message.To))
            .SendAsync("MessageUpdated", message, ct);
    }

    public Task NotifyMessageDeletedAsync(
        string fromUsername,
        string toUsername,
        MessageDeletedEvent deletedEvent,
        CancellationToken ct = default)
    {
        return hubContext.Clients
            .Users(GetTargets(fromUsername, toUsername))
            .SendAsync("MessageDeleted", deletedEvent, ct);
    }

    // for avoiding duplicate events when a user edit/delete message to themselves
    private static string[] GetTargets(string fromUsername, string toUsername) =>
        string.Equals(fromUsername, toUsername, StringComparison.Ordinal)
            ? [fromUsername]
            : [fromUsername, toUsername];
}