using Microsoft.AspNetCore.SignalR;

namespace UChat.Server.Realtime;

public sealed class ChatHub : Hub
{
    public override Task OnConnectedAsync()
    {
        if (string.IsNullOrEmpty(Context.UserIdentifier))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        return base.OnConnectedAsync();
    }
}