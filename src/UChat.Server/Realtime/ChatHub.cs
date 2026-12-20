using Microsoft.AspNetCore.SignalR;
using UChat.Data;

namespace UChat.Server.Realtime;

public sealed class ChatHub(
    IUserRepository users,
    IRoomRepository rooms,
    HubConnectionTracker connectionTracker) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (string.IsNullOrEmpty(Context.UserIdentifier))
        {
            Context.Abort();
            return;
        }

        connectionTracker.Add(Context.UserIdentifier, Context.ConnectionId);

        var account = await users.FindAccountByNameAsync(Context.UserIdentifier, Context.ConnectionAborted);
        if (account is not null)
        {
            var userRooms = await rooms.GetRoomsAsync(account.Id, Context.ConnectionAborted);
            foreach (var room in userRooms)
            {
                if (room.Members.Any(m => m.Id == account.Id))
                {
                    await Groups.AddToGroupAsync(
                        Context.ConnectionId,
                        SignalRMessageNotifier.RoomGroupName(room.Id),
                        Context.ConnectionAborted);
                }
            }
        }

        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (!string.IsNullOrEmpty(Context.UserIdentifier))
        {
            connectionTracker.Remove(Context.UserIdentifier, Context.ConnectionId);
        }

        return base.OnDisconnectedAsync(exception);
    }
}
