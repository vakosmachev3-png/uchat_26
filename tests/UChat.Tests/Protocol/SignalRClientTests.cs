using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Protocol.SignalR;
using Xunit;

namespace UChat.Tests.Protocol;

public sealed class SignalRClientTests
{
    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(5);
    private static readonly Guid SampleMessageId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset SampleTime = new(2026, 12, 17, 12, 0, 0, TimeSpan.FromHours(2));

    private sealed class TestHub : Hub
    {
    }

    private sealed class ConnectionTracker
    {
        private HttpContext? _active;

        public void SetActive(HttpContext context) => Volatile.Write(ref _active, context);

        public void Clear(HttpContext context) =>
            Interlocked.CompareExchange(ref _active, null, context);

        public bool AbortActive()
        {
            var context = Volatile.Read(ref _active);
            if (context is null)
                return false;

            context.Abort();
            return true;
        }
    }

    private sealed class TestSignalRHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ConcurrentQueue<string?> _observedAuthHeaders;
        private readonly ConnectionTracker _connectionTracker;

        public Uri BaseAddress { get; }
        public IHubContext<TestHub> HubContext => _app.Services.GetRequiredService<IHubContext<TestHub>>();

        private TestSignalRHost(
            WebApplication app,
            Uri baseAddress,
            ConcurrentQueue<string?> observedAuthHeaders,
            ConnectionTracker connectionTracker)
        {
            _app = app;
            BaseAddress = baseAddress;
            _observedAuthHeaders = observedAuthHeaders;
            _connectionTracker = connectionTracker;
        }

        public static async Task<TestSignalRHost> StartAsync(
            bool requireBearerToken = false,
            CancellationToken cancellationToken = default)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(SignalRClientTests).Assembly.FullName
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSignalR();

            var app = builder.Build();
            var observed = new ConcurrentQueue<string?>();
            var tracker = new ConnectionTracker();

            app.UseWebSockets();

            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments(ApiRoutes.ChatHub))
                {
                    var auth = context.Request.Headers.Authorization.ToString();
                    observed.Enqueue(string.IsNullOrEmpty(auth) ? null : auth);

                    if (requireBearerToken && string.IsNullOrEmpty(auth))
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }

                    var isPersistentConnection =
                        context.WebSockets.IsWebSocketRequest ||
                        (context.Request.Path == ApiRoutes.ChatHub
                         && context.Request.Query.ContainsKey("id")
                         && HttpMethods.IsGet(context.Request.Method));

                    if (isPersistentConnection)
                    {
                        tracker.SetActive(context);
                        try
                        {
                            await next();
                        }
                        finally
                        {
                            tracker.Clear(context);
                        }
                        return;
                    }
                }

                await next();
            });

            app.MapHub<TestHub>(ApiRoutes.ChatHub);
            await app.StartAsync(cancellationToken);

            var addresses = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses;

            return new TestSignalRHost(app, new Uri(addresses.First()), observed, tracker);
        }

        public string?[] GetObservedAuthHeaders() => _observedAuthHeaders.ToArray();

        public void ClearObservedAuthHeaders() => _observedAuthHeaders.Clear();

        public bool AbortActiveConnection() => _connectionTracker.AbortActive();

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static ApiClient CreateApiClient(string loginToken = "signalr-token")
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.PathAndQuery == ApiRoutes.Login)
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new AuthResponse(loginToken, "alice")));
            if (req.RequestUri?.PathAndQuery == ApiRoutes.Logout)
                return Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent));
            return Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NotFound));
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        return new ApiClient(httpClient);
    }

    [Fact]
    public void Constructor_ThrowsWhenServerAddressIsNull()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => new SignalRClient(null!, CreateApiClient()));
        Assert.Equal("serverAddress", ex.ParamName);
    }

    [Fact]
    public void Constructor_ThrowsWhenApiClientIsNull()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => new SignalRClient(new Uri("http://localhost"), null!));
        Assert.Equal("apiClient", ex.ParamName);
    }

    [Fact]
    public async Task NewClient_HasDisconnectedState()
    {
        await using var client = new SignalRClient(new Uri("http://localhost"), CreateApiClient());
        Assert.Equal(HubConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task StartAsync_ReadsAccessTokenDynamicallyAcrossLoginAndLogout()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(requireBearerToken: true, cancellationToken: ct);
        var apiClient = CreateApiClient("signalr-token");
        await using var client = new SignalRClient(host.BaseAddress, apiClient);

        // 1. Before login: sends no Authorization header -> 401
        var beforeLoginEx = await Assert.ThrowsAsync<HttpRequestException>(() => client.StartAsync(ct));
        Assert.Equal(HttpStatusCode.Unauthorized, beforeLoginEx.StatusCode);
        Assert.Contains(host.GetObservedAuthHeaders(), h => h is null);

        // 2. After login: sends Bearer token and connects
        host.ClearObservedAuthHeaders();
        await apiClient.LoginAsync(new LoginRequest("alice", "pw"), ct);
        await client.StartAsync(ct);

        Assert.Equal(HubConnectionState.Connected, client.State);
        var afterLoginHeaders = host.GetObservedAuthHeaders();
        Assert.NotEmpty(afterLoginHeaders);
        Assert.All(afterLoginHeaders, h => Assert.Equal("Bearer signalr-token", h));

        // 3. After stop + logout: sends no stale token -> 401
        await client.StopAsync(ct);
        await apiClient.LogoutAsync(ct);
        host.ClearObservedAuthHeaders();

        var afterLogoutEx = await Assert.ThrowsAsync<HttpRequestException>(() => client.StartAsync(ct));
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogoutEx.StatusCode);
        var afterLogoutHeaders = host.GetObservedAuthHeaders();
        Assert.Contains(afterLogoutHeaders, h => h is null);
        Assert.DoesNotContain(afterLogoutHeaders, h => h == "Bearer signalr-token");
    }

    [Fact]
    public async Task Events_DeliverReceiveUpdateAndDeletePayloads()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var receivedTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var updatedTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletedTcs = new TaskCompletionSource<MessageDeletedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        client.MessageReceived += msg => receivedTcs.TrySetResult(msg);
        client.MessageUpdated += msg => updatedTcs.TrySetResult(msg);
        client.MessageDeleted += evt => deletedTcs.TrySetResult(evt);

        await client.StartAsync(ct);

        var sent = new MessageDto(SampleMessageId, "alice", "bob", "hello", SampleTime);
        var updated = sent with { Text = "edited", EditedAt = SampleTime.AddMinutes(3) };
        var deleted = new MessageDeletedEvent(SampleMessageId);

        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", sent, ct);
        await host.HubContext.Clients.All.SendAsync("MessageUpdated", updated, ct);
        await host.HubContext.Clients.All.SendAsync("MessageDeleted", deleted, ct);

        Assert.Equal(sent, await receivedTcs.Task.WaitAsync(EventTimeout, ct));
        Assert.Equal(updated, await updatedTcs.Task.WaitAsync(EventTimeout, ct));
        Assert.Equal(deleted, await deletedTcs.Task.WaitAsync(EventTimeout, ct));
    }

    [Fact]
    public async Task Events_WithNoSubscribers_DoNotThrowAndKeepConnectionHealthy()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        await client.StartAsync(ct);

        var msg = new MessageDto(SampleMessageId, "alice", "bob", "hello", SampleTime);
        var updated = msg with { Text = "edited", EditedAt = SampleTime.AddMinutes(1) };
        var deleted = new MessageDeletedEvent(SampleMessageId);

        // Phase 1: ReceiveMessage has no subscribers; MessageUpdated confirms delivery completed
        var updatedBarrier = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        void BarrierHandler(MessageDto m)
        {
            if (m.Id == updated.Id && m.EditedAt == updated.EditedAt)
                updatedBarrier.TrySetResult(m);
        }

        client.MessageUpdated += BarrierHandler;
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", msg, ct);
        await host.HubContext.Clients.All.SendAsync("MessageUpdated", updated, ct);
        Assert.Equal(updated, await updatedBarrier.Task.WaitAsync(EventTimeout, ct));
        client.MessageUpdated -= BarrierHandler;

        // Phase 2: MessageUpdated and MessageDeleted have no subscribers; filter sentinel by distinct Id
        var sentinel = msg with { Id = Guid.NewGuid(), Text = "sentinel" };
        var sentinelTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MessageReceived += m =>
        {
            if (m.Id == sentinel.Id)
                sentinelTcs.TrySetResult(m);
        };

        await host.HubContext.Clients.All.SendAsync("MessageUpdated", updated, ct);
        await host.HubContext.Clients.All.SendAsync("MessageDeleted", deleted, ct);
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", sentinel, ct);

        Assert.Equal(sentinel, await sentinelTcs.Task.WaitAsync(EventTimeout, ct));
    }

    [Fact]
    public async Task MessageReceived_DeliversToMultipleSubscribers_AndStopsAfterUnsubscribe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var firstCalls = new ConcurrentQueue<MessageDto>();
        var secondCalls = new ConcurrentQueue<MessageDto>();
        var firstMsgReceivedBy1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstMsgReceivedBy2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondMsgReceivedBy2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void Handler1(MessageDto m)
        {
            firstCalls.Enqueue(m);
            firstMsgReceivedBy1.TrySetResult();
        }

        void Handler2(MessageDto m)
        {
            secondCalls.Enqueue(m);
            if (m.Text == "first")
                firstMsgReceivedBy2.TrySetResult();
            else if (m.Text == "second")
                secondMsgReceivedBy2.TrySetResult();
        }

        client.MessageReceived += Handler1;
        client.MessageReceived += Handler2;

        await client.StartAsync(ct);

        var first = new MessageDto(SampleMessageId, "alice", "bob", "first", SampleTime);
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", first, ct);
        await Task.WhenAll(firstMsgReceivedBy1.Task, firstMsgReceivedBy2.Task).WaitAsync(EventTimeout, ct);

        client.MessageReceived -= Handler1;

        var second = first with { Id = Guid.NewGuid(), Text = "second" };
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", second, ct);
        await secondMsgReceivedBy2.Task.WaitAsync(EventTimeout, ct);

        Assert.Single(firstCalls);
        Assert.Equal(["first", "second"], secondCalls.Select(m => m.Text));
    }

    [Fact]
    public async Task StopAsync_DisconnectsAndRaisesClosedWithNullException()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var closedTcs = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Closed += ex => closedTcs.TrySetResult(ex);

        await client.StartAsync(ct);
        await client.StopAsync(ct);

        Assert.Equal(HubConnectionState.Disconnected, client.State);
        Assert.Null(await closedTcs.Task.WaitAsync(EventTimeout, ct));
    }

    [Fact]
    public async Task HardConnectionAbort_TriggersReconnectingAndReconnected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var reconnectingTcs = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnectedTcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Reconnecting += ex => reconnectingTcs.TrySetResult(ex);
        client.Reconnected += id => reconnectedTcs.TrySetResult(id);

        await client.StartAsync(ct);
        Assert.True(host.AbortActiveConnection());

        await reconnectingTcs.Task.WaitAsync(EventTimeout, ct);
        var newConnectionId = await reconnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        Assert.False(string.IsNullOrWhiteSpace(newConnectionId));
        Assert.Equal(HubConnectionState.Connected, client.State);
    }

    [Fact]
    public async Task StartAsync_WhenTokenAlreadyCanceled_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await using var host = await TestSignalRHost.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.StartAsync(cts.Token));
    }

    [Fact]
    public async Task DisposeAsync_WhenNeverStarted_Succeeds()
    {
        var client = new SignalRClient(new Uri("http://localhost"), CreateApiClient());
        await client.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_WhenConnected_DisconnectsAndIsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        await client.StartAsync(ct);
        await client.DisposeAsync();
        await client.DisposeAsync();

        Assert.Equal(HubConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task StartAsync_AfterDisposeAsync_ThrowsObjectDisposedException()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        await client.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.StartAsync(ct));
    }
}