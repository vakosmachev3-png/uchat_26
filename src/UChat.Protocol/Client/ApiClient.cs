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

    public string? GetAccessToken() => Volatile.Read(ref _accessToken);

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        var response = await SendForBodyAsync<AuthResponse>(
            HttpMethod.Post, ApiRoutes.Register, request, false, cancellationToken);
        SetAccessToken(response.Token);
        return response;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        var response = await SendForBodyAsync<AuthResponse>(
            HttpMethod.Post, ApiRoutes.Login, request, false, cancellationToken);
        SetAccessToken(response.Token);
        return response;
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        await SendWithoutBodyAsync(HttpMethod.Post, ApiRoutes.Logout, null, true, cancellationToken);
        Volatile.Write(ref _accessToken, null);
    }

    public Task<UserDto[]> GetUsersAsync(CancellationToken cancellationToken = default) =>
        SendForBodyAsync<UserDto[]>(HttpMethod.Get, ApiRoutes.Users, null, true, cancellationToken);

    public Task<UserDto[]> SearchUsersAsync(UserSearchRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        return SendForBodyAsync<UserDto[]>(HttpMethod.Post, ApiRoutes.UserSearch, request, true, cancellationToken);
    }

    public Task<UserProfileDto> GetUserProfileAsync(string username, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username, nameof(username));
        return SendForBodyAsync<UserProfileDto>(HttpMethod.Get, ApiRoutes.UserProfile(username), null, true, cancellationToken);
    }

    public Task<UserProfileDto> UpdateMyProfileAsync(UpdateProfileRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        return SendForBodyAsync<UserProfileDto>(HttpMethod.Put, ApiRoutes.MyProfile, request, true, cancellationToken);
    }

    public Task<PinnedUsersResponse> GetPinnedUsersAsync(CancellationToken cancellationToken = default) =>
        SendForBodyAsync<PinnedUsersResponse>(HttpMethod.Get, ApiRoutes.MyPinnedUsers, null, true, cancellationToken);

    public Task<PinnedUsersResponse> UpdatePinnedUsersAsync(UpdatePinnedUsersRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request, nameof(request));
        return SendForBodyAsync<PinnedUsersResponse>(HttpMethod.Put, ApiRoutes.MyPinnedUsers, request, true, cancellationToken);
    }

    public Task<AvatarResponse> UploadAvatarAsync(
        string fileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken = default) =>
        SendMultipartForBodyAsync<AvatarResponse>(ApiRoutes.MyAvatar, fileName, contentType, content, cancellationToken);

    public Task DeleteAvatarAsync(CancellationToken cancellationToken = default) =>
        SendWithoutBodyAsync(HttpMethod.Delete, ApiRoutes.MyAvatar, null, true, cancellationToken);

    public async Task<byte[]?> DownloadAvatarAsync(string avatarUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(avatarUrl))
            return null;

        using var request = new HttpRequestMessage(HttpMethod.Get, avatarUrl);
        if (GetAccessToken() is { Length: > 0 } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await SendHttpAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public Task<AttachmentDto> UploadAttachmentAsync(
        string fileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken = default) =>
        SendMultipartForBodyAsync<AttachmentDto>(ApiRoutes.Attachments, fileName, contentType, content, cancellationToken);

    public async Task<byte[]> DownloadAttachmentAsync(Guid attachmentId, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Get, ApiRoutes.Attachment(attachmentId), null, true);
        using var response = await SendHttpAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public Task DeleteAttachmentAsync(Guid attachmentId, CancellationToken cancellationToken = default) =>
        SendWithoutBodyAsync(HttpMethod.Delete, ApiRoutes.Attachment(attachmentId), null, true, cancellationToken);

    public Task<MessageReactionUpdatedEvent> ToggleReactionAsync(
        Guid messageId,
        ToggleMessageReactionRequest request,
        CancellationToken cancellationToken = default) =>
        SendForBodyAsync<MessageReactionUpdatedEvent>(
            HttpMethod.Post, ApiRoutes.MessageReactions(messageId), request, true, cancellationToken);

    public Task<ContactDto[]> GetContactsAsync(CancellationToken cancellationToken = default) =>
        SendForBodyAsync<ContactDto[]>(HttpMethod.Get, ApiRoutes.Contacts, null, true, cancellationToken);

    public Task<ContactDto> AddContactAsync(AddContactRequest request, CancellationToken cancellationToken = default) =>
        SendForBodyAsync<ContactDto>(HttpMethod.Post, ApiRoutes.Contacts, request, true, cancellationToken);

    public Task DeleteContactAsync(string username, CancellationToken cancellationToken = default) =>
        SendWithoutBodyAsync(HttpMethod.Delete, ApiRoutes.Contact(username), null, true, cancellationToken);

    public Task<RoomDto[]> GetRoomsAsync(CancellationToken cancellationToken = default) =>
        SendForBodyAsync<RoomDto[]>(HttpMethod.Get, ApiRoutes.Rooms, null, true, cancellationToken);

    public Task<RoomDto> CreateRoomAsync(CreateRoomRequest request, CancellationToken cancellationToken = default) =>
        SendForBodyAsync<RoomDto>(HttpMethod.Post, ApiRoutes.Rooms, request, true, cancellationToken);

    public Task<RoomDto> GetRoomAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        SendForBodyAsync<RoomDto>(HttpMethod.Get, ApiRoutes.Room(roomId), null, true, cancellationToken);

    public Task<RoomDto> JoinRoomAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        SendForBodyAsync<RoomDto>(HttpMethod.Post, ApiRoutes.JoinRoom(roomId), new { }, true, cancellationToken);

    public Task<RoomDto> AddRoomMemberAsync(Guid roomId, AddRoomMemberRequest request, CancellationToken cancellationToken = default) =>
        SendForBodyAsync<RoomDto>(HttpMethod.Post, ApiRoutes.RoomMembers(roomId), request, true, cancellationToken);

    public Task RemoveRoomMemberAsync(Guid roomId, string username, CancellationToken cancellationToken = default) =>
        SendWithoutBodyAsync(HttpMethod.Delete, ApiRoutes.RoomMember(roomId, username), null, true, cancellationToken);

    public Task<MessageSearchResultDto[]> SearchMessagesAsync(
        MessageSearchRequest request,
        CancellationToken cancellationToken = default) =>
        SendForBodyAsync<MessageSearchResultDto[]>(HttpMethod.Post, ApiRoutes.MessageSearch, request, true, cancellationToken);

    public Task<MessageDto[]> GetMessagesAsync(string username, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username, nameof(username));
        return SendForBodyAsync<MessageDto[]>(
            HttpMethod.Get, ApiRoutes.Convo(username), null, true, cancellationToken);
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
        SendWithoutBodyAsync(HttpMethod.Delete, ApiRoutes.Message(messageId), null, true, cancellationToken);

    private void SetAccessToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ApiException("invalid_auth_token", "The server returned an empty access token.");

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

        try
        {
            var response = await SendHttpAsync(request, cancellationToken);

            try
            {

                if (!response.IsSuccessStatusCode)
                    throw await CreateApiExceptionAsync(response, cancellationToken);
                if (response.StatusCode == HttpStatusCode.NoContent)
                {
                    throw new ApiException(
                        "empty_response",
                        "The server returned no response body.",
                        response.StatusCode);
                }

                try
                {
                    return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions, cancellationToken)
                        ?? throw new ApiException(
                            "empty_response",
                            "The server returned an empty response body.",
                            response.StatusCode);
                }
                catch (JsonException exception)
                {
                    throw new ApiException(
                        "invalid_response",
                        "The server returned an invalid response body.",
                        response.StatusCode,
                        exception);
                }
            }
            finally
            {
                response.Dispose();
            }
        }
        finally
        {
            request.Dispose();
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

    private async Task<TResponse> SendMultipartForBodyAsync<TResponse>(
        string route,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName, nameof(fileName));
        ArgumentNullException.ThrowIfNull(content, nameof(content));

        using var request = CreateRequest(HttpMethod.Post, route, null, true);
        using var multipart = new MultipartFormDataContent();
        var fileContent = new StreamContent(content);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        multipart.Add(fileContent, "file", fileName);
        request.Content = multipart;

        using var response = await SendHttpAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions, cancellationToken)
            ?? throw new ApiException("empty_response", "The server returned an empty response body.", response.StatusCode);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string route, object? body, bool requiresAuthentication)
    {
        var token = requiresAuthentication ? GetRequiredToken() : null;
        var request = new HttpRequestMessage(method, route);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: JsonOptions);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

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
