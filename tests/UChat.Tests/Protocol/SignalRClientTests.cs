using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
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

    private sealed class ConnectionLog
    {
        private readonly object _gate = new();
        private readonly List<string> _connectionIds = [];
        private readonly List<(int TargetCount, TaskCompletionSource Tcs)> _waiters = [];

        public void Record(string connectionId)
        {
            List<TaskCompletionSource>? completed = null;
            lock (_gate)
            {
                _connectionIds.Add(connectionId);
                for (var i = _waiters.Count - 1; i >= 0; i--)
                {
                    if (_connectionIds.Count >= _waiters[i].TargetCount)
                    {
                        completed ??= [];
                        completed.Add(_waiters[i].Tcs);
                        _waiters.RemoveAt(i);
                    }
                }
            }

            if (completed is null)
                return;

            foreach (var tcs in completed)
                tcs.TrySetResult();
        }

        public string[] Snapshot()
        {
            lock (_gate)
                return [.. _connectionIds];
        }

        public Task WaitForCountAsync(int count, TimeSpan timeout, CancellationToken cancellationToken)
        {
            TaskCompletionSource tcs;
            lock (_gate)
            {
                if (_connectionIds.Count >= count)
                    return Task.CompletedTask;

                tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add((count, tcs));
            }

            return tcs.Task.WaitAsync(timeout, cancellationToken);
        }
    }

    private sealed class RejectState
    {
        private volatile bool _rejectConnections;

        public bool RejectConnections
        {
            get => _rejectConnections;
            set => _rejectConnections = value;
        }
    }

    private sealed class TestHub(ConnectionLog log) : Hub
    {
        public override Task OnConnectedAsync()
        {
            log.Record(Context.ConnectionId);
            return base.OnConnectedAsync();
        }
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
        private readonly ConnectionLog _connectionLog;
        private readonly RejectState _rejectState;

        public Uri BaseAddress { get; }
        public IHubContext<TestHub> HubContext => _app.Services.GetRequiredService<IHubContext<TestHub>>();

        private TestSignalRHost(
            WebApplication app,
            Uri baseAddress,
            ConcurrentQueue<string?> observedAuthHeaders,
            ConnectionTracker connectionTracker,
            ConnectionLog connectionLog,
            RejectState rejectState)
        {
            _app = app;
            BaseAddress = baseAddress;
            _observedAuthHeaders = observedAuthHeaders;
            _connectionTracker = connectionTracker;
            _connectionLog = connectionLog;
            _rejectState = rejectState;
        }

        public static async Task<TestSignalRHost> StartAsync(
            bool requireBearerToken = false,
            bool mapHub = true,
            CancellationToken cancellationToken = default)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(SignalRClientTests).Assembly.FullName
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var connectionLog = new ConnectionLog();
            var rejectState = new RejectState();
            builder.Services.AddSingleton(connectionLog);
            builder.Services.AddSignalR();

            var app = builder.Build();
            var observed = new ConcurrentQueue<string?>();
            var tracker = new ConnectionTracker();

            app.UseWebSockets();

            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments(ApiRoutes.ChatHub))
                {
                    if (rejectState.RejectConnections)
                    {
                        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                        return;
                    }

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

            if (mapHub)
                app.MapHub<TestHub>(ApiRoutes.ChatHub);

            await app.StartAsync(cancellationToken);

            var addresses = app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses;

            return new TestSignalRHost(app, new Uri(addresses.First()), observed, tracker, connectionLog, rejectState);
        }

        public string?[] GetObservedAuthHeaders() => _observedAuthHeaders.ToArray();

        public void ClearObservedAuthHeaders() => _observedAuthHeaders.Clear();

        public string[] GetConnectionIds() => _connectionLog.Snapshot();

        public Task WaitForConnectedCountAsync(int count, TimeSpan timeout, CancellationToken cancellationToken) =>
            _connectionLog.WaitForCountAsync(count, timeout, cancellationToken);

        public void SetRejectConnections(bool reject) => _rejectState.RejectConnections = reject;

        public bool AbortActiveConnection() => _connectionTracker.AbortActive();

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static ApiClient CreateApiClient(Func<string> loginTokenFactory)
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.PathAndQuery == ApiRoutes.Login)
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new AuthResponse(loginTokenFactory(), "alice")));
            if (req.RequestUri?.PathAndQuery == ApiRoutes.Logout)
                return Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NoContent));
            return Task.FromResult(StubHttpMessageHandler.EmptyResponse(HttpStatusCode.NotFound));
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        return new ApiClient(httpClient);
    }

    private static ApiClient CreateApiClient(string loginToken = "signalr-token") =>
        CreateApiClient(() => loginToken);

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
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
    public void Constructor_ThrowsWhenServerAddressIsRelative()
    {
        var relative = new Uri("/chat", UriKind.Relative);
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new SignalRClient(relative, CreateApiClient()));
        Assert.Equal("baseUri", ex.ParamName);
    }

    [Fact]
    public async Task Constructor_WithSubpathInServerAddress_StripsSubpathBecauseChatHubStartsWithSlash()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        var withSubpath = new Uri(host.BaseAddress, "/v1/");
        await using var client = new SignalRClient(withSubpath, CreateApiClient());

        await client.StartAsync(ct);

        Assert.Equal(HubConnectionState.Connected, client.State);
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
    public async Task StartAsync_WhenServerUnreachable_ThrowsAndStaysDisconnected()
    {
        var ct = TestContext.Current.CancellationToken;
        var unreachable = new Uri($"http://127.0.0.1:{GetFreePort()}");
        await using var client = new SignalRClient(unreachable, CreateApiClient());

        await Assert.ThrowsAnyAsync<Exception>(() => client.StartAsync(ct));

        Assert.Equal(HubConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task StartAsync_WhenHubRouteMissing_ThrowsAndStaysDisconnected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(mapHub: false, cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.StartAsync(ct));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        Assert.Equal(HubConnectionState.Disconnected, client.State);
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
    public async Task Events_DeliverReactionUpdatedAndRoomCreatedOrUpdatedPayloads()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var reactions = new ConcurrentQueue<MessageReactionUpdatedEvent>();
        var reactionsDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var roomTcs = new TaskCompletionSource<RoomCreatedOrUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        client.MessageReactionUpdated += evt =>
        {
            reactions.Enqueue(evt);
            if (reactions.Count == 2)
                reactionsDone.TrySetResult();
        };
        client.RoomCreatedOrUpdated += evt => roomTcs.TrySetResult(evt);

        await client.StartAsync(ct);

        var addedReaction = new MessageReactionUpdatedEvent(SampleMessageId, "👍", "alice", true, 1);
        var removedReaction = new MessageReactionUpdatedEvent(SampleMessageId, "👍", "alice", false, 0);
        var roomId = Guid.Parse("22222222-3333-4444-5555-666666666666");
        var roomEvent = new RoomCreatedOrUpdatedEvent(
            new RoomDto(roomId, "general", "Main room", "alice", true, SampleTime, [new("alice", "owner"), new("bob", "member")]));

        await host.HubContext.Clients.All.SendAsync(SignalREvents.MessageReactionUpdated, addedReaction, ct);
        await host.HubContext.Clients.All.SendAsync(SignalREvents.MessageReactionUpdated, removedReaction, ct);
        await host.HubContext.Clients.All.SendAsync(SignalREvents.RoomCreatedOrUpdated, roomEvent, ct);

        await reactionsDone.Task.WaitAsync(EventTimeout, ct);
        var receivedRoom = await roomTcs.Task.WaitAsync(EventTimeout, ct);

        Assert.Equal([addedReaction, removedReaction], reactions.ToArray());
        Assert.Equal(roomEvent.Room.Id, receivedRoom.Room.Id);
        Assert.Equal(roomEvent.Room.Name, receivedRoom.Room.Name);
        Assert.Equal(roomEvent.Room.Description, receivedRoom.Room.Description);
        Assert.Equal(roomEvent.Room.CreatedBy, receivedRoom.Room.CreatedBy);
        Assert.Equal(roomEvent.Room.IsPublic, receivedRoom.Room.IsPublic);
        Assert.Equal(roomEvent.Room.CreatedAt, receivedRoom.Room.CreatedAt);
        Assert.Equal(roomEvent.Room.Members, receivedRoom.Room.Members);
    }

    [Fact]
    public async Task ReactionAndRoomEvents_WithNoSubscribers_DoNotThrowAndKeepConnectionHealthy()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        await client.StartAsync(ct);

        var ignoredReaction = new MessageReactionUpdatedEvent(SampleMessageId, "🔥", "alice", true, 1);
        var ignoredRoom = new RoomCreatedOrUpdatedEvent(
            new RoomDto(Guid.NewGuid(), "ignored", null, "alice", false, SampleTime));

        await host.HubContext.Clients.All.SendAsync(SignalREvents.MessageReactionUpdated, ignoredReaction, ct);
        await host.HubContext.Clients.All.SendAsync(SignalREvents.RoomCreatedOrUpdated, ignoredRoom, ct);

        var sentinelId = Guid.NewGuid();
        var sentinel = new MessageReactionUpdatedEvent(sentinelId, "✅", "bob", true, 2);
        var sentinelTcs = new TaskCompletionSource<MessageReactionUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MessageReactionUpdated += evt =>
        {
            if (evt.MessageId == sentinelId)
                sentinelTcs.TrySetResult(evt);
        };

        await host.HubContext.Clients.All.SendAsync(SignalREvents.MessageReactionUpdated, sentinel, ct);

        Assert.Equal(sentinel, await sentinelTcs.Task.WaitAsync(EventTimeout, ct));
        Assert.Equal(HubConnectionState.Connected, client.State);
    }

    [Fact]
    public async Task ReactionAndRoomEvents_DeliverToMultipleSubscribers_AndStopAfterUnsubscribe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var reactionCalls1 = new ConcurrentQueue<MessageReactionUpdatedEvent>();
        var reactionCalls2 = new ConcurrentQueue<MessageReactionUpdatedEvent>();
        var firstReaction1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstReaction2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReaction2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void ReactionHandler1(MessageReactionUpdatedEvent e)
        {
            reactionCalls1.Enqueue(e);
            firstReaction1.TrySetResult();
        }

        void ReactionHandler2(MessageReactionUpdatedEvent e)
        {
            reactionCalls2.Enqueue(e);
            if (e.Count == 1)
                firstReaction2.TrySetResult();
            else if (e.Count == 2)
                secondReaction2.TrySetResult();
        }

        var roomCalls1 = new ConcurrentQueue<string>();
        var roomCalls2 = new ConcurrentQueue<string>();
        var firstRoom1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRoom2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRoom2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void RoomHandler1(RoomCreatedOrUpdatedEvent e)
        {
            roomCalls1.Enqueue(e.Room.Name);
            firstRoom1.TrySetResult();
        }

        void RoomHandler2(RoomCreatedOrUpdatedEvent e)
        {
            roomCalls2.Enqueue(e.Room.Name);
            if (e.Room.Name == "room-1")
                firstRoom2.TrySetResult();
            else if (e.Room.Name == "room-2")
                secondRoom2.TrySetResult();
        }

        client.MessageReactionUpdated += ReactionHandler1;
        client.MessageReactionUpdated += ReactionHandler2;
        client.RoomCreatedOrUpdated += RoomHandler1;
        client.RoomCreatedOrUpdated += RoomHandler2;

        await client.StartAsync(ct);

        await host.HubContext.Clients.All.SendAsync(
            SignalREvents.MessageReactionUpdated,
            new MessageReactionUpdatedEvent(SampleMessageId, "👍", "alice", true, 1),
            ct);
        await Task.WhenAll(firstReaction1.Task, firstReaction2.Task).WaitAsync(EventTimeout, ct);

        client.MessageReactionUpdated -= ReactionHandler1;

        await host.HubContext.Clients.All.SendAsync(
            SignalREvents.MessageReactionUpdated,
            new MessageReactionUpdatedEvent(SampleMessageId, "👍", "bob", true, 2),
            ct);
        await secondReaction2.Task.WaitAsync(EventTimeout, ct);

        Assert.Single(reactionCalls1);
        Assert.Equal([1, 2], reactionCalls2.Select(e => e.Count));

        await host.HubContext.Clients.All.SendAsync(
            SignalREvents.RoomCreatedOrUpdated,
            new RoomCreatedOrUpdatedEvent(new RoomDto(Guid.NewGuid(), "room-1", null, "alice", true, SampleTime)),
            ct);
        await Task.WhenAll(firstRoom1.Task, firstRoom2.Task).WaitAsync(EventTimeout, ct);

        client.RoomCreatedOrUpdated -= RoomHandler1;

        await host.HubContext.Clients.All.SendAsync(
            SignalREvents.RoomCreatedOrUpdated,
            new RoomCreatedOrUpdatedEvent(new RoomDto(Guid.NewGuid(), "room-2", null, "alice", true, SampleTime)),
            ct);
        await secondRoom2.Task.WaitAsync(EventTimeout, ct);

        Assert.Equal(["room-1"], roomCalls1.ToArray());
        Assert.Equal(["room-1", "room-2"], roomCalls2.ToArray());
    }

    [Fact]
    public async Task HardConnectionAbort_DeliversReactionAndRoomEventsAfterReconnect()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var reconnectedTcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reactionTcs = new TaskCompletionSource<MessageReactionUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var roomTcs = new TaskCompletionSource<RoomCreatedOrUpdatedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Reconnected += id => reconnectedTcs.TrySetResult(id);
        client.MessageReactionUpdated += evt => reactionTcs.TrySetResult(evt);
        client.RoomCreatedOrUpdated += evt => roomTcs.TrySetResult(evt);

        await client.StartAsync(ct);
        await host.WaitForConnectedCountAsync(1, EventTimeout, ct);

        Assert.True(host.AbortActiveConnection());
        await reconnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        var expectedReaction = new MessageReactionUpdatedEvent(SampleMessageId, "❤️", "alice", true, 1);
        var expectedRoom = new RoomCreatedOrUpdatedEvent(new RoomDto(Guid.NewGuid(), "after-reconnect", null, "alice", true, SampleTime));

        await host.HubContext.Clients.All.SendAsync(SignalREvents.MessageReactionUpdated, expectedReaction, ct);
        await host.HubContext.Clients.All.SendAsync(SignalREvents.RoomCreatedOrUpdated, expectedRoom, ct);

        Assert.Equal(expectedReaction, await reactionTcs.Task.WaitAsync(EventTimeout, ct));
        var actualRoom = await roomTcs.Task.WaitAsync(EventTimeout, ct);
        Assert.Equal(expectedRoom.Room.Id, actualRoom.Room.Id);
        Assert.Equal(expectedRoom.Room.Name, actualRoom.Room.Name);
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
    public async Task MessageReceived_DeliversRapidMessagesInOrder()
    {
        const int total = 20;
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var received = new ConcurrentQueue<string>();
        var allReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;

        client.MessageReceived += msg =>
        {
            received.Enqueue(msg.Text);
            if (Interlocked.Increment(ref count) == total)
                allReceived.TrySetResult();
        };

        await client.StartAsync(ct);

        for (var i = 0; i < total; i++)
        {
            var dto = new MessageDto(Guid.NewGuid(), "alice", "bob", $"msg-{i}", SampleTime.AddSeconds(i));
            await host.HubContext.Clients.All.SendAsync("ReceiveMessage", dto, ct);
        }

        await allReceived.Task.WaitAsync(EventTimeout, ct);

        Assert.Equal(Enumerable.Range(0, total).Select(i => $"msg-{i}"), received);
    }

    [Fact]
    public async Task UnknownHubEvent_IsIgnoredAndConnectionStaysHealthy()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var sentinel = new MessageDto(SampleMessageId, "alice", "bob", "after-unknown", SampleTime);
        var sentinelTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MessageReceived += msg => sentinelTcs.TrySetResult(msg);

        await client.StartAsync(ct);

        await host.HubContext.Clients.All.SendAsync("UnknownEvent", new { foo = "bar" }, ct);
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", sentinel, ct);

        Assert.Equal(sentinel, await sentinelTcs.Task.WaitAsync(EventTimeout, ct));
        Assert.Equal(HubConnectionState.Connected, client.State);
    }

    [Fact]
    public async Task StopAsync_DisconnectsAndRaisesClosedWithoutReconnectEvents()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var closedTcs = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnectingCount = 0;
        var reconnectedCount = 0;
        client.Reconnecting += _ => Interlocked.Increment(ref reconnectingCount);
        client.Reconnected += _ => Interlocked.Increment(ref reconnectedCount);
        client.Closed += ex => closedTcs.TrySetResult(ex);

        await client.StartAsync(ct);
        await client.StopAsync(ct);

        Assert.Equal(HubConnectionState.Disconnected, client.State);
        Assert.Null(await closedTcs.Task.WaitAsync(EventTimeout, ct));
        Assert.Equal(0, reconnectingCount);
        Assert.Equal(0, reconnectedCount);
    }

    [Fact]
    public async Task StopAsync_WhenAlreadyDisconnected_Succeeds()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = new SignalRClient(new Uri("http://localhost"), CreateApiClient());

        await client.StopAsync(ct);

        Assert.Equal(HubConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task StartAsync_AfterStopAsync_ReconnectsAndDeliversMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var receivedTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MessageReceived += msg => receivedTcs.TrySetResult(msg);

        await client.StartAsync(ct);
        await client.StopAsync(ct);
        await client.StartAsync(ct);

        Assert.Equal(HubConnectionState.Connected, client.State);

        var msg = new MessageDto(SampleMessageId, "alice", "bob", "after-restart", SampleTime);
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", msg, ct);

        Assert.Equal(msg, await receivedTcs.Task.WaitAsync(EventTimeout, ct));
    }

    [Fact]
    public async Task StopAsync_WhileReconnecting_CancelsReconnectAndDisconnects()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var reconnectingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closedTcs = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stateDuringReconnect = HubConnectionState.Disconnected;

        client.Reconnecting += _ =>
        {
            stateDuringReconnect = client.State;
            reconnectingTcs.TrySetResult();
        };
        client.Closed += ex => closedTcs.TrySetResult(ex);

        await client.StartAsync(ct);
        host.SetRejectConnections(true);
        Assert.True(host.AbortActiveConnection());

        await reconnectingTcs.Task.WaitAsync(EventTimeout, ct);
        Assert.Equal(HubConnectionState.Reconnecting, stateDuringReconnect);

        await client.StopAsync(ct);

        Assert.Equal(HubConnectionState.Disconnected, client.State);
        await closedTcs.Task.WaitAsync(EventTimeout, ct);
    }

    [Fact]
    public async Task HardConnectionAbort_TriggersReconnectingAndReconnectedAndDeliversMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var reconnectingTcs = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnectedTcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var afterReconnectTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Reconnecting += ex => reconnectingTcs.TrySetResult(ex);
        client.Reconnected += id => reconnectedTcs.TrySetResult(id);
        client.MessageReceived += msg => afterReconnectTcs.TrySetResult(msg);

        await client.StartAsync(ct);
        await host.WaitForConnectedCountAsync(1, EventTimeout, ct);
        var initialConnectionId = host.GetConnectionIds()[0];

        Assert.True(host.AbortActiveConnection());

        await reconnectingTcs.Task.WaitAsync(EventTimeout, ct);
        var newConnectionId = await reconnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        Assert.False(string.IsNullOrWhiteSpace(newConnectionId));
        Assert.NotEqual(initialConnectionId, newConnectionId);
        Assert.Equal(HubConnectionState.Connected, client.State);

        var afterReconnect = new MessageDto(Guid.NewGuid(), "alice", "bob", "after-reconnect", SampleTime);
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", afterReconnect, ct);
        Assert.Equal(afterReconnect, await afterReconnectTcs.Task.WaitAsync(EventTimeout, ct));
    }

    [Fact]
    public async Task HardConnectionAbort_AfterTokenRotation_SendsNewBearerTokenOnReconnect()
    {
        var ct = TestContext.Current.CancellationToken;
        var currentToken = "token-1";
        await using var host = await TestSignalRHost.StartAsync(requireBearerToken: true, cancellationToken: ct);
        var apiClient = CreateApiClient(() => currentToken);
        await using var client = new SignalRClient(host.BaseAddress, apiClient);

        await apiClient.LoginAsync(new LoginRequest("alice", "pw"), ct);
        await client.StartAsync(ct);
        Assert.Contains(host.GetObservedAuthHeaders(), h => h == "Bearer token-1");

        currentToken = "token-2";
        await apiClient.LoginAsync(new LoginRequest("alice", "pw"), ct);
        host.ClearObservedAuthHeaders();

        var reconnectedTcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Reconnected += id => reconnectedTcs.TrySetResult(id);

        Assert.True(host.AbortActiveConnection());
        await reconnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        var reconnectHeaders = host.GetObservedAuthHeaders();
        Assert.Contains(reconnectHeaders, h => h == "Bearer token-2");
        Assert.DoesNotContain(reconnectHeaders, h => h == "Bearer token-1");
    }

    [Fact]
    public async Task LifecycleEvents_WithNoSubscribers_DoNotThrow()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await TestSignalRHost.StartAsync(cancellationToken: ct);
        await using var client = new SignalRClient(host.BaseAddress, CreateApiClient());

        var afterReconnectTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MessageReceived += msg => afterReconnectTcs.TrySetResult(msg);

        await client.StartAsync(ct);
        await host.WaitForConnectedCountAsync(1, EventTimeout, ct);

        Assert.True(host.AbortActiveConnection());
        await host.WaitForConnectedCountAsync(2, TimeSpan.FromSeconds(10), ct);

        var afterReconnect = new MessageDto(Guid.NewGuid(), "alice", "bob", "alive", SampleTime);
        await host.HubContext.Clients.All.SendAsync("ReceiveMessage", afterReconnect, ct);
        Assert.Equal(afterReconnect, await afterReconnectTcs.Task.WaitAsync(EventTimeout, ct));

        await client.StopAsync(ct);
        Assert.Equal(HubConnectionState.Disconnected, client.State);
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