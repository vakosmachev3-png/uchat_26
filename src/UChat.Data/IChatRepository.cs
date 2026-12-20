using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UChat.Data
{
    public interface IUserRepository
    {
        Task<StoredAccount?> FindAccountByIdAsync(Guid id, CancellationToken cancellationToken = default);
        Task<StoredAccount?> FindAccountByNameAsync(string username, CancellationToken cancellationToken = default);
        Task<StoredAccount?> FindAccountByEmailAsync(string email, CancellationToken cancellationToken = default);
        Task<bool> TryCreateAccountAsync(StoredAccount account, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<string>> ListUsernamesAsync(Guid excludeId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<StoredAccount>> GetAllUsersAsync(CancellationToken cancellationToken = default);
        Task<StoredAccount?> UpdateProfileAsync(
            Guid userId,
            string? newUsername,
            string? displayName,
            string? email,
            string? bio,
            string? avatarColor,
            CancellationToken cancellationToken = default);
        Task<IReadOnlyList<StoredUser>> SearchUsersAsync(string query, Guid excludeId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<StoredUser>> GetPinnedUsersAsync(Guid ownerId, CancellationToken cancellationToken = default);
        Task<bool> SetPinnedUsersAsync(Guid ownerId, IReadOnlyList<Guid> pinnedUserIds, CancellationToken cancellationToken = default);
    }

    public interface IMessageRepository
    {
        Task<IReadOnlyList<ChatMessage>> GetConversationAsync(Guid firstUser, Guid secondUser, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ChatMessage>> GetRoomMessagesAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ChatMessage>> SearchMessagesAsync(Guid userId, string query, Guid? roomId = null, Guid? withUserId = null, int limit = 50, CancellationToken cancellationToken = default);

        Task<ChatMessage?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken = default);

        Task<ChatMessage?> AddMessageAsync(Guid senderId, Guid recipientId, string text, CancellationToken cancellationToken);
        Task<ChatMessage?> AddMessageAsync(Guid senderId, Guid recipientId, string? text, IReadOnlyList<Guid>? attachmentIds = null, CancellationToken cancellationToken = default);
        Task<ChatMessage?> AddRoomMessageAsync(Guid senderId, Guid roomId, string? text, IReadOnlyList<Guid>? attachmentIds = null, CancellationToken cancellationToken = default);
        Task<bool> DeleteMessageAsync(Guid messageId, Guid senderId, CancellationToken cancellationToken = default);
        Task<ChatMessage?> EditMessageAsync(Guid messageId, string text, Guid senderId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<StoredReaction>?> ToggleReactionAsync(Guid messageId, Guid userId, string emoji, CancellationToken cancellationToken = default);
    }

    public interface IContactRepository
    {
        Task<IReadOnlyList<StoredUser>> GetContactsAsync(Guid ownerId, CancellationToken cancellationToken = default);
        Task<bool> AddContactAsync(Guid ownerId, Guid contactUserId, CancellationToken cancellationToken = default);
        Task<bool> RemoveContactAsync(Guid ownerId, Guid contactUserId, CancellationToken cancellationToken = default);
    }

    public interface IRoomRepository
    {
        Task<StoredRoom?> CreateRoomAsync(Guid ownerId, string name, string? description, bool isPublic, CancellationToken cancellationToken = default);
        Task<StoredRoom?> GetRoomAsync(Guid roomId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<StoredRoom>> GetRoomsAsync(Guid userId, CancellationToken cancellationToken = default);
        Task<bool> IsRoomMemberAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default);
        Task<bool> JoinRoomAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default);
        Task<bool> AddRoomMemberAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default);
        Task<bool> RemoveRoomMemberAsync(Guid roomId, Guid userId, CancellationToken cancellationToken = default);
    }
}
