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
}