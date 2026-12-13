using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Desktop.Services;

public sealed class UChatApiClient : IUChatApiClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly string _baseUrl;

    public UChatApiClient(string? baseUrl = null) =>
        _baseUrl = (baseUrl ?? Environment.GetEnvironmentVariable("UCHAT_SERVER") ?? "http://127.0.0.1:8787").TrimEnd('/');
    public string ServerAddress => _baseUrl;

    public Task<AuthResponse> SignUpAsync(CredentialsRequest request, CancellationToken ct = default) =>
        PostAsync<CredentialsRequest, AuthResponse>(ApiRoutes.SignUp, request, ct);
    public Task<AuthResponse> LoginAsync(CredentialsRequest request, CancellationToken ct = default) =>
        PostAsync<CredentialsRequest, AuthResponse>(ApiRoutes.Login, request, ct);

    public async Task LogoutAsync(string token, CancellationToken ct = default)
    {
        using var request = Authorized(HttpMethod.Post, ApiRoutes.Logout, token);
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<IReadOnlyList<string>> GetUsersAsync(string token, CancellationToken ct = default) =>
        await GetAuthorizedAsync<string[]>(ApiRoutes.Users, token, ct) ?? [];
    public async Task<IReadOnlyList<ChatMessage>> GetConversationAsync(string token, string peer, CancellationToken ct = default) =>
        await GetAuthorizedAsync<ChatMessage[]>(ApiRoutes.Conversation(peer), token, ct) ?? [];

    public async Task<ChatMessage> SendMessageAsync(string token, string to, string text, CancellationToken ct = default)
    {
        using var request = Authorized(HttpMethod.Post, ApiRoutes.Messages, token);
        request.Content = JsonContent.Create(new SendMessageRequest(to, text));
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ChatMessage>(cancellationToken: ct)
            ?? throw new ApiException(HttpStatusCode.InternalServerError, "Server returned an empty response.");
    }

    private async Task<TResponse> PostAsync<TRequest, TResponse>(string route, TRequest body, CancellationToken ct)
    {
        using var response = await Http.PostAsJsonAsync(_baseUrl + route, body, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: ct)
            ?? throw new ApiException(HttpStatusCode.InternalServerError, "Server returned an empty response.");
    }

    private async Task<TResponse?> GetAuthorizedAsync<TResponse>(string route, string token, CancellationToken ct)
    {
        using var request = Authorized(HttpMethod.Get, route, token);
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: ct);
    }

    private HttpRequestMessage Authorized(HttpMethod method, string route, string token)
    {
        var request = new HttpRequestMessage(method, _baseUrl + route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        ApiError? error = null;
        try { error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken: ct); } catch (System.Text.Json.JsonException) { }
        var message = error?.Message ?? (response.StatusCode == HttpStatusCode.Unauthorized ? "Invalid username or password." : $"Request failed ({(int)response.StatusCode}).");
        throw new ApiException(response.StatusCode, message);
    }
}

public sealed class ApiException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
