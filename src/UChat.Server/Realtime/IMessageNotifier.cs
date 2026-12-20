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

    Task NotifyRoomMessageDeletedAsync(
        Guid roomId,
        MessageDeletedEvent deletedEvent,
        CancellationToken ct = default) => Task.CompletedTask;

    Task NotifyUserAvatarUpdatedAsync(
        UserAvatarUpdatedEvent avatarEvent,
        CancellationToken ct = default) => Task.CompletedTask;

    Task NotifyUserProfileUpdatedAsync(
        string previousUsername,
        UserProfileDto profile,
        CancellationToken ct = default) => Task.CompletedTask;

    Task NotifyMessageReactionUpdatedAsync(
        MessageReactionUpdatedEvent reactionEvent,
        Guid? roomId,
        string? fromUsername,
        string? toUsername,
        CancellationToken ct = default) => Task.CompletedTask;

    Task NotifyRoomCreatedOrUpdatedAsync(
        RoomCreatedOrUpdatedEvent roomEvent,
        IReadOnlyList<string> memberUsernames,
        CancellationToken ct = default) => Task.CompletedTask;

    Task AddUserToRoomGroupAsync(
        string username,
        Guid roomId,
        CancellationToken ct = default) => Task.CompletedTask;

    Task RemoveUserFromRoomGroupAsync(
        string username,
        Guid roomId,
        CancellationToken ct = default) => Task.CompletedTask;
}
