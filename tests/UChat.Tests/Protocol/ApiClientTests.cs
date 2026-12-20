using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using Xunit;

namespace UChat.Tests.Protocol;

public sealed class ApiClientTests
{
    private static readonly Uri BaseUri = new("http://localhost");
    private static readonly Guid SampleMessageId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid SampleAttachmentId = Guid.Parse("22222222-3333-4444-5555-666666666666");
    private static readonly Guid SampleRoomId = Guid.Parse("33333333-4444-5555-6666-777777777777");
    private static readonly DateTimeOffset SampleTime = new(2026, 12, 17, 12, 0, 0, TimeSpan.FromHours(2));

    private static (ApiClient Client, StubHttpMessageHandler Handler) CreateClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        var handler = new StubHttpMessageHandler(responder);
        var httpClient = new HttpClient(handler) { BaseAddress = BaseUri };
        return (new ApiClient(httpClient), handler);
    }

    private static async Task<(ApiClient Client, StubHttpMessageHandler Handler)> CreateAuthenticatedClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder,
        string initialToken = "seed-token")
    {
        var seeded = false;
        var handler = new StubHttpMessageHandler((req, ct) =>
        {
            if (!seeded)
            {
                seeded = true;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new AuthResponse(initialToken, "alice")));
            }
            return responder(req, ct);
        });

        var httpClient = new HttpClient(handler) { BaseAddress = BaseUri };
        var client = new ApiClient(httpClient);
        await client.LoginAsync(new LoginRequest("alice", "pw"));
        handler.Reset();
        return (client, handler);
    }

    private sealed class ThrowingReadContent : HttpContent
    {
        public ThrowingReadContent()
        {
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(new TaskCanceledException("Simulated body read timeout"));

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken) =>
            Task.FromException(new TaskCanceledException("Simulated body read timeout"));

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            Task.FromException<Stream>(new TaskCanceledException("Simulated body read timeout"));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public void Constructor_ThrowsWhenHttpClientIsNull()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => new ApiClient(null!));
        Assert.Equal("httpClient", ex.ParamName);
    }

    [Fact]
    public void Constructor_ThrowsWhenBaseAddressIsMissing()
    {
        using var httpClient = new HttpClient();
        var ex = Assert.Throws<ArgumentException>(() => new ApiClient(httpClient));
        Assert.Equal("httpClient", ex.ParamName);
    }

    [Fact]
    public void NewClient_HasNullAccessToken()
    {
        var (client, _) = CreateClient((_, _) => Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.OK)));
        Assert.Null(client.GetAccessToken());
    }

    [Fact]
    public async Task RegisterAsync_PostsCamelCaseWithoutAuthAndStoresToken()
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new AuthResponse("reg-token", "alice"),
                HttpStatusCode.Created)));

        var result = await client.RegisterAsync(new RegisterRequest("alice", "secret"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Register, handler.LastRequestUri?.PathAndQuery);
        Assert.Null(handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("alice", body.RootElement.GetProperty("username").GetString());
        Assert.Equal("secret", body.RootElement.GetProperty("password").GetString());

        Assert.Equal(new AuthResponse("reg-token", "alice"), result);
        Assert.Equal("reg-token", client.GetAccessToken());
    }

    [Fact]
    public async Task RegisterAsync_WithEmail_PostsEmailInPayload()
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new AuthResponse("reg-token", "alice"),
                HttpStatusCode.Created)));

        var result = await client.RegisterAsync(
            new RegisterRequest("alice", "secret", "alice@example.com"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Register, handler.LastRequestUri?.PathAndQuery);
        Assert.Null(handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("alice", body.RootElement.GetProperty("username").GetString());
        Assert.Equal("secret", body.RootElement.GetProperty("password").GetString());
        Assert.Equal("alice@example.com", body.RootElement.GetProperty("email").GetString());
        Assert.Equal(new AuthResponse("reg-token", "alice"), result);
    }

    [Fact]
    public async Task RegisterAsync_WhileAuthenticated_OmitsAuthHeaderAndOverwritesToken()
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new AuthResponse("reg-token", "bob"),
                HttpStatusCode.Created)));

        var result = await client.RegisterAsync(new RegisterRequest("bob", "pw2"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Register, handler.LastRequestUri?.PathAndQuery);
        Assert.Null(handler.LastAuthHeader);
        Assert.Equal(new AuthResponse("reg-token", "bob"), result);
        Assert.Equal("reg-token", client.GetAccessToken());
    }

    [Fact]
    public async Task LoginAsync_OverwritesExistingTokenWithoutAuthHeader()
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(new AuthResponse("new-token", "bob"))));

        var result = await client.LoginAsync(new LoginRequest("bob", "pw2"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Login, handler.LastRequestUri?.PathAndQuery);
        Assert.Null(handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("bob", body.RootElement.GetProperty("username").GetString());
        Assert.Equal("pw2", body.RootElement.GetProperty("password").GetString());

        Assert.Equal(new AuthResponse("new-token", "bob"), result);
        Assert.Equal("new-token", client.GetAccessToken());
    }

    [Theory]
    [InlineData("register", HttpStatusCode.Conflict)]
    [InlineData("login", HttpStatusCode.Unauthorized)]
    public async Task FailedAuth_ThrowsApiExceptionAndKeepsExistingToken(string action, HttpStatusCode status)
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new ErrorResponse("auth_failed", "Auth failed."),
                status)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => action switch
        {
            "register" => client.RegisterAsync(new RegisterRequest("alice", "pw"), TestContext.Current.CancellationToken),
            "login" => client.LoginAsync(new LoginRequest("alice", "wrong"), TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });

        Assert.Equal("auth_failed", ex.Code);
        Assert.Equal("Auth failed.", ex.Message);
        Assert.Equal(status, ex.StatusCode);
        Assert.Equal("seed-token", client.GetAccessToken());
    }

    [Theory]
    [InlineData("register", """{"token":"","username":"alice"}""")]
    [InlineData("register", """{"token":"   ","username":"alice"}""")]
    [InlineData("register", """{"token":null,"username":"alice"}""")]
    [InlineData("register", """{"username":"alice"}""")]
    [InlineData("login", """{"token":"","username":"alice"}""")]
    [InlineData("login", """{"token":"   ","username":"alice"}""")]
    [InlineData("login", """{"token":null,"username":"alice"}""")]
    [InlineData("login", """{"username":"alice"}""")]
    public async Task Auth_WithBlankNullOrMissingToken_ThrowsAndKeepsPreviousToken(string action, string rawJson)
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse(rawJson)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => action switch
        {
            "register" => client.RegisterAsync(new RegisterRequest("alice", "pw"), TestContext.Current.CancellationToken),
            "login" => client.LoginAsync(new LoginRequest("alice", "pw"), TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });

        Assert.Equal("invalid_auth_token", ex.Code);
        Assert.Null(ex.StatusCode);
        Assert.Equal("seed-token", client.GetAccessToken());
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task LogoutAsync_PostsWithBearerNoBodyAndClearsToken(HttpStatusCode status)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(status)));

        await client.LogoutAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Logout, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Null(handler.LastBody);
        Assert.Null(client.GetAccessToken());
    }

    [Fact]
    public async Task LogoutAsync_SubsequentProtectedCall_ThrowsNotAuthenticatedWithoutHttpCall()
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent)));

        await client.LogoutAsync(TestContext.Current.CancellationToken);
        handler.Reset();

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("not_authenticated", ex.Code);
        Assert.Null(ex.StatusCode);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task LogoutAsync_OnFailure_ThrowsAndPreservesToken()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new ErrorResponse("logout_error", "Failed."),
                HttpStatusCode.InternalServerError)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.LogoutAsync(TestContext.Current.CancellationToken));

        Assert.Equal("logout_error", ex.Code);
        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal("seed-token", client.GetAccessToken());
    }

    [Fact]
    public async Task GetAccessToken_ConcurrentReadsDuringLoginAndLogout_NeverReturnCorruptValue()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.PathAndQuery == ApiRoutes.Login)
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new AuthResponse("token-a", "alice")));

            return Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = BaseUri };
        var client = new ApiClient(httpClient);
        var done = false;

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!Volatile.Read(ref done))
            {
                var token = client.GetAccessToken();
                Assert.True(token is null || token == "token-a");
            }
        }, ct)).ToArray();

        try
        {
            for (var i = 0; i < 50; i++)
            {
                await client.LoginAsync(new LoginRequest("alice", "pw"), ct);
                await client.LogoutAsync(ct);
            }
        }
        finally
        {
            Volatile.Write(ref done, true);
        }

        await Task.WhenAll(readers);
    }

    [Theory]
    [InlineData("logout")]
    [InlineData("users")]
    [InlineData("searchUsers")]
    [InlineData("profile")]
    [InlineData("updateProfile")]
    [InlineData("pinned")]
    [InlineData("updatePinned")]
    [InlineData("uploadAvatar")]
    [InlineData("deleteAvatar")]
    [InlineData("uploadAttachment")]
    [InlineData("downloadAttachment")]
    [InlineData("deleteAttachment")]
    [InlineData("toggleReaction")]
    [InlineData("contacts")]
    [InlineData("addContact")]
    [InlineData("deleteContact")]
    [InlineData("rooms")]
    [InlineData("createRoom")]
    [InlineData("getRoom")]
    [InlineData("joinRoom")]
    [InlineData("addRoomMember")]
    [InlineData("removeRoomMember")]
    [InlineData("searchMessages")]
    [InlineData("messages")]
    [InlineData("send")]
    [InlineData("edit")]
    [InlineData("delete")]
    public async Task AuthenticatedEndpoints_WithoutToken_ThrowNotAuthenticatedAndSendNoRequest(string action)
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.OK)));
        using var stream = new MemoryStream([1, 2, 3]);

        var ex = await Assert.ThrowsAsync<ApiException>(() => action switch
        {
            "logout" => client.LogoutAsync(TestContext.Current.CancellationToken),
            "users" => client.GetUsersAsync(TestContext.Current.CancellationToken),
            "searchUsers" => client.SearchUsersAsync(new UserSearchRequest("alice"), TestContext.Current.CancellationToken),
            "profile" => client.GetUserProfileAsync("alice", TestContext.Current.CancellationToken),
            "updateProfile" => client.UpdateMyProfileAsync(
                new UpdateProfileRequest("alice", null, null, null, null),
                TestContext.Current.CancellationToken),
            "pinned" => client.GetPinnedUsersAsync(TestContext.Current.CancellationToken),
            "updatePinned" => client.UpdatePinnedUsersAsync(
                new UpdatePinnedUsersRequest(["bob"]),
                TestContext.Current.CancellationToken),
            "uploadAvatar" => client.UploadAvatarAsync("avatar.png", "image/png", stream, TestContext.Current.CancellationToken),
            "deleteAvatar" => client.DeleteAvatarAsync(TestContext.Current.CancellationToken),
            "uploadAttachment" => client.UploadAttachmentAsync("doc.txt", "text/plain", stream, TestContext.Current.CancellationToken),
            "downloadAttachment" => client.DownloadAttachmentAsync(SampleAttachmentId, TestContext.Current.CancellationToken),
            "deleteAttachment" => client.DeleteAttachmentAsync(SampleAttachmentId, TestContext.Current.CancellationToken),
            "toggleReaction" => client.ToggleReactionAsync(
                SampleMessageId,
                new ToggleMessageReactionRequest("👍"),
                TestContext.Current.CancellationToken),
            "contacts" => client.GetContactsAsync(TestContext.Current.CancellationToken),
            "addContact" => client.AddContactAsync(new AddContactRequest("bob"), TestContext.Current.CancellationToken),
            "deleteContact" => client.DeleteContactAsync("bob", TestContext.Current.CancellationToken),
            "rooms" => client.GetRoomsAsync(TestContext.Current.CancellationToken),
            "createRoom" => client.CreateRoomAsync(
                new CreateRoomRequest("general", null, true),
                TestContext.Current.CancellationToken),
            "getRoom" => client.GetRoomAsync(SampleRoomId, TestContext.Current.CancellationToken),
            "joinRoom" => client.JoinRoomAsync(SampleRoomId, TestContext.Current.CancellationToken),
            "addRoomMember" => client.AddRoomMemberAsync(
                SampleRoomId,
                new AddRoomMemberRequest("bob"),
                TestContext.Current.CancellationToken),
            "removeRoomMember" => client.RemoveRoomMemberAsync(SampleRoomId, "bob", TestContext.Current.CancellationToken),
            "searchMessages" => client.SearchMessagesAsync(
                new MessageSearchRequest("hi"),
                TestContext.Current.CancellationToken),
            "messages" => client.GetMessagesAsync("bob", TestContext.Current.CancellationToken),
            "send" => client.SendMessageAsync(new SendMessageRequest("bob", "hi"), TestContext.Current.CancellationToken),
            "edit" => client.EditMessageAsync(SampleMessageId, new EditMessageRequest("hi"), TestContext.Current.CancellationToken),
            "delete" => client.DeleteMessageAsync(SampleMessageId, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });

        Assert.Equal("not_authenticated", ex.Code);
        Assert.Null(ex.StatusCode);
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("register", "request")]
    [InlineData("login", "request")]
    [InlineData("searchUsers", "request")]
    [InlineData("profile", "username")]
    [InlineData("updateProfile", "request")]
    [InlineData("updatePinned", "request")]
    [InlineData("uploadAvatarFileName", "fileName")]
    [InlineData("uploadAvatarContent", "content")]
    [InlineData("uploadAttachmentFileName", "fileName")]
    [InlineData("uploadAttachmentContent", "content")]
    [InlineData("messages", "username")]
    [InlineData("send", "request")]
    [InlineData("edit", "request")]
    public async Task Methods_WithNullArgument_ThrowArgumentNullException(string action, string expectedParam)
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.OK)));
        using var stream = new MemoryStream([1, 2, 3]);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(() => action switch
        {
            "register" => client.RegisterAsync(null!, TestContext.Current.CancellationToken),
            "login" => client.LoginAsync(null!, TestContext.Current.CancellationToken),
            "searchUsers" => client.SearchUsersAsync(null!, TestContext.Current.CancellationToken),
            "profile" => client.GetUserProfileAsync(null!, TestContext.Current.CancellationToken),
            "updateProfile" => client.UpdateMyProfileAsync(null!, TestContext.Current.CancellationToken),
            "updatePinned" => client.UpdatePinnedUsersAsync(null!, TestContext.Current.CancellationToken),
            "uploadAvatarFileName" => client.UploadAvatarAsync(null!, "image/png", stream, TestContext.Current.CancellationToken),
            "uploadAvatarContent" => client.UploadAvatarAsync("avatar.png", "image/png", null!, TestContext.Current.CancellationToken),
            "uploadAttachmentFileName" => client.UploadAttachmentAsync(null!, "text/plain", stream, TestContext.Current.CancellationToken),
            "uploadAttachmentContent" => client.UploadAttachmentAsync("doc.txt", "text/plain", null!, TestContext.Current.CancellationToken),
            "messages" => client.GetMessagesAsync(null!, TestContext.Current.CancellationToken),
            "send" => client.SendMessageAsync(null!, TestContext.Current.CancellationToken),
            "edit" => client.EditMessageAsync(SampleMessageId, null!, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });

        Assert.Equal(expectedParam, ex.ParamName);
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("uploadAvatar", "")]
    [InlineData("uploadAvatar", "   ")]
    [InlineData("uploadAttachment", "")]
    [InlineData("uploadAttachment", "   ")]
    public async Task UploadEndpoints_WithEmptyOrWhitespaceFileNameWhileUnauthenticated_ThrowArgumentExceptionBeforeAuthCheck(
        string action,
        string fileName)
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.OK)));
        using var stream = new MemoryStream([1, 2, 3]);

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => action switch
        {
            "uploadAvatar" => client.UploadAvatarAsync(fileName, "image/png", stream, TestContext.Current.CancellationToken),
            "uploadAttachment" => client.UploadAttachmentAsync(fileName, "text/plain", stream, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });

        Assert.Equal("fileName", ex.ParamName);
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("profile", "")]
    [InlineData("profile", "   ")]
    [InlineData("messages", "")]
    [InlineData("messages", "   ")]
    public async Task UsernameEndpoints_WithEmptyOrWhitespaceWhileUnauthenticated_ThrowArgumentExceptionBeforeAuthCheck(
        string action,
        string username)
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.OK)));

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => action switch
        {
            "profile" => client.GetUserProfileAsync(username, TestContext.Current.CancellationToken),
            "messages" => client.GetMessagesAsync(username, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });

        Assert.Equal("username", ex.ParamName);
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetMessagesAsync_WithEmptyOrWhitespaceUsername_ThrowsArgumentException(string username)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("[]")));

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            client.GetMessagesAsync(username, TestContext.Current.CancellationToken));

        Assert.Equal("username", ex.ParamName);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetUsersAsync_GetsUsersWithBearerToken()
    {
        UserDto[] expected = [new("alice"), new("bob")];
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var users = await client.GetUsersAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal(ApiRoutes.Users, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal(expected, users);
    }

    [Fact]
    public async Task GetUsersAsync_DeserializesOptionalDisplayNameAndAvatarUrlAndIgnoresEmail()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse(
                """[{"username":"alice","displayName":"Alice A","avatarUrl":"/avatars/alice.png","email":"hidden@example.com"},{"username":"bob"}]""")));

        var users = await client.GetUsersAsync(TestContext.Current.CancellationToken);

        Assert.Equal([new UserDto("alice", "Alice A", "/avatars/alice.png"), new UserDto("bob")], users);
        Assert.Null(users[0].Email);
    }

    [Fact]
    public async Task GetUsersAsync_HandlesEmptyArray()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("[]")));

        var users = await client.GetUsersAsync(TestContext.Current.CancellationToken);

        Assert.Empty(users);
    }

    [Fact]
    public async Task SearchUsersAsync_PostsQueryWithBearerAndReturnsUsers()
    {
        UserDto[] expected = [new("alice", "Alice A", "/avatars/alice.png")];
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var users = await client.SearchUsersAsync(
            new UserSearchRequest("alice@example.com"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.UserSearch, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("alice@example.com", body.RootElement.GetProperty("query").GetString());
        Assert.Equal(expected, users);
    }

    [Fact]
    public async Task SearchUsersAsync_HandlesEmptyArray()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("[]")));

        var users = await client.SearchUsersAsync(
            new UserSearchRequest("nobody"),
            TestContext.Current.CancellationToken);

        Assert.Empty(users);
    }

    [Fact]
    public async Task GetUserProfileAsync_EscapesUsernameAndReturnsProfileWithAvatarUrl()
    {
        var expected = new UserProfileDto("Олексій/a", "Oleksii", "oleksii@example.com", "Bio text", "#123456", "/avatars/oleksii.png");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var profile = await client.GetUserProfileAsync("Олексій/a", TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal("/api/users/%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9%2Fa/profile", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal(expected, profile);
        Assert.Null(profile.AvatarData);
    }

    [Fact]
    public async Task GetUserProfileAsync_HandlesNullOptionalFields()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("""{"username":"bob"}""")));

        var profile = await client.GetUserProfileAsync("bob", TestContext.Current.CancellationToken);

        Assert.Equal("bob", profile.Username);
        Assert.Null(profile.DisplayName);
        Assert.Null(profile.Email);
        Assert.Null(profile.Bio);
        Assert.Null(profile.AvatarColor);
        Assert.Null(profile.AvatarUrl);
        Assert.Null(profile.AvatarData);
    }

    [Fact]
    public async Task UpdateMyProfileAsync_PutsCamelCasePayloadWithBearerAndReturnsProfile()
    {
        var request = new UpdateProfileRequest("alice", "Alice New", "alice@example.com", "Updated bio", "#654321")
        {
            AvatarUrl = "/avatars/alice.png"
        };
        var expected = new UserProfileDto("alice", "Alice New", "alice@example.com", "Updated bio", "#654321", "/avatars/alice.png");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.UpdateMyProfileAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Put, handler.LastMethod);
        Assert.Equal(ApiRoutes.MyProfile, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("alice", body.RootElement.GetProperty("username").GetString());
        Assert.Equal("Alice New", body.RootElement.GetProperty("displayName").GetString());
        Assert.Equal("alice@example.com", body.RootElement.GetProperty("email").GetString());
        Assert.Equal("Updated bio", body.RootElement.GetProperty("bio").GetString());
        Assert.Equal("#654321", body.RootElement.GetProperty("avatarColor").GetString());
        Assert.Equal("/avatars/alice.png", body.RootElement.GetProperty("avatarUrl").GetString());
        Assert.False(body.RootElement.TryGetProperty("avatarData", out _));

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task UpdateMyProfileAsync_AllowsNullOptionalFieldsAndOmitsLegacyAvatarData()
    {
        var request = new UpdateProfileRequest(null, null, null, null, null, [1, 2, 3]);
        var expected = new UserProfileDto("alice");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.UpdateMyProfileAsync(request, TestContext.Current.CancellationToken);

        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("username").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("displayName").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("email").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("bio").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("avatarColor").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("avatarUrl").ValueKind);
        Assert.False(body.RootElement.TryGetProperty("avatarData", out _));
        Assert.Equal("alice", result.Username);
        Assert.Null(result.AvatarUrl);
        Assert.Null(result.AvatarData);
    }

    [Fact]
    public async Task GetPinnedUsersAsync_GetsPinnedUsersWithBearer()
    {
        var expected = new PinnedUsersResponse(["bob", "charlie"]);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.GetPinnedUsersAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal(ApiRoutes.MyPinnedUsers, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal(expected.Usernames, result.Usernames);
    }

    [Fact]
    public async Task GetPinnedUsersAsync_HandlesEmptyArray()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("""{"usernames":[]}""")));

        var result = await client.GetPinnedUsersAsync(TestContext.Current.CancellationToken);

        Assert.Empty(result.Usernames);
    }

    [Fact]
    public async Task UpdatePinnedUsersAsync_PutsUsernamesArrayWithBearerAndReturnsResponse()
    {
        var request = new UpdatePinnedUsersRequest(["bob", "charlie"]);
        var expected = new PinnedUsersResponse(["bob", "charlie"]);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.UpdatePinnedUsersAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Put, handler.LastMethod);
        Assert.Equal(ApiRoutes.MyPinnedUsers, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        var sentUsernames = body.RootElement
            .GetProperty("usernames")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();
        Assert.Equal(["bob", "charlie"], sentUsernames);
        Assert.Equal(expected.Usernames, result.Usernames);
    }

    [Fact]
    public async Task UpdatePinnedUsersAsync_AllowsEmptyArray()
    {
        var request = new UpdatePinnedUsersRequest([]);
        var expected = new PinnedUsersResponse([]);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.UpdatePinnedUsersAsync(request, TestContext.Current.CancellationToken);

        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal(0, body.RootElement.GetProperty("usernames").GetArrayLength());
        Assert.Empty(result.Usernames);
    }

    [Fact]
    public async Task UploadAvatarAsync_PostsMultipartFileWithBearerAndReturnsAvatarResponse()
    {
        byte[] payload = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A];
        var expected = new AvatarResponse("/avatars/alice.png");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        using var stream = new MemoryStream(payload);
        var result = await client.UploadAvatarAsync("avatar.png", "image/png", stream, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.MyAvatar, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal("multipart/form-data", handler.LastContentType);
        var part = Assert.Single(handler.LastMultipartParts);
        Assert.Equal("file", part.Name);
        Assert.Equal("avatar.png", part.FileName);
        Assert.Equal("image/png", part.ContentType);
        Assert.Equal(payload, part.Bytes);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UploadAvatarAsync_WithBlankContentType_DefaultsToOctetStream(string contentType)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(new AvatarResponse("/avatars/a.bin"))));

        using var stream = new MemoryStream([1, 2, 3]);
        await client.UploadAvatarAsync("a.bin", contentType, stream, TestContext.Current.CancellationToken);

        var part = Assert.Single(handler.LastMultipartParts);
        Assert.Equal("application/octet-stream", part.ContentType);
    }

    [Fact]
    public async Task UploadAvatarAsync_OnErrorAndNullBody_ThrowsApiException()
    {
        var (errorClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new ErrorResponse("file_too_large", "Avatar exceeds size limit."),
                HttpStatusCode.RequestEntityTooLarge)));
        using var stream1 = new MemoryStream([1, 2]);
        var errorEx = await Assert.ThrowsAsync<ApiException>(() =>
            errorClient.UploadAvatarAsync("big.png", "image/png", stream1, TestContext.Current.CancellationToken));
        Assert.Equal("file_too_large", errorEx.Code);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, errorEx.StatusCode);

        var (nullClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("null")));
        using var stream2 = new MemoryStream([1, 2]);
        var nullEx = await Assert.ThrowsAsync<ApiException>(() =>
            nullClient.UploadAvatarAsync("a.png", "image/png", stream2, TestContext.Current.CancellationToken));
        Assert.Equal("empty_response", nullEx.Code);
        Assert.Equal(HttpStatusCode.OK, nullEx.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.OK)]
    public async Task DeleteAvatarAsync_DeletesMyAvatarRouteWithoutBody(HttpStatusCode status)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(status)));

        await client.DeleteAvatarAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
        Assert.Equal(ApiRoutes.MyAvatar, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Null(handler.LastBody);
    }

    [Fact]
    public async Task DeleteAvatarAsync_OnErrorResponse_ThrowsMappedApiException()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new ErrorResponse("avatar_not_found", "No avatar set."),
                HttpStatusCode.NotFound)));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            client.DeleteAvatarAsync(TestContext.Current.CancellationToken));

        Assert.Equal("avatar_not_found", ex.Code);
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task UploadAttachmentAsync_PostsMultipartFileWithBearerAndReturnsAttachmentDto()
    {
        byte[] payload = [10, 20, 30, 40, 255];
        var expected = new AttachmentDto(
            SampleAttachmentId,
            "notes.pdf",
            "application/pdf",
            payload.Length,
            $"/api/attachments/{SampleAttachmentId:D}",
            $"/api/attachments/{SampleAttachmentId:D}/preview",
            "abc123");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected, HttpStatusCode.Created)));

        using var stream = new MemoryStream(payload);
        var result = await client.UploadAttachmentAsync("notes.pdf", "application/pdf", stream, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Attachments, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal("multipart/form-data", handler.LastContentType);
        var part = Assert.Single(handler.LastMultipartParts);
        Assert.Equal("file", part.Name);
        Assert.Equal("notes.pdf", part.FileName);
        Assert.Equal("application/pdf", part.ContentType);
        Assert.Equal(payload, part.Bytes);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task UploadAttachmentAsync_WithBlankContentType_DefaultsToOctetStream()
    {
        var expected = new AttachmentDto(SampleAttachmentId, "data.bin", "application/octet-stream", 2, "/dl");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        using var stream = new MemoryStream([1, 2]);
        await client.UploadAttachmentAsync("data.bin", "", stream, TestContext.Current.CancellationToken);

        var part = Assert.Single(handler.LastMultipartParts);
        Assert.Equal("application/octet-stream", part.ContentType);
    }

    [Fact]
    public async Task UploadAttachmentAsync_OnErrorAndNullBody_ThrowsApiException()
    {
        var (errorClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new ErrorResponse("unsupported_type", "File type not allowed."),
                HttpStatusCode.BadRequest)));
        using var stream1 = new MemoryStream([1]);
        var errorEx = await Assert.ThrowsAsync<ApiException>(() =>
            errorClient.UploadAttachmentAsync("a.exe", "application/octet-stream", stream1, TestContext.Current.CancellationToken));
        Assert.Equal("unsupported_type", errorEx.Code);
        Assert.Equal(HttpStatusCode.BadRequest, errorEx.StatusCode);

        var (nullClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("null")));
        using var stream2 = new MemoryStream([1]);
        var nullEx = await Assert.ThrowsAsync<ApiException>(() =>
            nullClient.UploadAttachmentAsync("a.txt", "text/plain", stream2, TestContext.Current.CancellationToken));
        Assert.Equal("empty_response", nullEx.Code);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0, 1, 127, 255 })]
    public async Task DownloadAttachmentAsync_GetsAttachmentBytesWithBearer(byte[] expectedBytes)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.BytesResponse(expectedBytes)));

        var bytes = await client.DownloadAttachmentAsync(SampleAttachmentId, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal($"/api/attachments/{SampleAttachmentId:D}", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Null(handler.LastBody);
        Assert.Equal(expectedBytes, bytes);
    }

    [Fact]
    public async Task DownloadAttachmentAsync_OnErrorResponse_ThrowsMappedApiException()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new ErrorResponse("attachment_not_found", "Attachment not found."),
                HttpStatusCode.NotFound)));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            client.DownloadAttachmentAsync(SampleAttachmentId, TestContext.Current.CancellationToken));

        Assert.Equal("attachment_not_found", ex.Code);
        Assert.Equal("Attachment not found.", ex.Message);
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
    }

    [Fact]
    public async Task DownloadAttachmentAsync_OnNetworkErrorOrTimeout_ThrowsApiException()
    {
        var (offlineClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("Offline")));
        var offlineEx = await Assert.ThrowsAsync<ApiException>(() =>
            offlineClient.DownloadAttachmentAsync(SampleAttachmentId, TestContext.Current.CancellationToken));
        Assert.Equal("server_unavailable", offlineEx.Code);

        var (timeoutClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException("Timed out")));
        var timeoutEx = await Assert.ThrowsAsync<ApiException>(() =>
            timeoutClient.DownloadAttachmentAsync(SampleAttachmentId, TestContext.Current.CancellationToken));
        Assert.Equal("timeout", timeoutEx.Code);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.OK)]
    public async Task DeleteAttachmentAsync_DeletesAttachmentRouteWithoutBody(HttpStatusCode status)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(status)));

        await client.DeleteAttachmentAsync(SampleAttachmentId, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
        Assert.Equal($"/api/attachments/{SampleAttachmentId:D}", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Null(handler.LastBody);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ToggleReactionAsync_PostsEmojiWithBearerAndReturnsUpdatedEvent(bool added, int count)
    {
        var expected = new MessageReactionUpdatedEvent(SampleMessageId, "👍", "alice", added, count);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.ToggleReactionAsync(
            SampleMessageId,
            new ToggleMessageReactionRequest("👍"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal($"/api/messages/{SampleMessageId:D}/reactions", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("👍", body.RootElement.GetProperty("emoji").GetString());
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task GetContactsAsync_GetsContactsWithBearerAndHandlesEmptyArray()
    {
        ContactDto[] expected = [new("bob", "Bob B", "/avatars/bob.png"), new("charlie")];
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var contacts = await client.GetContactsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal(ApiRoutes.Contacts, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal(expected, contacts);

        var (emptyClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("[]")));
        Assert.Empty(await emptyClient.GetContactsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AddContactAsync_PostsUsernameWithBearerAndReturnsContact()
    {
        var expected = new ContactDto("bob", "Bob B", "/avatars/bob.png");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected, HttpStatusCode.Created)));

        var result = await client.AddContactAsync(new AddContactRequest("bob"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Contacts, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("bob", body.RootElement.GetProperty("username").GetString());
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.OK)]
    public async Task DeleteContactAsync_EscapesUsernameAndDeletesWithoutBody(HttpStatusCode status)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(status)));

        await client.DeleteContactAsync("Олексій/a", TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
        Assert.Equal("/api/contacts/%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9%2Fa", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Null(handler.LastBody);
    }

    [Fact]
    public async Task DeleteContactAsync_WithNullUsername_ThrowsArgumentNullException()
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent)));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            client.DeleteContactAsync(null!, TestContext.Current.CancellationToken));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetRoomsAsync_GetsRoomsWithBearerAndHandlesEmptyArray()
    {
        var member = new RoomMemberDto("alice", "owner");
        RoomDto[] expected = [new(SampleRoomId, "general", "Main room", "alice", true, SampleTime, [member])];
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var rooms = await client.GetRoomsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal(ApiRoutes.Rooms, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        var room = Assert.Single(rooms);
        Assert.Equal(SampleRoomId, room.Id);
        Assert.Equal("general", room.Name);
        Assert.Equal([member], room.Members ?? []);

        var (emptyClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("[]")));
        Assert.Empty(await emptyClient.GetRoomsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CreateRoomAsync_PostsPayloadWithBearerAndReturnsRoom()
    {
        var expected = new RoomDto(SampleRoomId, "dev", "Dev talk", "alice", false, SampleTime, [new("alice", "owner")]);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected, HttpStatusCode.Created)));

        var result = await client.CreateRoomAsync(
            new CreateRoomRequest("dev", "Dev talk", false),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Rooms, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("dev", body.RootElement.GetProperty("name").GetString());
        Assert.Equal("Dev talk", body.RootElement.GetProperty("description").GetString());
        Assert.False(body.RootElement.GetProperty("isPublic").GetBoolean());
        Assert.Equal(expected.Id, result.Id);
        Assert.Equal(expected.Members, result.Members);
    }

    [Fact]
    public async Task GetRoomAsync_GetsRoomRouteWithBearerAndReturnsRoom()
    {
        var expected = new RoomDto(SampleRoomId, "general", null, "alice", true, SampleTime);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.GetRoomAsync(SampleRoomId, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal($"/api/rooms/{SampleRoomId:D}", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task JoinRoomAsync_PostsEmptyObjectToJoinRouteAndReturnsRoom()
    {
        var expected = new RoomDto(SampleRoomId, "general", null, "alice", true, SampleTime, [new("alice", "member")]);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.JoinRoomAsync(SampleRoomId, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal($"/api/rooms/{SampleRoomId:D}/join", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal(JsonValueKind.Object, body.RootElement.ValueKind);
        Assert.Empty(body.RootElement.EnumerateObject());
        Assert.Equal(expected.Id, result.Id);
        Assert.Equal(expected.Members, result.Members);
    }

    [Fact]
    public async Task AddRoomMemberAsync_PostsUsernameToMembersRouteAndReturnsRoom()
    {
        var expected = new RoomDto(
            SampleRoomId,
            "general",
            null,
            "alice",
            true,
            SampleTime,
            [new("alice", "owner"), new("bob", "member")]);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.AddRoomMemberAsync(
            SampleRoomId,
            new AddRoomMemberRequest("bob"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal($"/api/rooms/{SampleRoomId:D}/members", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("bob", body.RootElement.GetProperty("username").GetString());
        Assert.Equal(expected.Id, result.Id);
        Assert.Equal(expected.Members, result.Members);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.OK)]
    public async Task RemoveRoomMemberAsync_EscapesUsernameAndDeletesMemberRoute(HttpStatusCode status)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(status)));

        await client.RemoveRoomMemberAsync(SampleRoomId, "Олексій/a", TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
        Assert.Equal(
            $"/api/rooms/{SampleRoomId:D}/members/%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9%2Fa",
            handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Null(handler.LastBody);
    }

    [Fact]
    public async Task RemoveRoomMemberAsync_WithNullUsername_ThrowsArgumentNullException()
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent)));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            client.RemoveRoomMemberAsync(SampleRoomId, null!, TestContext.Current.CancellationToken));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task SearchMessagesAsync_PostsSearchRequestWithBearerAndHandlesEmptyArray()
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("[]")));

        var results = await client.SearchMessagesAsync(
            new MessageSearchRequest("hello", "bob", SampleRoomId),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.MessageSearch, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("hello", body.RootElement.GetProperty("query").GetString());
        Assert.Equal("bob", body.RootElement.GetProperty("withUsername").GetString());
        Assert.Equal(SampleRoomId, body.RootElement.GetProperty("roomId").GetGuid());
        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchMessagesAsync_ReturnsMatchedMessages()
    {
        MessageSearchResultDto[] expected =
        [
            new(new MessageDto(SampleMessageId, "alice", "bob", "hello world", SampleTime))
        ];
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var results = await client.SearchMessagesAsync(
            new MessageSearchRequest("hello"),
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, results);
    }

    [Fact]
    public async Task GetMessagesAsync_EscapesUsernameAndReturnsMessages()
    {
        MessageDto[] expected = [new(SampleMessageId, "alice", "a&b=c", "hi", SampleTime)];
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var messages = await client.GetMessagesAsync("a&b=c", TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal("/api/messages?withUsername=a%26b%3Dc", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal(expected, messages);
    }

    [Fact]
    public async Task GetMessagesAsync_ReturnsEmptyArrayAndPreservesEditedAndDeletedFlags()
    {
        var (emptyClient, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("[]")));
        Assert.Empty(await emptyClient.GetMessagesAsync("bob", TestContext.Current.CancellationToken));

        var editedAt = SampleTime.AddMinutes(4);
        MessageDto[] expected = [new(SampleMessageId, "alice", "bob", "gone", SampleTime, editedAt, IsDeleted: true)];
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var messages = await client.GetMessagesAsync("bob", TestContext.Current.CancellationToken);

        Assert.Equal(expected, messages);
    }

    [Fact]
    public async Task SendMessageAsync_PostsPayloadWithBearerAndReturnsMessageDto()
    {
        var expected = new MessageDto(SampleMessageId, "alice", "bob", "hello", SampleTime);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected, HttpStatusCode.Created)));

        var result = await client.SendMessageAsync(new SendMessageRequest("bob", "hello"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Messages, handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("bob", body.RootElement.GetProperty("To").GetString());
        Assert.Equal("hello", body.RootElement.GetProperty("Text").GetString());
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task SendMessageAsync_RoomMessageWithAttachments_PostsRoomIdAndAttachmentIds()
    {
        var attachment = new AttachmentDto(SampleAttachmentId, "pic.png", "image/png", 512, "/dl");
        var expected = new MessageDto(
            SampleMessageId,
            "alice",
            null,
            SampleRoomId,
            null,
            SampleTime,
            Attachments: [attachment]);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected, HttpStatusCode.Created)));

        var result = await client.SendMessageAsync(
            new SendMessageRequest(null, SampleRoomId, null, [SampleAttachmentId]),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.LastMethod);
        Assert.Equal(ApiRoutes.Messages, handler.LastRequestUri?.PathAndQuery);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("To").ValueKind);
        Assert.Equal(SampleRoomId, body.RootElement.GetProperty("roomId").GetGuid());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("Text").ValueKind);
        var sentIds = body.RootElement.GetProperty("attachmentIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();
        Assert.Equal([SampleAttachmentId], sentIds);
        Assert.Equal(SampleRoomId, result.RoomId);
        Assert.Equal([attachment], result.Attachments ?? []);
    }

    [Fact]
    public async Task EditMessageAsync_PatchesMessageRouteAndReturnsUpdatedDto()
    {
        var editedAt = SampleTime.AddMinutes(5);
        var expected = new MessageDto(SampleMessageId, "alice", "bob", "edited", SampleTime, editedAt);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.EditMessageAsync(SampleMessageId, new EditMessageRequest("edited"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Patch, handler.LastMethod);
        Assert.Equal($"/api/messages/{SampleMessageId:D}", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal("edited", body.RootElement.GetProperty("Text").GetString());
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task EditMessageAsync_PreservesIsDeletedFlagFromServerResponse()
    {
        var editedAt = SampleTime.AddMinutes(2);
        var expected = new MessageDto(SampleMessageId, "alice", "bob", "", SampleTime, editedAt, IsDeleted: true);
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.EditMessageAsync(SampleMessageId, new EditMessageRequest("ignored"), TestContext.Current.CancellationToken);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task EditMessageAsync_WithEmptyGuid_SendsAllZerosRoute()
    {
        var expected = new MessageDto(Guid.Empty, "alice", "bob", "edited", SampleTime);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        await client.EditMessageAsync(Guid.Empty, new EditMessageRequest("edited"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Patch, handler.LastMethod);
        Assert.Equal("/api/messages/00000000-0000-0000-0000-000000000000", handler.LastRequestUri?.PathAndQuery);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.OK)]
    public async Task DeleteMessageAsync_DeletesMessageRouteWithoutBody(HttpStatusCode status)
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(status)));

        await client.DeleteMessageAsync(SampleMessageId, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
        Assert.Equal($"/api/messages/{SampleMessageId:D}", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Null(handler.LastBody);
    }

    [Fact]
    public async Task DeleteMessageAsync_WithEmptyGuid_SendsAllZerosRoute()
    {
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent)));

        await client.DeleteMessageAsync(Guid.Empty, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Delete, handler.LastMethod);
        Assert.Equal("/api/messages/00000000-0000-0000-0000-000000000000", handler.LastRequestUri?.PathAndQuery);
    }

    [Fact]
    public async Task DeleteMessageAsync_OnNotFoundErrorResponse_ThrowsMappedApiException()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(
                new ErrorResponse("message_not_found", "Message not found."),
                HttpStatusCode.NotFound)));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            client.DeleteMessageAsync(SampleMessageId, TestContext.Current.CancellationToken));

        Assert.Equal("message_not_found", ex.Code);
        Assert.Equal("Message not found.", ex.Message);
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "<html>502</html>", "text/html")]
    [InlineData(HttpStatusCode.BadRequest, "{bad-json", "application/json")]
    [InlineData(HttpStatusCode.InternalServerError, "", "application/json")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "null", "application/json")]
    public async Task NonSuccessWithUnusableErrorBody_FallsBackToHttpError(
        HttpStatusCode status,
        string content,
        string mediaType)
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse(content, mediaType, status)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("http_error", ex.Code);
        Assert.Equal($"The server returned HTTP {(int)status}.", ex.Message);
        Assert.Equal(status, ex.StatusCode);
    }

    [Fact]
    public async Task NonSuccessEmptyJsonObject_CurrentlyDeserializesNullCodeInsteadOfFallback()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("{}", "application/json", HttpStatusCode.BadRequest)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Null(ex.Code);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
    }

    [Fact]
    public async Task SuccessNoContent_OnBodyEndpoint_ThrowsEmptyResponse()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("empty_response", ex.Code);
        Assert.Equal(HttpStatusCode.NoContent, ex.StatusCode);
    }

    [Fact]
    public async Task SuccessJsonNull_OnBodyEndpoint_ThrowsEmptyResponse()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("null", "application/json")));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("empty_response", ex.Code);
        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
    }

    [Theory]
    [InlineData("", "application/json")]
    [InlineData("{bad-json", "application/json")]
    [InlineData("{}", "application/json")]
    [InlineData("<html>ok</html>", "text/html")]
    public async Task SuccessInvalidOrMismatchedBody_OnArrayEndpoint_ThrowsInvalidResponseWithJsonException(
        string rawBody,
        string mediaType)
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse(rawBody, mediaType)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("invalid_response", ex.Code);
        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
        Assert.IsAssignableFrom<JsonException>(ex.InnerException);
    }

    [Fact]
    public async Task SuccessEmptyJsonObject_OnMessageDtoEndpoint_CurrentlyDeserializesDefaultFields()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.RawResponse("{}", "application/json")));

        var result = await client.SendMessageAsync(
            new SendMessageRequest("bob", "hi"),
            TestContext.Current.CancellationToken);

        Assert.Equal(Guid.Empty, result.Id);
        Assert.Null(result.From);
        Assert.Null(result.RecipientUsername);
        Assert.Equal("", result.To);
        Assert.Null(result.RoomId);
        Assert.Null(result.Content);
        Assert.Equal("", result.Text);
        Assert.Equal(default, result.SentAt);
        Assert.Null(result.EditedAt);
        Assert.False(result.IsDeleted);
        Assert.Null(result.Attachments);
        Assert.Null(result.Reactions);
    }

    [Fact]
    public async Task Timeout_WhenCallerTokenNotCanceled_ThrowsTimeoutApiException()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException("Simulated timeout")));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("timeout", ex.Code);
        Assert.Null(ex.StatusCode);
        Assert.IsAssignableFrom<OperationCanceledException>(ex.InnerException);
    }

    [Fact]
    public async Task TimeoutDuringBodyRead_ThrowsTimeoutApiException()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ThrowingReadContent()
            }));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("timeout", ex.Code);
        Assert.Null(ex.StatusCode);
        Assert.IsAssignableFrom<OperationCanceledException>(ex.InnerException);
    }

    [Fact]
    public async Task TimeoutDuringErrorBodyRead_ThrowsTimeoutApiException()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new ThrowingReadContent()
            }));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("timeout", ex.Code);
        Assert.Null(ex.StatusCode);
        Assert.IsAssignableFrom<OperationCanceledException>(ex.InnerException);
    }

    [Fact]
    public async Task CallerCancellationToken_IsForwardedToHttpMessageHandler()
    {
        using var cts = new CancellationTokenSource();
        var canceledBefore = true;
        var canceledAfter = false;
        var (client, handler) = await CreateAuthenticatedClient((_, ct) =>
        {
            canceledBefore = ct.IsCancellationRequested;
            cts.Cancel();
            canceledAfter = ct.IsCancellationRequested;
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(StubHttpMessageHandler.RawResponse("[]"));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetUsersAsync(cts.Token));

        Assert.False(canceledBefore);
        Assert.True(canceledAfter);
        Assert.True(handler.LastCancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task CallerCancellation_PropagatesOperationCanceledExceptionUnwrapped()
    {
        using var cts = new CancellationTokenSource();
        var (client, _) = await CreateAuthenticatedClient((_, ct) =>
            Task.FromException<HttpResponseMessage>(new OperationCanceledException(ct)));

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetUsersAsync(cts.Token));
    }

    [Fact]
    public async Task HttpRequestException_ThrowsServerUnavailableApiException()
    {
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection refused")));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.GetUsersAsync(TestContext.Current.CancellationToken));

        Assert.Equal("server_unavailable", ex.Code);
        Assert.Null(ex.StatusCode);
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task BaseAddressWithSubpath_CurrentlyStrippedByLeadingSlashInApiRoutes()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == ApiRoutes.Login)
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new AuthResponse("seed-token", "alice")));

            return Task.FromResult(StubHttpMessageHandler.JsonResponse(Array.Empty<UserDto>()));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/uchat/") };
        var client = new ApiClient(httpClient);
        await client.LoginAsync(new LoginRequest("alice", "pw"), TestContext.Current.CancellationToken);
        handler.Reset();

        await client.GetUsersAsync(TestContext.Current.CancellationToken);

        Assert.Equal("http://localhost/api/users", handler.LastRequestUri?.AbsoluteUri);
    }
}