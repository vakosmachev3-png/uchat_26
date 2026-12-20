using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using UChat.Data;
using UChat.Protocol.Client;
using UChat.Protocol.Contracts;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class PersistenceE2ETests : IAsyncLifetime
{
    private const string Password = "e2e-test-password";
    private const string Alice = "e2e_alice";
    private const string Bob = "e2e_bob";
    private const string Carol = "e2e_carol";

    private readonly AttachmentStorage _storage = new();
    private readonly AvatarStorage _avatars = new();
    private TempDbScope _scope = null!;
    private E2eServer _server = null!;

    private SqliteChatRepository Repository => _server.Services.GetRequiredService<SqliteChatRepository>();
    private IUserRepository Users => _server.Services.GetRequiredService<IUserRepository>();
    private IMessageRepository Messages => _server.Services.GetRequiredService<IMessageRepository>();

    public ValueTask InitializeAsync()
    {
        _scope = TempDbScope.CreateUninitialized("uchat_e2e_");
        _server = new E2eServer();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        await _scope.DisposeAsync();
    }

    private async Task RestartServerAsync()
    {
        await _server.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _server = new E2eServer();
    }

    private async Task<ApiClient> RegisterAsync(string username, CancellationToken ct)
    {
        var client = _server.CreateApiClient();
        await client.RegisterAsync(new RegisterRequest(username, Password), ct);
        return client;
    }

    private async Task<ApiClient> LoginAsync(string username, CancellationToken ct)
    {
        var client = _server.CreateApiClient();
        await client.LoginAsync(new LoginRequest(username, Password), ct);
        return client;
    }

    private async Task<StoredAccount> GetAccountAsync(string username, CancellationToken ct)
    {
        var account = await Users.FindAccountByNameAsync(username, ct);
        Assert.NotNull(account);
        return account;
    }

    private async Task<IReadOnlyList<StoredReaction>> GetReactionsAsync(Guid messageId, CancellationToken ct)
    {
        var message = await Messages.GetMessageAsync(messageId, ct);
        Assert.NotNull(message);
        Assert.NotNull(message.Reactions);
        return message.Reactions;
    }

    private async Task<ChatMessage> SendFileAsync(byte[] content, string fileName, string contentType, CancellationToken ct, string? text = "see file")
    {
        var alice = await GetAccountAsync(Alice, ct);
        var bob = await GetAccountAsync(Bob, ct);
        var saved = await _storage.SaveAsync(alice.Id, new MemoryStream(content), fileName, contentType, ct);
        Assert.NotNull(saved);
        var message = await Messages.AddMessageAsync(alice.Id, bob.Id, text, [saved.Id], ct);
        Assert.NotNull(message);
        return message;
    }

    private static byte[] CreateContent(bool binary) => binary
        ? Enumerable.Range(0, 300_000).Select(i => (byte)(i % 256)).ToArray()
        : Encoding.UTF8.GetBytes("Привіт, світе! 🚀\r\nsecond line\n");

    [Fact]
    public async Task Avatar_SurvivesRestartAndStaysRemovedAfterRemoval()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] avatar = CreateContent(binary: true);
        await RegisterAsync(Alice, ct);
        await RegisterAsync(Bob, ct);
        var alice = await GetAccountAsync(Alice, ct);
        string? url = await _avatars.SaveAsync(alice.Id, new MemoryStream(avatar), "image/png", ct);
        Assert.NotNull(url);
        Assert.NotNull(await Users.UpdateProfileAsync(alice.Id, null, "Alice", null, "Saved bio", "#336699", ct));

        await RestartServerAsync();

        var withAvatar = await GetAccountAsync(Alice, ct);
        Assert.Equal("#336699", withAvatar.AvatarColor);
        Assert.Equal(url, withAvatar.AvatarUrl);
        Assert.Equal("Saved bio", withAvatar.Bio);
        var download = _avatars.OpenRead(url);
        Assert.NotNull(download);
        Assert.Equal("image/png", download.ContentType);
        await using (download.Content)
        {
            using var received = new MemoryStream();
            await download.Content.CopyToAsync(received, ct);
            Assert.Equal(avatar, received.ToArray());
        }
        var bob = await GetAccountAsync(Bob, ct);
        Assert.Null(bob.AvatarColor);
        Assert.Null(bob.AvatarUrl);
        Assert.Null(bob.Bio);

        Assert.True(await _avatars.DeleteAsync(alice.Id, ct));
        Assert.NotNull(await Users.UpdateProfileAsync(alice.Id, null, "Alice", null, null, null, ct));
        await RestartServerAsync();

        var withoutAvatar = await GetAccountAsync(Alice, ct);
        Assert.Null(withoutAvatar.AvatarUrl);
        Assert.Null(_avatars.OpenRead(url));
        Assert.Null(withoutAvatar.AvatarColor);
        Assert.Null(withoutAvatar.Bio);
        Assert.Equal("Alice", withoutAvatar.DisplayName);
        await LoginAsync(Alice, ct);
    }

    [Fact]
    public async Task Reactions_TogglesSurviveRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var aliceClient = await RegisterAsync(Alice, ct);
        await RegisterAsync(Bob, ct);
        var alice = await GetAccountAsync(Alice, ct);
        var bob = await GetAccountAsync(Bob, ct);
        var sent = await aliceClient.SendMessageAsync(new SendMessageRequest(Bob, "react to this"), ct);
        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, alice.Id, "👍", ct));
        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, bob.Id, "👍", ct));
        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, bob.Id, "🔥", ct));

        await RestartServerAsync();

        var added = await GetReactionsAsync(sent.Id, ct);
        Assert.Equal(2, added.Count);
        var thumbs = Assert.Single(added, r => r.Emoji == "👍");
        Assert.Equal(2, thumbs.Count);
        Assert.Equal([Alice, Bob], thumbs.Usernames);
        Assert.Equal([Bob], Assert.Single(added, r => r.Emoji == "🔥").Usernames);

        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, bob.Id, "👍", ct));
        await RestartServerAsync();

        var afterRemoval = await GetReactionsAsync(sent.Id, ct);
        Assert.Equal(2, afterRemoval.Count);
        Assert.Equal([Alice], Assert.Single(afterRemoval, r => r.Emoji == "👍").Usernames);
        Assert.Equal([Bob], Assert.Single(afterRemoval, r => r.Emoji == "🔥").Usernames);
    }

    [Fact]
    public async Task Reactions_AreRemovedWhenMessageIsDeletedOverHttp()
    {
        var ct = TestContext.Current.CancellationToken;
        var aliceClient = await RegisterAsync(Alice, ct);
        await RegisterAsync(Bob, ct);
        var bob = await GetAccountAsync(Bob, ct);
        var sent = await aliceClient.SendMessageAsync(new SendMessageRequest(Bob, "delete this"), ct);
        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, bob.Id, "👍", ct));

        await aliceClient.DeleteMessageAsync(sent.Id, ct);
        await RestartServerAsync();

        Assert.Null(await Messages.GetMessageAsync(sent.Id, ct));
        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM MessageReactions;";
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync(ct)));
    }

    [Theory]
    [InlineData("photo.png", "image/png", true)]
    [InlineData("нотатки.txt", "text/plain; charset=utf-8", false)]
    public async Task Attachment_MetadataAndContentSurviveRestart(string fileName, string contentType, bool binary)
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] content = CreateContent(binary);
        await RegisterAsync(Alice, ct);
        await RegisterAsync(Bob, ct);
        await RegisterAsync(Carol, ct);
        var sent = await SendFileAsync(content, fileName, contentType, ct);

        await RestartServerAsync();

        var alice = await GetAccountAsync(Alice, ct);
        var bob = await GetAccountAsync(Bob, ct);
        var carol = await GetAccountAsync(Carol, ct);
        var stored = Assert.Single(await Messages.GetConversationAsync(alice.Id, bob.Id, ct));
        Assert.Equal(sent.Id, stored.Id);
        Assert.NotNull(stored.Attachments);
        var file = Assert.Single(stored.Attachments);
        Assert.Equal(fileName, file.FileName);
        Assert.Equal(contentType, file.ContentType);
        Assert.Equal(content.Length, file.SizeBytes);

        foreach (Guid userId in new[] { alice.Id, bob.Id })
        {
            var download = await _storage.OpenReadAsync(file.Id, userId, ct);
            Assert.NotNull(download);
            Assert.Equal(file, download.Attachment);
            await using var stream = download.Content;
            using var received = new MemoryStream();
            await stream.CopyToAsync(received, ct);
            Assert.Equal(content, received.ToArray());
        }

        Assert.Null(await _storage.OpenReadAsync(file.Id, carol.Id, ct));

        var bobClient = await LoginAsync(Bob, ct);
        var overHttp = Assert.Single(await bobClient.GetMessagesAsync(Alice, ct));
        Assert.Equal(sent.Id, overHttp.Id);
        Assert.Equal("see file", overHttp.Text);
    }

    [Fact]
    public async Task Attachment_WithoutText_HasEmptyTextOverHttp()
    {
        var ct = TestContext.Current.CancellationToken;
        await RegisterAsync(Alice, ct);
        await RegisterAsync(Bob, ct);
        var sent = await SendFileAsync(CreateContent(binary: true), "photo.png", "image/png", ct, text: null);

        await RestartServerAsync();

        var bobClient = await LoginAsync(Bob, ct);
        var received = Assert.Single(await bobClient.GetMessagesAsync(Alice, ct));
        Assert.Equal(sent.Id, received.Id);
        Assert.Equal("", received.Text);
    }

    [Fact]
    public async Task Attachment_IsDeletedOnlyWhenSenderDeletesMessageOverHttp()
    {
        var ct = TestContext.Current.CancellationToken;
        var aliceClient = await RegisterAsync(Alice, ct);
        var bobClient = await RegisterAsync(Bob, ct);
        var sent = await SendFileAsync(CreateContent(binary: false), "file.txt", "text/plain", ct);

        var forbidden = await Assert.ThrowsAsync<ApiException>(() => bobClient.DeleteMessageAsync(sent.Id, ct));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Single(Directory.GetFiles(AttachmentStorage.StorageDirectory));

        await aliceClient.DeleteMessageAsync(sent.Id, ct);
        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));

        await RestartServerAsync();

        var alice = await GetAccountAsync(Alice, ct);
        Assert.Null(await _storage.OpenReadAsync(sent.Attachments![0].Id, alice.Id, ct));
        aliceClient = await LoginAsync(Alice, ct);
        Assert.Empty(await aliceClient.GetMessagesAsync(Bob, ct));
    }

    [Fact]
    public async Task ContactsPinnedUsersRoomsAndSearch_SurviveRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        await RegisterAsync(Alice, ct);
        await RegisterAsync(Bob, ct);
        await RegisterAsync(Carol, ct);
        var alice = await GetAccountAsync(Alice, ct);
        var bob = await GetAccountAsync(Bob, ct);
        var carol = await GetAccountAsync(Carol, ct);

        Assert.True(await Repository.AddContactAsync(alice.Id, bob.Id, ct));
        Assert.True(await Repository.SetPinnedUsersAsync(alice.Id, [carol.Id, bob.Id], ct));
        var room = await Repository.CreateRoomAsync(alice.Id, "e2e-room", "Restart room", false, ct);
        Assert.NotNull(room);
        Assert.True(await Repository.AddRoomMemberAsync(room.Id, bob.Id, ct));

        byte[] payload = CreateContent(binary: false);
        var saved = await _storage.SaveAsync(alice.Id, new MemoryStream(payload), "room-note.txt", "text/plain", ct);
        Assert.NotNull(saved);
        var sent = await Messages.AddRoomMessageAsync(alice.Id, room.Id, "restart room search", [saved.Id], ct);
        Assert.NotNull(sent);

        await RestartServerAsync();

        Assert.Equal([bob.Id], (await Repository.GetContactsAsync(alice.Id, ct)).Select(u => u.Id));
        Assert.Equal([carol.Id, bob.Id], (await Repository.GetPinnedUsersAsync(alice.Id, ct)).Select(u => u.Id));

        var reloadedRoom = await Repository.GetRoomAsync(room.Id, ct);
        Assert.NotNull(reloadedRoom);
        Assert.Equal("e2e-room", reloadedRoom.Name);
        Assert.Equal("Restart room", reloadedRoom.Description);
        Assert.Equal([alice.Id, bob.Id], reloadedRoom.Members.Select(m => m.Id));

        var roomMessages = await Messages.GetRoomMessagesAsync(room.Id, bob.Id, ct);
        var reloadedMsg = Assert.Single(roomMessages);
        Assert.Equal(sent.Id, reloadedMsg.Id);
        Assert.Equal([saved], reloadedMsg.Attachments);
        Assert.Equal([sent.Id], (await Messages.SearchMessagesAsync(bob.Id, "restart room", roomId: room.Id, cancellationToken: ct)).Select(m => m.Id));
        Assert.Empty(await Messages.SearchMessagesAsync(carol.Id, "restart room", cancellationToken: ct));

        var download = await _storage.OpenReadAsync(saved.Id, bob.Id, ct);
        Assert.NotNull(download);
        await using (download.Content)
        {
            using var received = new MemoryStream();
            await download.Content.CopyToAsync(received, ct);
            Assert.Equal(payload, received.ToArray());
        }
        Assert.Null(await _storage.OpenReadAsync(saved.Id, carol.Id, ct));
    }
}