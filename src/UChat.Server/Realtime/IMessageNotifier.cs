using UChat.Protocol.Contracts;

namespace UChat.Server.Realtime;

public interface IMessageNotifier
{
    Task NotifyMessageCreatedAsync(
        MessageDto message,
        CancellationToken ct = default);

    Task NotifyMessageUpdatedAsync(
        MessageDto message,
        CancellationToken ct = default);

    Task NotifyMessageDeletedAsync(
        string fromUsername,
        string toUsername,
        MessageDeletedEvent deletedEvent,
        CancellationToken ct = default);
}