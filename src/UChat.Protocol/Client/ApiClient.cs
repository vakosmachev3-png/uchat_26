using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Protocol.Client;

public sealed class ApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;
    private string? _accessToken;

    public ApiClient(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        if (_httpClient.BaseAddress is null || _httpClient.BaseAddress.IsAbsoluteUri is false)
        {
            throw new ArgumentException("HttpClient must have a BaseAddress set.", nameof(httpClient));
        }
    }

    public string? GetAccessToken() => _accessToken;

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        var response = await SendForBodyAsync<AuthResponse>(
            HttpMethod.Post, ApiRoutes.Register, request, false, cancellationToken);
        setAccessToken(response.Token);
        return response;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        var response = await SendForBodyAsync<AuthResponse>(
            HttpMethod.Post, ApiRoutes.Login, request, false, cancellationToken);
        setAccessToken(response.Token);
        return response;
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        await SendForBodyAsync(HttpMethod.Post, ApiRoutes.Logout, null, true, cancellationToken);
        Volatile.Write(ref _accessToken, null);
    }

    public Task<UserDto[]> GettUsersAsync(CancellationToken cancellationToken = default) =>
        SendForBodyAsync<UserDto[]>(HttpMethod.Get, ApiRoutes.Users, null, true, cancellationToken);

    public Task<MessageDto[]> GetMessagesAsync(string username, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(username, nameof(username));
        return SendForBodyAsync<MessageDto[]>(
            HttpMethod.Get, ApiRoutes.Conversation(username), null, true, cancellationToken);
    }

    public Task<MessageDto> SendMessageAsync(SendMessageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        return SendForBodyAsync<MessageDto>(
            HttpMethod.Post, ApiRoutes.Messages, request, true, cancellationToken);
    }

    public Task<MessageDto> EditMessageAsync(Guid messageId, EditMessageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        return SendForBodyAsync<MessageDto>(
            HttpMethod.Patch, ApiRoutes.Message(messageId), request, true, cancellationToken);
    }

    public Task DeleteMessageAsync(Guid messageId, CancellationToken cancellationToken = default) =>
        SendForBodyAsync(HttpMethod.Delete, ApiRoutes.Message(messageId), null, true, cancellationToken);

    private void setAccessToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("invalid_auth_token", "Token cannot be null or whitespace.", nameof(token));

        Volatile.Write(ref _accessToken, token);
    }

    private async Task<TResponse> SendForBodyAsync<TResponse>(
        HttpMethod method,
        string route,
        object? body,
        bool requiresAuthentication,
        CancellationToken cancellationToken)
    {
        var request = CreateRequest(method, route, body, requiresAuthentication);
        var response = await SendHttpAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            throw new UChatApiException(
                "empty_response",
                "The server returned no response body.",
                response.StatusCode);
        }

        try
        {
            return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions, cancellationToken) ?? throw new UChatApiException(
                "empty_response",
                "The server returned an empty response body.",
                response.StatusCode);
        }
        catch (JsonException exception)
        {
            throw new UChatApiException(
                "invalid_response",
                "The server returned an invalid response body.",
                response.StatusCode,
                exception);
        }
    }

    private async Task SendWithoutBodyAsync(
           HttpMethod method,
           string route,
           object? body,
           bool requiresAuthentication,
           CancellationToken cancellationToken)
    {
        using var request = CreateRequest(method, route, body, requiresAuthentication);
        using var response = await SendHttpAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string route, object? body, bool requiresAuthentication)
    {
        var request = new HttpRequestMessage(method, route);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: JsonOptions);
        if (requiresAuthentication)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GetRequiredToken());
        return request;
    }

    private string GetRequiredToken() => GetAccessToken() is { Length: > 0 } token
        ? token
        : throw new ApiException("not_authenticated", "Log in before calling this endpoint.");

    private async Task<HttpResponseMessage> SendHttpAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiException("timeout", "The server request timed out.", innerException: exception);
        }
        catch (HttpRequestException exception)
        {
            throw new ApiException("server_unavailable", "Could not connect to the server.", innerException: exception);
        }
    }

    private static async Task<ApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(JsonOptions, cancellationToken);
            if (error is not null)
                return new ApiException(error.Code, error.Message, response.StatusCode);
        }
        catch (JsonException)
        {
            // generic code is used
        }

        return new ApiException("http_error", $"The server returned HTTP {(int)response.StatusCode}.", response.StatusCode);
    }
}