using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UChat.Data
{
    public interface IAccountRepository
    {
        Task<StoredAccount?> FindAccountByIdAsync(Guid id, CancellationToken cancellationToken = default);
        Task<StoredAccount?> FindAccountByNameAsync(string Username, CancellationToken cancellationToken = default);
        Task<StoredAccount?> FindAccountByPhoneAsync(string Password, CancellationToken cancellationToken = default);
        Task<bool> TryCreateAccountAsync(StoredAccount account, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<string>> ListUsernamesAsync(Guid excludeId, CancellationToken cancellationToken = default);
    }

    public interface IMessageRepository
    {
        Task<IReadOnlyList<ChatMessage>> GetConversationAsync(Guid firstUser, Guid secondUser, CancellationToken cancellationToken = default);
        Task<ChatMessage> AddMessageAsync(Guid sender, Guid recipient, string text, CancellationToken cancellationToken = default);
    }
}
