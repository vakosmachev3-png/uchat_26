using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UChat.Protocol.Contracts;

namespace UChat.Desktop.Services;

/// <summary>Contract for communicating with the UChat backend API.</summary>
public interface IUChatApiClient
{
    string ServerAddress { get; }

    Task<AuthResponse> SignUpAsync(CredentialsRequest request, CancellationToken ct = default);
    Task<AuthResponse> LoginAsync(CredentialsRequest request, CancellationToken ct = default);
    Task LogoutAsync(string token, CancellationToken ct = default);

    Task<IReadOnlyList<string>> GetUsersAsync(string token, CancellationToken ct = default);
    Task<IReadOnlyList<ChatMessage>> GetConversationAsync(string token, string peer, CancellationToken ct = default);
    Task<ChatMessage> SendMessageAsync(string token, string to, string text, CancellationToken ct = default);
}