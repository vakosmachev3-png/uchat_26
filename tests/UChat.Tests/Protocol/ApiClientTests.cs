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
    [InlineData("profile")]
    [InlineData("updateProfile")]
    [InlineData("pinned")]
    [InlineData("updatePinned")]
    [InlineData("messages")]
    [InlineData("send")]
    [InlineData("edit")]
    [InlineData("delete")]
    public async Task AuthenticatedEndpoints_WithoutToken_ThrowNotAuthenticatedAndSendNoRequest(string action)
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.OK)));

        var ex = await Assert.ThrowsAsync<ApiException>(() => action switch
        {
            "logout" => client.LogoutAsync(TestContext.Current.CancellationToken),
            "users" => client.GetUsersAsync(TestContext.Current.CancellationToken),
            "profile" => client.GetUserProfileAsync("alice", TestContext.Current.CancellationToken),
            "updateProfile" => client.UpdateMyProfileAsync(
                new UpdateProfileRequest("alice", null, null, null, null, null),
                TestContext.Current.CancellationToken),
            "pinned" => client.GetPinnedUsersAsync(TestContext.Current.CancellationToken),
            "updatePinned" => client.UpdatePinnedUsersAsync(
                new UpdatePinnedUsersRequest(["bob"]),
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
    [InlineData("profile", "username")]
    [InlineData("updateProfile", "request")]
    [InlineData("updatePinned", "request")]
    [InlineData("messages", "username")]
    [InlineData("send", "request")]
    [InlineData("edit", "request")]
    public async Task Methods_WithNullArgument_ThrowArgumentNullException(string action, string expectedParam)
    {
        var (client, handler) = CreateClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.OK)));

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(() => action switch
        {
            "register" => client.RegisterAsync(null!, TestContext.Current.CancellationToken),
            "login" => client.LoginAsync(null!, TestContext.Current.CancellationToken),
            "profile" => client.GetUserProfileAsync(null!, TestContext.Current.CancellationToken),
            "updateProfile" => client.UpdateMyProfileAsync(null!, TestContext.Current.CancellationToken),
            "updatePinned" => client.UpdatePinnedUsersAsync(null!, TestContext.Current.CancellationToken),
            "messages" => client.GetMessagesAsync(null!, TestContext.Current.CancellationToken),
            "send" => client.SendMessageAsync(null!, TestContext.Current.CancellationToken),
            "edit" => client.EditMessageAsync(SampleMessageId, null!, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });

        Assert.Equal(expectedParam, ex.ParamName);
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
    public async Task GetUsersAsync_DeserializesOptionalDisplayNameAndEmail()
    {
        UserDto[] expected =
        [
            new("alice", "Alice A", "alice@example.com"),
            new("bob")
        ];
        var (client, _) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var users = await client.GetUsersAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, users);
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
    public async Task GetUserProfileAsync_EscapesUsernameAndReturnsProfileWithAvatarData()
    {
        byte[] avatar = [1, 2, 3, 255];
        var expected = new UserProfileDto("Олексій/a", "Oleksii", "oleksii@example.com", "Bio text", "#123456", avatar);
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var profile = await client.GetUserProfileAsync("Олексій/a", TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Get, handler.LastMethod);
        Assert.Equal("/api/users/%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9%2Fa/profile", handler.LastRequestUri?.PathAndQuery);
        Assert.Equal("Bearer seed-token", handler.LastAuthHeader);
        Assert.Equal(expected.Username, profile.Username);
        Assert.Equal(expected.DisplayName, profile.DisplayName);
        Assert.Equal(expected.Email, profile.Email);
        Assert.Equal(expected.Bio, profile.Bio);
        Assert.Equal(expected.AvatarColor, profile.AvatarColor);
        Assert.Equal(expected.AvatarData, profile.AvatarData);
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
        Assert.Null(profile.AvatarData);
    }

    [Fact]
    public async Task UpdateMyProfileAsync_PutsCamelCasePayloadWithBearerAndReturnsProfile()
    {
        byte[] avatar = [9, 8, 7, 250];
        var request = new UpdateProfileRequest("alice", "Alice New", "alice@example.com", "Updated bio", "#654321", avatar);
        var expected = new UserProfileDto("alice", "Alice New", "alice@example.com", "Updated bio", "#654321", avatar);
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
        Assert.Equal(Convert.ToBase64String(avatar), body.RootElement.GetProperty("avatarData").GetString());

        Assert.Equal(expected.Username, result.Username);
        Assert.Equal(expected.DisplayName, result.DisplayName);
        Assert.Equal(expected.Email, result.Email);
        Assert.Equal(expected.Bio, result.Bio);
        Assert.Equal(expected.AvatarColor, result.AvatarColor);
        Assert.Equal(expected.AvatarData, result.AvatarData);
    }

    [Fact]
    public async Task UpdateMyProfileAsync_AllowsNullOptionalFieldsAndAvatarData()
    {
        var request = new UpdateProfileRequest("alice", null, null, null, null, null);
        var expected = new UserProfileDto("alice");
        var (client, handler) = await CreateAuthenticatedClient((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(expected)));

        var result = await client.UpdateMyProfileAsync(request, TestContext.Current.CancellationToken);

        Assert.NotNull(handler.LastBody);
        using var body = JsonDocument.Parse(handler.LastBody);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("displayName").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("email").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("bio").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("avatarColor").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("avatarData").ValueKind);
        Assert.Equal("alice", result.Username);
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
        Assert.Equal("bob", body.RootElement.GetProperty("to").GetString());
        Assert.Equal("hello", body.RootElement.GetProperty("text").GetString());
        Assert.Equal(expected, result);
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
        Assert.Equal("edited", body.RootElement.GetProperty("text").GetString());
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
        Assert.Null(result.To);
        Assert.Null(result.Text);
        Assert.Equal(default, result.SentAt);
        Assert.Null(result.EditedAt);
        Assert.False(result.IsDeleted);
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