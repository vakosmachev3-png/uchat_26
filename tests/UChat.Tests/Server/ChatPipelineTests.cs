using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Server.Realtime;

namespace UChat.Tests.Server;

[Collection("Server")]
public class ChatPipelineTests(UChatServerFactory factory) : IClassFixture<UChatServerFactory>
{
    private const int MaxMessageLength = 690;

    private sealed record TestClient(HttpClient Http, ApiClient Api, string Username) : IDisposable
    {
        public void Dispose() => Http.Dispose();
    }

    private sealed class RecordingMessageNotifier : IMessageNotifier
    {
        public List<MessageDto> Sent { get; } = [];
        public List<MessageDto> Updated { get; } = [];
        public List<MessageDeletedEvent> Deleted { get; } = [];


        public Task NotifyMessageCreatedAsync(MessageDto message, CancellationToken ct = default)
        {
            lock (Sent)
            {
                Sent.Add(message);
            }

            return Task.CompletedTask;
        }

        public Task NotifyMessageUpdatedAsync(MessageDto message, CancellationToken ct = default)
        {
            lock (Updated)
            {
                Updated.Add(message);
            }

            return Task.CompletedTask;
        }

        public Task NotifyMessageDeletedAsync(
            string fromUsername,
            string toUsername,
            MessageDeletedEvent deletedEvent,
            CancellationToken ct = default)
        {
            lock (Deleted)
            {
                Deleted.Add(deletedEvent);
            }

            return Task.CompletedTask;
        }
    }

    private static string UniqueUser(string prefix) =>
        $"{prefix}_{Guid.NewGuid():N}"[..16];

    private static async Task<TestClient> RegisterClientAsync(
        WebApplicationFactory<Program> targetFactory,
        string prefix,
        CancellationToken ct)
    {
        var http = targetFactory.CreateClient();
        var api = new ApiClient(http);
        var username = UniqueUser(prefix);
        await api.RegisterAsync(new RegisterRequest(username, "StrongPass!1"), ct);
        return new TestClient(http, api, username);
    }

    [Fact]
    public async Task Users_And_Messages_HappyPath_And_LiveSignalR_ByUsername()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync(factory, "alice", ct);
        using var bob = await RegisterClientAsync(factory, "bob", ct);

        var visibleToAlice = await alice.Api.GetUsersAsync(ct);
        Assert.Contains(visibleToAlice, u => u.Username == bob.Username);
        Assert.DoesNotContain(visibleToAlice, u => u.Username == alice.Username);

        var receivedTcs = new TaskCompletionSource<MessageDto>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, ApiRoutes.ChatHub), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult(bob.Api.GetAccessToken());
            })
            .Build();

        hub.On<MessageDto>("ReceiveMessage", msg => receivedTcs.TrySetResult(msg));
        await hub.StartAsync(ct);

        var sent = await alice.Api.SendMessageAsync(
            new SendMessageRequest(bob.Username, "Hello Bob!"),
            ct);
        Assert.Equal(alice.Username, sent.From);
        Assert.Equal(bob.Username, sent.To);
        Assert.Equal("Hello Bob!", sent.Text);

        var pushed = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(sent.Id, pushed.Id);
        Assert.Equal(alice.Username, pushed.From);
        Assert.Equal(bob.Username, pushed.To);
        Assert.Equal("Hello Bob!", pushed.Text);

        var aliceHistory = await alice.Api.GetMessagesAsync($"  {bob.Username}  ", ct);
        var bobHistory = await bob.Api.GetMessagesAsync(alice.Username, ct);
        Assert.Contains(aliceHistory, m => m.Id == sent.Id && m.From == alice.Username && m.To == bob.Username);
        Assert.Contains(bobHistory, m => m.Id == sent.Id && m.From == alice.Username && m.To == bob.Username);
    }

    [Fact]
    public async Task Notifier_SkipsFailedValidation_And_FiresOnceOnMaxLengthBoundary()
    {
        var ct = TestContext.Current.CancellationToken;
        var spy = new RecordingMessageNotifier();

        await using var customFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IMessageNotifier>();
                services.AddSingleton<IMessageNotifier>(spy);
            });
        });

        using var alice = await RegisterClientAsync(customFactory, "alice", ct);
        using var bob = await RegisterClientAsync(customFactory, "bob", ct);

        var emptyEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.SendMessageAsync(new SendMessageRequest(bob.Username, "   "), ct));
        Assert.Equal(HttpStatusCode.BadRequest, emptyEx.StatusCode);
        Assert.Equal("validation_error", emptyEx.Code);

        var tooLongEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.SendMessageAsync(
                new SendMessageRequest(bob.Username, new string('a', MaxMessageLength + 1)),
                ct));
        Assert.Equal(HttpStatusCode.BadRequest, tooLongEx.StatusCode);
        Assert.Equal("message_too_long", tooLongEx.Code);

        var missingEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.SendMessageAsync(new SendMessageRequest(UniqueUser("ghost"), "Hi?"), ct));
        Assert.Equal(HttpStatusCode.NotFound, missingEx.StatusCode);
        Assert.Equal("recipient_not_found", missingEx.Code);

        Assert.Empty(spy.Sent);

        var maxText = new string('x', MaxMessageLength);
        var sent = await alice.Api.SendMessageAsync(
            new SendMessageRequest($"  {bob.Username}  ", maxText),
            ct);

        var notified = Assert.Single(spy.Sent);
        Assert.Equal(sent.Id, notified.Id);
        Assert.Equal(alice.Username, notified.From);
        Assert.Equal(bob.Username, notified.To);
        Assert.Equal(maxText, notified.Text);
    }

    [Fact]
    public async Task SendMessage_And_History_ValidationErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync(factory, "alice", ct);

        var emptyRecipient = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.SendMessageAsync(new SendMessageRequest("   ", "Hi"), ct));
        Assert.Equal(HttpStatusCode.BadRequest, emptyRecipient.StatusCode);
        Assert.Equal("validation_error", emptyRecipient.Code);

        var missingHistory = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.GetMessagesAsync(UniqueUser("ghost"), ct));
        Assert.Equal(HttpStatusCode.NotFound, missingHistory.StatusCode);
        Assert.Equal("user_not_found", missingHistory.Code);

        using var blankQuery = new HttpRequestMessage(
            HttpMethod.Get,
            $"{ApiRoutes.Messages}?withUsername=%20%20");
        blankQuery.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());

        using var blankRes = await alice.Http.SendAsync(blankQuery, ct);
        Assert.Equal(HttpStatusCode.BadRequest, blankRes.StatusCode);
        var blankError = await blankRes.Content.ReadFromJsonAsync<ErrorResponse>(ct);
        Assert.Equal("validation_error", blankError?.Code);

        using var removedRoute = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/chats/{Guid.NewGuid()}/messages");
        removedRoute.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());

        using var removedRes = await alice.Http.SendAsync(removedRoute, ct);
        Assert.Equal(HttpStatusCode.NotFound, removedRes.StatusCode);
    }

    [Fact]
    public async Task Edit_And_Delete_Message_UpdatesDb_And_BroadcastsSignalR()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync(factory, "alice", ct);
        using var bob = await RegisterClientAsync(factory, "bob", ct);

        var updatedTcs = new TaskCompletionSource<MessageDto>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var deletedTcs = new TaskCompletionSource<MessageDeletedEvent>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, ApiRoutes.ChatHub), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult(bob.Api.GetAccessToken());
            })
            .Build();

        hub.On<MessageDto>("MessageUpdated", msg => updatedTcs.TrySetResult(msg));
        hub.On<MessageDeletedEvent>("MessageDeleted", evt => deletedTcs.TrySetResult(evt));
        await hub.StartAsync(ct);

        var sent = await alice.Api.SendMessageAsync(
            new SendMessageRequest(bob.Username, "Original text"),
            ct);

        var edited = await alice.Api.EditMessageAsync(
            sent.Id,
            new EditMessageRequest("Edited text"),
            ct);
        Assert.Equal(sent.Id, edited.Id);
        Assert.Equal("Edited text", edited.Text);
        Assert.NotNull(edited.EditedAt);

        var pushedUpdate = await updatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(sent.Id, pushedUpdate.Id);
        Assert.Equal("Edited text", pushedUpdate.Text);
        Assert.NotNull(pushedUpdate.EditedAt);

        var historyAfterEdit = await bob.Api.GetMessagesAsync(alice.Username, ct);
        Assert.Contains(historyAfterEdit, m => m.Id == sent.Id && m.Text == "Edited text");

        await alice.Api.DeleteMessageAsync(sent.Id, ct);

        var pushedDelete = await deletedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(sent.Id, pushedDelete.Id);

        var historyAfterDelete = await bob.Api.GetMessagesAsync(alice.Username, ct);
        Assert.DoesNotContain(historyAfterDelete, m => m.Id == sent.Id);
    }

    [Fact]
    public async Task Edit_And_Delete_OtherUsersMessage_Returns403()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync(factory, "alice", ct);
        using var bob = await RegisterClientAsync(factory, "bob", ct);

        var sent = await alice.Api.SendMessageAsync(
            new SendMessageRequest(bob.Username, "Alice only"),
            ct);

        var editEx = await Assert.ThrowsAsync<ApiException>(() =>
            bob.Api.EditMessageAsync(sent.Id, new EditMessageRequest("Tampered"), ct));
        Assert.Equal(HttpStatusCode.Forbidden, editEx.StatusCode);
        Assert.Equal("forbidden", editEx.Code);

        var deleteEx = await Assert.ThrowsAsync<ApiException>(() =>
            bob.Api.DeleteMessageAsync(sent.Id, ct));
        Assert.Equal(HttpStatusCode.Forbidden, deleteEx.StatusCode);
        Assert.Equal("forbidden", deleteEx.Code);
    }

    [Fact]
    public async Task Edit_And_Delete_MissingOrInvalid_ReturnExpectedErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync(factory, "alice", ct);
        using var bob = await RegisterClientAsync(factory, "bob", ct);

        var missingId = Guid.NewGuid();
        var missingEdit = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.EditMessageAsync(missingId, new EditMessageRequest("Hello"), ct));
        Assert.Equal(HttpStatusCode.NotFound, missingEdit.StatusCode);
        Assert.Equal("message_not_found", missingEdit.Code);

        var missingDelete = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.DeleteMessageAsync(missingId, ct));
        Assert.Equal(HttpStatusCode.NotFound, missingDelete.StatusCode);
        Assert.Equal("message_not_found", missingDelete.Code);

        var sent = await alice.Api.SendMessageAsync(
            new SendMessageRequest(bob.Username, "Valid"),
            ct);

        var blankEdit = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.EditMessageAsync(sent.Id, new EditMessageRequest("   "), ct));
        Assert.Equal(HttpStatusCode.BadRequest, blankEdit.StatusCode);
        Assert.Equal("validation_error", blankEdit.Code);

        var tooLongEdit = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.EditMessageAsync(sent.Id, new EditMessageRequest(new string('z', MaxMessageLength + 1)), ct));
        Assert.Equal(HttpStatusCode.BadRequest, tooLongEdit.StatusCode);
        Assert.Equal("message_too_long", tooLongEdit.Code);

        using var anon = factory.CreateClient();
        using var anonPatch = await anon.PatchAsJsonAsync(
            ApiRoutes.Message(sent.Id),
            new EditMessageRequest("Nope"),
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonPatch.StatusCode);

        using var anonDelete = await anon.DeleteAsync(ApiRoutes.Message(sent.Id), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonDelete.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/users")]
    [InlineData("GET", "/api/messages?withUsername=bob")]
    [InlineData("POST", "/api/messages")]
    [InlineData("POST", "/hubs/chat/negotiate")]
    public async Task ChatRoutes_Unauthenticated_Return401WithErrorBody(string method, string route)
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = factory.CreateClient();

        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        if (method == "POST" && route == "/api/messages")
        {
            request.Content = JsonContent.Create(new SendMessageRequest("bob", "No token"));
        }

        using var response = await http.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(ct);
        Assert.Equal("unauthorized", error?.Code);
    }
}