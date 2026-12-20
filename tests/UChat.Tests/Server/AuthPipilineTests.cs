using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Tests.Server;

[Collection("Server")]
public class AuthPipelineTests(UChatServerFactory factory) : IClassFixture<UChatServerFactory>
{
    private static string UniqueUser(string prefix) =>
        $"{prefix}_{Guid.NewGuid():N}"[..16];

    [Fact]
    public async Task Register_Login_Logout_EnforcesSessionLifecycle()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = factory.CreateClient();
        var api = new ApiClient(http);
        var username = UniqueUser("alice");

        var registered = await api.RegisterAsync(new RegisterRequest(username, "StrongPass!1"), ct);
        Assert.Equal(username, registered.Username);
        Assert.False(string.IsNullOrWhiteSpace(registered.Token));
        Assert.Equal(registered.Token, api.GetAccessToken());

        var duplicate = await Assert.ThrowsAsync<ApiException>(() =>
            api.RegisterAsync(new RegisterRequest(username, "AnotherPass!2"), ct));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("username_taken", duplicate.Code);

        var loggedIn = await api.LoginAsync(new LoginRequest(username, "StrongPass!1"), ct);
        Assert.False(string.IsNullOrWhiteSpace(loggedIn.Token));

        var wrongPass = await Assert.ThrowsAsync<ApiException>(() =>
            api.LoginAsync(new LoginRequest(username, "WrongPass"), ct));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPass.StatusCode);
        Assert.Equal("invalid_credentials", wrongPass.Code);

        var unknownUser = await Assert.ThrowsAsync<ApiException>(() =>
            api.LoginAsync(new LoginRequest(UniqueUser("ghost"), "WrongPass"), ct));
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Equal("invalid_credentials", unknownUser.Code);

        var staleToken = loggedIn.Token;
        await api.LogoutAsync(ct);
        Assert.Null(api.GetAccessToken());

        using var replay = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.Logout);
        replay.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleToken);
        using var replayResponse = await http.SendAsync(replay, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, replayResponse.StatusCode);

        var error = await replayResponse.Content.ReadFromJsonAsync<ErrorResponse>(ct);
        Assert.Equal("unauthorized", error?.Code);
    }

    [Fact]
    public async Task HubNegotiate_WithValidBearerToken_ReturnsOk()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = factory.CreateClient();
        var api = new ApiClient(http);

        var auth = await api.RegisterAsync(new RegisterRequest(UniqueUser("hub"), "StrongPass!1"), ct);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoutes.ChatHub}/negotiate");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        using var response = await http.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("", "StrongPass!1")]
    [InlineData("   ", "StrongPass!1")]
    [InlineData("validuser", "")]
    public async Task Register_WithEmptyFields_Returns400ValidationError(string username, string password)
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = factory.CreateClient();
        var api = new ApiClient(http);

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            api.RegisterAsync(new RegisterRequest(username, password), ct));
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal("validation_error", ex.Code);
    }

    [Theory]
    [InlineData("GET", "/api/users", null)]
    [InlineData("POST", "/api/auth/logout", "not-a-valid-hex-token")]
    [InlineData("POST", "/hubs/chat/negotiate", "0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task ProtectedRoutes_WithoutValidBearerToken_Return401WithErrorBody(
        string method, string route, string? token)
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = factory.CreateClient();

        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await http.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(ct);
        Assert.Equal("unauthorized", error?.Code);
    }
}