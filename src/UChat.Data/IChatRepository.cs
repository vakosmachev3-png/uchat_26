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
            byte[]? avatarData,
            CancellationToken cancellationToken = default);
    }

    public interface IMessageRepository
    {
        Task<IReadOnlyList<ChatMessage>> GetConversationAsync(Guid firstUser, Guid secondUser, CancellationToken cancellationToken = default);

        Task<ChatMessage?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken = default);

        Task<ChatMessage?> AddMessageAsync(Guid senderId, Guid recipientId, string text, CancellationToken cancellationToken);
        Task<ChatMessage?> AddMessageAsync(Guid senderId, Guid recipientId, string? text, StoredAttachment? attachment = null, CancellationToken cancellationToken = default);
        Task<bool> DeleteMessageAsync(Guid messageId, Guid senderId, CancellationToken cancellationToken = default);
        Task<ChatMessage?> EditMessageAsync(Guid messageId, string text, Guid senderId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<StoredReaction>?> ToggleReactionAsync(Guid messageId, Guid userId, string emoji, CancellationToken cancellationToken = default);

    }
}
