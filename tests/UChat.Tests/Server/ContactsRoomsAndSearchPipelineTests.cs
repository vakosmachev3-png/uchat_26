using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;

namespace UChat.Tests.Server;

[Collection("Server")]
public class ContactsRoomsAndSearchPipelineTests(UChatServerFactory factory) : IClassFixture<UChatServerFactory>
{
    private sealed record TestClient(HttpClient Http, ApiClient Api, string Username, string? Email) : IDisposable
    {
        public void Dispose() => Http.Dispose();
    }

    private static string UniqueUser(string prefix) =>
        $"{prefix}_{Guid.NewGuid():N}"[..16];

    private async Task<TestClient> RegisterClientAsync(string prefix, CancellationToken ct, bool withEmail = false)
    {
        var http = factory.CreateClient();
        var api = new ApiClient(http);
        var username = UniqueUser(prefix);
        var email = withEmail ? $"{username}@example.com" : null;
        await api.RegisterAsync(new RegisterRequest(username, "StrongPass!1", email), ct);
        return new TestClient(http, api, username, email);
    }

    private HubConnection CreateHubConnection(string token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, ApiRoutes.ChatHub), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

    [Fact]
    public async Task Contacts_Crud_SelfAddRejection_Validation_And_DmAutoAdd()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("cnt_a", ct, withEmail: true);
        using var bob = await RegisterClientAsync("cnt_b", ct, withEmail: true);
        using var charlie = await RegisterClientAsync("cnt_c", ct);

        using (var unauthGet = await alice.Http.GetAsync(ApiRoutes.Contacts, ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthGet.StatusCode);
        }

        Assert.Empty(await alice.Api.GetContactsAsync(ct));

        var addedByEmail = await alice.Api.AddContactAsync(new AddContactRequest(bob.Email!), ct);
        Assert.Equal(bob.Username, addedByEmail.Username);

        var aliceContacts = await alice.Api.GetContactsAsync(ct);
        Assert.Single(aliceContacts, c => c.Username == bob.Username);

        var duplicateEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.AddContactAsync(new AddContactRequest(bob.Username), ct));
        Assert.Equal(HttpStatusCode.Conflict, duplicateEx.StatusCode);

        var selfByNameEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.AddContactAsync(new AddContactRequest(alice.Username), ct));
        Assert.Equal(HttpStatusCode.BadRequest, selfByNameEx.StatusCode);

        var selfByEmailEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.AddContactAsync(new AddContactRequest(alice.Email!), ct));
        Assert.Equal(HttpStatusCode.BadRequest, selfByEmailEx.StatusCode);

        var invalidEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.AddContactAsync(new AddContactRequest("bad name!"), ct));
        Assert.Equal(HttpStatusCode.BadRequest, invalidEx.StatusCode);

        var missingEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.AddContactAsync(new AddContactRequest(UniqueUser("ghost")), ct));
        Assert.Equal(HttpStatusCode.NotFound, missingEx.StatusCode);

        await alice.Api.DeleteContactAsync(bob.Username, ct);
        Assert.Empty(await alice.Api.GetContactsAsync(ct));

        var deleteMissingEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.DeleteContactAsync(bob.Username, ct));
        Assert.Equal(HttpStatusCode.NotFound, deleteMissingEx.StatusCode);

        Assert.Empty(await charlie.Api.GetContactsAsync(ct));
        await alice.Api.SendMessageAsync(new SendMessageRequest(charlie.Username, "Hi Charlie!"), ct);

        var charlieContacts = await charlie.Api.GetContactsAsync(ct);
        Assert.Single(charlieContacts, c => c.Username == alice.Username);

        await alice.Api.SendMessageAsync(new SendMessageRequest(charlie.Username, "Second message"), ct);
        Assert.Single(await charlie.Api.GetContactsAsync(ct), c => c.Username == alice.Username);
    }

    [Fact]
    public async Task Rooms_AccessPolicy_MembershipEnforcement_And_SignalRGroupRouting()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("room_a", ct);
        using var bob = await RegisterClientAsync("room_b", ct);
        using var outsider = await RegisterClientAsync("room_o", ct);

        using (var unauthRooms = await alice.Http.GetAsync(ApiRoutes.Rooms, ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthRooms.StatusCode);
        }

        await alice.Api.AddContactAsync(new AddContactRequest(bob.Username), ct);

        var createdRoom = await alice.Api.CreateRoomAsync(
            new CreateRoomRequest("team-chat", "Private group", false),
            ct);

        Assert.Equal("team-chat", createdRoom.Name);
        Assert.Equal(alice.Username, createdRoom.CreatedBy);
        Assert.False(createdRoom.IsPublic);
        Assert.Single(createdRoom.Members ?? [], m => m.Username == alice.Username && m.Role == "owner");

        var nonContactInviteEx = await Assert.ThrowsAsync<ApiException>(() =>
            alice.Api.AddRoomMemberAsync(createdRoom.Id, new AddRoomMemberRequest(outsider.Username), ct));
        Assert.Equal(HttpStatusCode.Forbidden, nonContactInviteEx.StatusCode);

        var bobRoomEventTcs = new TaskCompletionSource<RoomCreatedOrUpdatedEvent>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var bobMessageTcs = new TaskCompletionSource<MessageDto>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var outsiderReceived = false;

        await using var bobHub = CreateHubConnection(bob.Api.GetAccessToken()!);
        bobHub.On<RoomCreatedOrUpdatedEvent>(SignalREvents.RoomCreatedOrUpdated, evt =>
        {
            if (evt.Room.Id == createdRoom.Id)
                bobRoomEventTcs.TrySetResult(evt);
        });
        bobHub.On<MessageDto>(SignalREvents.ReceiveMessage, msg =>
        {
            if (msg.RoomId == createdRoom.Id)
                bobMessageTcs.TrySetResult(msg);
        });
        await bobHub.StartAsync(ct);

        await using var outsiderHub = CreateHubConnection(outsider.Api.GetAccessToken()!);
        outsiderHub.On<MessageDto>(SignalREvents.ReceiveMessage, msg =>
        {
            if (msg.RoomId == createdRoom.Id)
                outsiderReceived = true;
        });
        await outsiderHub.StartAsync(ct);

        var updatedRoom = await alice.Api.AddRoomMemberAsync(
            createdRoom.Id,
            new AddRoomMemberRequest(bob.Username),
            ct);
        Assert.Equal(2, updatedRoom.Members?.Length);

        var roomEvent = await bobRoomEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(createdRoom.Id, roomEvent.Room.Id);

        var sentRoomMsg = await alice.Api.SendMessageAsync(
            new SendMessageRequest(null, createdRoom.Id, "Hello team!", null),
            ct);
        Assert.Equal(createdRoom.Id, sentRoomMsg.RoomId);
        Assert.Equal("Hello team!", sentRoomMsg.Text);

        var deliveredToBob = await bobMessageTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(sentRoomMsg.Id, deliveredToBob.Id);
        Assert.Equal("Hello team!", deliveredToBob.Text);
        Assert.False(outsiderReceived);

        await using var bobReconnectHub = CreateHubConnection(bob.Api.GetAccessToken()!);
        var reconnectMsgTcs = new TaskCompletionSource<MessageDto>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        bobReconnectHub.On<MessageDto>(SignalREvents.ReceiveMessage, msg =>
        {
            if (msg.RoomId == createdRoom.Id && msg.Text == "After reconnect")
                reconnectMsgTcs.TrySetResult(msg);
        });
        await bobReconnectHub.StartAsync(ct);

        await alice.Api.SendMessageAsync(
            new SendMessageRequest(null, createdRoom.Id, "After reconnect", null),
            ct);
        var deliveredAfterConnect = await reconnectMsgTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal("After reconnect", deliveredAfterConnect.Text);

        using (var historyReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.Room(createdRoom.Id)}/messages"))
        {
            historyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bob.Api.GetAccessToken());
            using var historyRes = await bob.Http.SendAsync(historyReq, ct);
            Assert.Equal(HttpStatusCode.OK, historyRes.StatusCode);
            var history = await historyRes.Content.ReadFromJsonAsync<MessageDto[]>(ct);
            Assert.NotNull(history);
            Assert.Equal(2, history.Length);
        }

        using (var outsiderHistoryReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.Room(createdRoom.Id)}/messages"))
        {
            outsiderHistoryReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", outsider.Api.GetAccessToken());
            using var outsiderHistoryRes = await outsider.Http.SendAsync(outsiderHistoryReq, ct);
            Assert.Equal(HttpStatusCode.Forbidden, outsiderHistoryRes.StatusCode);
        }

        var outsiderSendEx = await Assert.ThrowsAsync<ApiException>(() =>
            outsider.Api.SendMessageAsync(new SendMessageRequest(null, createdRoom.Id, "Sneak in", null), ct));
        Assert.Equal(HttpStatusCode.Forbidden, outsiderSendEx.StatusCode);

        var outsiderInviteEx = await Assert.ThrowsAsync<ApiException>(() =>
            outsider.Api.AddRoomMemberAsync(createdRoom.Id, new AddRoomMemberRequest(alice.Username), ct));
        Assert.Equal(HttpStatusCode.Forbidden, outsiderInviteEx.StatusCode);
    }

    [Fact]
    public async Task Search_HandlesDmRoomLiteralSpecialCharactersEmptyQueriesAndAuth()
    {
        var ct = TestContext.Current.CancellationToken;
        using var alice = await RegisterClientAsync("srch_a", ct);
        using var bob = await RegisterClientAsync("srch_b", ct);
        using var outsider = await RegisterClientAsync("srch_o", ct);

        await alice.Api.AddContactAsync(new AddContactRequest(bob.Username), ct);

        await alice.Api.SendMessageAsync(new SendMessageRequest(bob.Username, "Discount 100% today"), ct);
        await alice.Api.SendMessageAsync(new SendMessageRequest(bob.Username, "Discount 1000 today"), ct);
        await alice.Api.SendMessageAsync(new SendMessageRequest(bob.Username, "var_name and path\\file"), ct);
        await alice.Api.SendMessageAsync(new SendMessageRequest(bob.Username, "varXname and plain"), ct);

        var room = await alice.Api.CreateRoomAsync(new CreateRoomRequest("search-room", null, false), ct);
        await alice.Api.AddRoomMemberAsync(room.Id, new AddRoomMemberRequest(bob.Username), ct);
        await alice.Api.SendMessageAsync(new SendMessageRequest(null, room.Id, "Room 50%_literal\\match", null), ct);
        await alice.Api.SendMessageAsync(new SendMessageRequest(null, room.Id, "Room 50Xliteral match", null), ct);

        using (var unauthDmSearch = await alice.Http.GetAsync($"{ApiRoutes.MessageSearch}?query=test", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthDmSearch.StatusCode);
        }

        using (var unauthRoomSearch = await alice.Http.GetAsync($"{ApiRoutes.Room(room.Id)}/messages/search?query=test", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthRoomSearch.StatusCode);
        }

        using (var emptyDmReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.MessageSearch}?query=%20%20"))
        {
            emptyDmReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());
            using var emptyDmRes = await alice.Http.SendAsync(emptyDmReq, ct);
            Assert.Equal(HttpStatusCode.BadRequest, emptyDmRes.StatusCode);
        }

        using (var emptyRoomReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.Room(room.Id)}/messages/search?query="))
        {
            emptyRoomReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());
            using var emptyRoomRes = await alice.Http.SendAsync(emptyRoomReq, ct);
            Assert.Equal(HttpStatusCode.BadRequest, emptyRoomRes.StatusCode);
        }

        using (var percentReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.MessageSearch}?query={Uri.EscapeDataString("100%")}"))
        {
            percentReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());
            using var percentRes = await alice.Http.SendAsync(percentReq, ct);
            Assert.Equal(HttpStatusCode.OK, percentRes.StatusCode);
            var percentMatches = await percentRes.Content.ReadFromJsonAsync<MessageDto[]>(ct);
            Assert.NotNull(percentMatches);
            var match = Assert.Single(percentMatches);
            Assert.Equal("Discount 100% today", match.Text);
        }

        using (var underscoreReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.MessageSearch}?query={Uri.EscapeDataString("var_name")}"))
        {
            underscoreReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());
            using var underscoreRes = await alice.Http.SendAsync(underscoreReq, ct);
            Assert.Equal(HttpStatusCode.OK, underscoreRes.StatusCode);
            var matches = await underscoreRes.Content.ReadFromJsonAsync<MessageDto[]>(ct);
            Assert.NotNull(matches);
            var match = Assert.Single(matches);
            Assert.Equal("var_name and path\\file", match.Text);
        }

        using (var backslashReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.MessageSearch}?query={Uri.EscapeDataString("path\\file")}"))
        {
            backslashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", alice.Api.GetAccessToken());
            using var backslashRes = await alice.Http.SendAsync(backslashReq, ct);
            Assert.Equal(HttpStatusCode.OK, backslashRes.StatusCode);
            var matches = await backslashRes.Content.ReadFromJsonAsync<MessageDto[]>(ct);
            Assert.NotNull(matches);
            Assert.Single(matches, m => m.Text == "var_name and path\\file");
        }

        using (var roomSearchReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.Room(room.Id)}/messages/search?query={Uri.EscapeDataString("50%_literal\\match")}"))
        {
            roomSearchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bob.Api.GetAccessToken());
            using var roomSearchRes = await bob.Http.SendAsync(roomSearchReq, ct);
            Assert.Equal(HttpStatusCode.OK, roomSearchRes.StatusCode);
            var matches = await roomSearchRes.Content.ReadFromJsonAsync<MessageDto[]>(ct);
            Assert.NotNull(matches);
            var match = Assert.Single(matches);
            Assert.Equal("Room 50%_literal\\match", match.Text);
        }

        using (var forbiddenRoomReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.Room(room.Id)}/messages/search?query=Room"))
        {
            forbiddenRoomReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", outsider.Api.GetAccessToken());
            using var forbiddenRoomRes = await outsider.Http.SendAsync(forbiddenRoomReq, ct);
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenRoomRes.StatusCode);
        }

        var postResults = await bob.Api.SearchMessagesAsync(
            new MessageSearchRequest("50%_literal\\match", null, room.Id),
            ct);
        var postMatch = Assert.Single(postResults);
        Assert.Equal("Room 50%_literal\\match", postMatch.Message.Text);

        var forbiddenPostEx = await Assert.ThrowsAsync<ApiException>(() =>
            outsider.Api.SearchMessagesAsync(new MessageSearchRequest("Room", null, room.Id), ct));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPostEx.StatusCode);
    }
}
