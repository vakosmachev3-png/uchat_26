using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Tests.Protocol;

namespace UChat.Tests.Security;

// The existing UChatServerFactory temporarily sets a process-wide UCHAT_PORT.
[CollectionDefinition("Secret audit", DisableParallelization = true)]
public sealed class SecretAuditCollection { }

[Collection("Secret audit")]
public sealed class SecretHygieneAuditTests
{
    // Synthetic markers only. No account data or persistent token is needed
    private const string Password = "qa26-password+/&?=";
    private const string Token = "qa26-session.ABC+=";
    // Decodes URL-escaped text and verifies that neither password nor session markers appear
    private static void AssertNoCredentials(string value)
    {
        string decoded = Uri.UnescapeDataString(value);
        Assert.False(decoded.Contains("qa26-password", StringComparison.OrdinalIgnoreCase),
            "Password marker found in a request target or log.");
        Assert.False(decoded.Contains("qa26-session", StringComparison.OrdinalIgnoreCase),
            "Session marker found in a request target or log.");
    }
    // Verifies all ApiClient requests keep passwords in JSON bodies, tokens in Bearer headers, and secrets out of URLs
    [Fact]
    public async Task Client_Uses_Json_And_Bearer_Without_Secrets_In_Request_Targets()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var message = new MessageDto(id, "alice", "bob", "hello", DateTimeOffset.UtcNow);
        // Only responses are simulated. The actual ApiClient creates every outgoing request
        using var handler = new StubHttpMessageHandler(async (request, cancellation) =>
        {
            var uri = request.RequestUri!;
            AssertNoCredentials(uri.AbsoluteUri);
            if (uri.AbsolutePath is ApiRoutes.Register or ApiRoutes.Login)
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Null(request.Headers.Authorization);
                Assert.Empty(uri.Query);
                Assert.Equal("application/json", request.Content?.Headers.ContentType?.MediaType);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellation));
                Assert.True(body.RootElement.GetProperty("password").GetString() == Password);
                return StubHttpMessageHandler.JsonResponse(new AuthResponse(Token, "alice"));
            }

            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.True(request.Headers.Authorization?.Parameter == Token);
            var expectedQuery = request.Method == HttpMethod.Get && uri.AbsolutePath == ApiRoutes.Messages
                ? "?withUsername=bob%26x%3D1" : "";
            Assert.Equal(expectedQuery, uri.Query);
            if (request.Content != null)
                AssertNoCredentials(await request.Content.ReadAsStringAsync(cancellation));

            if (uri.AbsolutePath == ApiRoutes.Users)
                return StubHttpMessageHandler.JsonResponse(Array.Empty<UserDto>());
            if (uri.AbsolutePath == ApiRoutes.Messages && request.Method == HttpMethod.Get)
                return StubHttpMessageHandler.JsonResponse(new[] { message });
            if (uri.AbsolutePath == ApiRoutes.Logout || request.Method == HttpMethod.Delete)
                return StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent);
            return StubHttpMessageHandler.JsonResponse(message);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        var client = new ApiClient(http);
        await client.RegisterAsync(new("alice", Password), ct);
        await client.LoginAsync(new("alice", Password), ct);
        await client.GetUsersAsync(ct);
        await client.GetMessagesAsync("bob&x=1", ct);
        await client.SendMessageAsync(new("bob", "hello"), ct);
        await client.EditMessageAsync(id, new("updated"), ct);
        await client.DeleteMessageAsync(id, ct);
        await client.LogoutAsync(ct);
        Assert.Null(client.GetAccessToken());
        Assert.Equal(8, handler.CallCount);
    }
    //Ensures ApiException output from failed auth and server error responses never leaks credentials
    [Fact]
    public async Task Failed_Auth_And_Server_Errors_Do_Not_Leak_Credentials_In_Exceptions()
    {
        var ct = TestContext.Current.CancellationToken;
        using var handler = new StubHttpMessageHandler((request, _) =>
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;

            if (path == ApiRoutes.Register)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent(
                        """{"code":"invalid_credentials","message":"Invalid username or password."}""",
                        Encoding.UTF8,
                        "application/json")
                });
            }

            if (path == ApiRoutes.Login)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new AuthResponse(Token, "alice")));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("Unexpected server error", Encoding.UTF8, "text/plain")
            });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        var client = new ApiClient(http);

        var authError = await Assert.ThrowsAsync<ApiException>(
            () => client.RegisterAsync(new RegisterRequest("alice", Password), ct));
        AssertNoCredentials(authError.ToString());

        await client.LoginAsync(new LoginRequest("alice", Password), ct);

        var serverError = await Assert.ThrowsAsync<ApiException>(
            () => client.GetUsersAsync(ct));
        AssertNoCredentials(serverError.ToString());
    }
    // Confirms ASP.NET Core request logs capture endpoint paths without recording bodies or Authorization headers
    [Fact]
    public async Task Server_Diagnostics_Exclude_Body_And_Authorization_Header()
    {
        var logs = new AuditLog();
        using var factory = new UChatServerFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
        {
            // Request logs must be observable, otherwise the absence check is meaningless
            logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information);
            logging.AddProvider(logs);
        }));
        using var http = host.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        using var health = await http.GetAsync("/health", ct);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        // Audit transport logging even on 401/404. This does not certify unmerged handlers.
        using var login = await http.PostAsJsonAsync(ApiRoutes.Login, new LoginRequest("qa26", Password), ct);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        using var history = await http.GetAsync(ApiRoutes.Convo("bob"), ct);
        using var send = await http.PostAsJsonAsync(ApiRoutes.Messages, new SendMessageRequest("bob", "hello"), ct);
        using var logout = await http.PostAsync(ApiRoutes.Logout, null, ct);

        Assert.Contains(logs.Messages, line => line.Contains(ApiRoutes.Login));
        Assert.Contains(logs.Messages, line => line.Contains(ApiRoutes.Messages));
        Assert.Contains(logs.Messages, line => line.Contains(ApiRoutes.Logout));
        Assert.All(logs.Messages, AssertNoCredentials);
    }
    private sealed class AuditLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        // Returns this shared logger instance for every log category.
        public ILogger CreateLogger(string categoryName) => this;
        //Enables capturing log entries at all severity levels
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<T>(T state) where T : notnull => null;
        public void Dispose() { }

        public void Log<T>(LogLevel level, EventId id, T state, Exception? error, Func<T, Exception?, string> format)
            => Messages.Enqueue(format(state, error) + error);
    }
}