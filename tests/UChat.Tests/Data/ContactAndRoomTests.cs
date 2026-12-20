using Microsoft.Data.Sqlite;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class ContactAndRoomTests : IAsyncLifetime
{
    private const int SqliteConstraintCheck = 275;

    private TempDbScope _scope = null!;
    private IUserRepository Users => _scope.Repository;
    private IMessageRepository Messages => _scope.Repository;
    private IContactRepository Contacts => _scope.Repository;
    private IRoomRepository Rooms => _scope.Repository;

    private StoredAccount _alice = null!;
    private StoredAccount _bob = null!;
    private StoredAccount _carol = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _scope = await TempDbScope.CreateInitializedAsync("uchat_rooms_", ct);
        _alice = TestData.MakeAccount("alice", "alice@example.test") with { DisplayName = "Wonder_land 100%" };
        _bob = TestData.MakeAccount("bob", "bob@example.test") with { DisplayName = "Builder" };
        _carol = TestData.MakeAccount("carol", "") with { AvatarColor = "#123456", AvatarUrl = "/avatars/c.png" };
        foreach (var account in new[] { _alice, _bob, _carol })
            Assert.True(await Users.TryCreateAccountAsync(account, ct));
    }

    public ValueTask DisposeAsync() => _scope.DisposeAsync();

    private async Task<StoredRoom> CreateRoomAsync(string name, bool isPublic, CancellationToken ct)
    {
        var room = await Rooms.CreateRoomAsync(_alice.Id, name, null, isPublic, ct);
        Assert.NotNull(room);
        return room;
    }

    private async Task<int> ExecuteAsync(string sql, CancellationToken ct, params Guid[] ids)
    {
        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < ids.Length; i++)
            command.Parameters.AddWithValue("$p" + i, TempDbScope.ToSqliteGuid(ids[i]));
        return await command.ExecuteNonQueryAsync(ct);
    }

    [Fact]
    public async Task Contacts_AreOneWaySortedAndRemovable()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.True(await Contacts.AddContactAsync(_alice.Id, _carol.Id, ct));
        Assert.True(await Contacts.AddContactAsync(_alice.Id, _bob.Id, ct));

        var contacts = await Contacts.GetContactsAsync(_alice.Id, ct);
        Assert.Equal([_bob.Id, _carol.Id], contacts.Select(c => c.Id));
        Assert.Equal(new StoredUser(_carol.Id, "carol", null, "#123456", "/avatars/c.png"), contacts[1]);
        Assert.Empty(await Contacts.GetContactsAsync(_bob.Id, ct));

        Assert.True(await Contacts.RemoveContactAsync(_alice.Id, _bob.Id, ct));
        Assert.False(await Contacts.RemoveContactAsync(_alice.Id, _bob.Id, ct));
        Assert.Single(await Contacts.GetContactsAsync(_alice.Id, ct));
    }

    [Fact]
    public async Task AddContact_SelfDuplicateOrUnknown_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.True(await Contacts.AddContactAsync(_alice.Id, _bob.Id, ct));

        Assert.False(await Contacts.AddContactAsync(_alice.Id, _alice.Id, ct));
        Assert.False(await Contacts.AddContactAsync(_alice.Id, _bob.Id, ct));
        Assert.False(await Contacts.AddContactAsync(_alice.Id, Guid.NewGuid(), ct));
        Assert.False(await Contacts.AddContactAsync(Guid.NewGuid(), _bob.Id, ct));
        Assert.Single(await Contacts.GetContactsAsync(_alice.Id, ct));
    }

    [Fact]
    public async Task Contacts_SelfInsert_IsRejectedByDatabase()
    {
        var ct = TestContext.Current.CancellationToken;

        var ex = await Assert.ThrowsAsync<SqliteException>(() =>
            ExecuteAsync("INSERT INTO Contacts (OwnerId, ContactUserId) VALUES ($p0, $p0);", ct, _alice.Id));

        Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
    }

    [Theory]
    [InlineData("Contacts", "OwnerId,ContactUserId")]
    [InlineData("RoomMembers", "RoomId,UserId")]
    [InlineData("PinnedUsers", "OwnerId,PinnedUserId")]
    public async Task Tables_HaveExpectedPrimaryKeys(string table, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT group_concat(name) FROM (SELECT name FROM pragma_table_info('{table}') WHERE pk > 0 ORDER BY pk);";

        Assert.Equal(expected, (string?)await command.ExecuteScalarAsync(ct));
    }

    [Fact]
    public async Task PinnedUsers_KeepOrderAndAreReplacedAsAWhole()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.True(await Users.SetPinnedUsersAsync(_alice.Id, [_carol.Id, _bob.Id, _carol.Id], ct));
        Assert.Equal([_carol.Id, _bob.Id], (await Users.GetPinnedUsersAsync(_alice.Id, ct)).Select(u => u.Id));

        Assert.True(await Users.SetPinnedUsersAsync(_alice.Id, [_bob.Id, _carol.Id], ct));
        Assert.Equal([_bob.Id, _carol.Id], (await Users.GetPinnedUsersAsync(_alice.Id, ct)).Select(u => u.Id));
        Assert.Empty(await Users.GetPinnedUsersAsync(_bob.Id, ct));

        Assert.False(await Users.SetPinnedUsersAsync(_alice.Id, [_carol.Id, Guid.NewGuid()], ct));
        Assert.Equal([_bob.Id, _carol.Id], (await Users.GetPinnedUsersAsync(_alice.Id, ct)).Select(u => u.Id));

        Assert.True(await Users.SetPinnedUsersAsync(_alice.Id, [], ct));
        Assert.Empty(await Users.GetPinnedUsersAsync(_alice.Id, ct));

        Assert.False(await Users.SetPinnedUsersAsync(Guid.NewGuid(), [_bob.Id], ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Users.SetPinnedUsersAsync(_alice.Id, null!, ct));
    }

    [Theory]
    [InlineData("LIC", "alice")]
    [InlineData("build", "bob")]
    [InlineData(" BOB@example.test ", "bob")]
    [InlineData("100%", "alice")]
    [InlineData("r_l", "alice")]
    [InlineData("example.test", null)]
    [InlineData("%", "alice")]
    [InlineData("  ", null)]
    public async Task SearchUsers_MatchesNamesPartiallyAndEmailExactly(string query, string? expected)
    {
        var ct = TestContext.Current.CancellationToken;

        var found = await Users.SearchUsersAsync(query, _carol.Id, ct);

        Assert.Equal(expected is null ? [] : [expected], found.Select(u => u.Username));
    }

    [Fact]
    public async Task SearchUsers_DoesNotReturnTheExcludedUser()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Empty(await Users.SearchUsersAsync("alice", _alice.Id, ct));
    }

    [Fact]
    public async Task SearchUsers_MatchesUserWithNullDisplayNameAndEmptyEmail()
    {
        var ct = TestContext.Current.CancellationToken;

        var found = Assert.Single(await Users.SearchUsersAsync("car", _alice.Id, ct));

        Assert.Equal(new StoredUser(_carol.Id, "carol", null, "#123456", "/avatars/c.png"), found);
    }

    [Fact]
    public async Task SearchUsers_EscapesBackslashAndSortsMultipleMatches()
    {
        var ct = TestContext.Current.CancellationToken;
        var dave = TestData.MakeAccount("dave") with { DisplayName = "path\\x" };
        var erin = TestData.MakeAccount("erin") with { DisplayName = "pathax" };
        Assert.True(await Users.TryCreateAccountAsync(dave, ct));
        Assert.True(await Users.TryCreateAccountAsync(erin, ct));

        var escaped = await Users.SearchUsersAsync("h\\x", _carol.Id, ct);
        Assert.Equal([dave.Id], escaped.Select(u => u.Id));

        var sorted = await Users.SearchUsersAsync("path", _carol.Id, ct);
        Assert.Equal(["dave", "erin"], sorted.Select(u => u.Username));
    }

    [Fact]
    public async Task CreateRoom_TrimsNameAndAddsOwnerAsMember()
    {
        var ct = TestContext.Current.CancellationToken;

        var room = await CreateRoomAsync("  Team  ", false, ct);

        Assert.Equal("Team", room.Name);
        Assert.Equal(_alice.Id, room.OwnerId);
        Assert.False(room.IsPublic);
        Assert.Equal(_alice.Id, Assert.Single(room.Members).Id);
        Assert.True(await Rooms.IsRoomMemberAsync(room.Id, _alice.Id, ct));
        var fetched = await Rooms.GetRoomAsync(room.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(room.CreatedAt, fetched.CreatedAt);
    }

    [Theory]
    [InlineData("  About us  ", "About us")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public async Task CreateRoom_StoresTrimmedOptionalDescription(string? description, string? expected)
    {
        var ct = TestContext.Current.CancellationToken;

        var room = await Rooms.CreateRoomAsync(_alice.Id, "described", description, true, ct);

        Assert.NotNull(room);
        Assert.Equal(expected, room.Description);
        Assert.Equal(expected, Assert.Single(await Rooms.GetRoomsAsync(_bob.Id, ct)).Description);
    }

    [Fact]
    public async Task CreateRoom_InvalidInput_IsRejected()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>(() => Rooms.CreateRoomAsync(_alice.Id, null!, null, true, ct));
        await Assert.ThrowsAsync<ArgumentException>(() => Rooms.CreateRoomAsync(_alice.Id, " ", null, true, ct));
        await Assert.ThrowsAsync<ArgumentException>(() => Rooms.CreateRoomAsync(_alice.Id, new string('a', 65), null, true, ct));
        await Assert.ThrowsAsync<ArgumentException>(() => Rooms.CreateRoomAsync(_alice.Id, "name", new string('a', 257), true, ct));
        Assert.Null(await Rooms.CreateRoomAsync(Guid.NewGuid(), "no owner", null, true, ct));
        Assert.Null(await Rooms.GetRoomAsync(Guid.NewGuid(), ct));
        Assert.Empty(await Rooms.GetRoomsAsync(_alice.Id, ct));
    }

    [Fact]
    public async Task CreateRoom_MaxLengthTrimmedAndDuplicateNames_AreAccepted()
    {
        var ct = TestContext.Current.CancellationToken;
        string maxName = new('a', SqliteChatRepository.MaxRoomNameLength);
        string maxDescription = new('d', SqliteChatRepository.MaxRoomDescriptionLength);

        var first = await Rooms.CreateRoomAsync(_alice.Id, $"  {maxName}  ", $"  {maxDescription}  ", true, ct);
        var second = await Rooms.CreateRoomAsync(_alice.Id, maxName, null, true, ct);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(maxName, first.Name);
        Assert.Equal(maxDescription, first.Description);
        var rooms = await Rooms.GetRoomsAsync(_bob.Id, ct);
        Assert.Equal(
            new[] { first.Id, second.Id }.OrderBy(TempDbScope.ToSqliteGuid, StringComparer.Ordinal),
            rooms.Select(r => r.Id));
    }

    [Fact]
    public async Task GetRooms_ReturnsPublicRoomsAndOwnPrivateRooms()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateRoomAsync("b private", false, ct);
        await CreateRoomAsync("a public", true, ct);

        Assert.Equal(["a public", "b private"], (await Rooms.GetRoomsAsync(_alice.Id, ct)).Select(r => r.Name));
        Assert.Equal(["a public"], (await Rooms.GetRoomsAsync(_bob.Id, ct)).Select(r => r.Name));
    }

    [Fact]
    public async Task GetRooms_PrivateRoomVisibility_FollowsMembership()
    {
        var ct = TestContext.Current.CancellationToken;
        var secret = await CreateRoomAsync("secret", false, ct);

        Assert.Empty(await Rooms.GetRoomsAsync(_bob.Id, ct));

        Assert.True(await Rooms.AddRoomMemberAsync(secret.Id, _bob.Id, ct));
        Assert.Equal([secret.Id], (await Rooms.GetRoomsAsync(_bob.Id, ct)).Select(r => r.Id));

        Assert.True(await Rooms.RemoveRoomMemberAsync(secret.Id, _bob.Id, ct));
        Assert.Empty(await Rooms.GetRoomsAsync(_bob.Id, ct));
    }

    [Fact]
    public async Task JoinRoom_WorksOnlyOnceAndOnlyForPublicRooms()
    {
        var ct = TestContext.Current.CancellationToken;
        var open = await CreateRoomAsync("open", true, ct);
        var closed = await CreateRoomAsync("closed", false, ct);

        Assert.True(await Rooms.JoinRoomAsync(open.Id, _bob.Id, ct));
        Assert.False(await Rooms.JoinRoomAsync(open.Id, _bob.Id, ct));
        Assert.False(await Rooms.JoinRoomAsync(open.Id, Guid.NewGuid(), ct));
        Assert.False(await Rooms.JoinRoomAsync(closed.Id, _bob.Id, ct));
        Assert.False(await Rooms.JoinRoomAsync(Guid.NewGuid(), _bob.Id, ct));
        Assert.False(await Rooms.IsRoomMemberAsync(closed.Id, _bob.Id, ct));
    }

    [Fact]
    public async Task RoomMembers_CanBeAddedAndRemovedExceptOwner()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await CreateRoomAsync("closed", false, ct);

        Assert.True(await Rooms.AddRoomMemberAsync(room.Id, _carol.Id, ct));
        Assert.True(await Rooms.AddRoomMemberAsync(room.Id, _bob.Id, ct));
        Assert.False(await Rooms.AddRoomMemberAsync(room.Id, _bob.Id, ct));
        Assert.False(await Rooms.AddRoomMemberAsync(room.Id, Guid.NewGuid(), ct));
        Assert.False(await Rooms.AddRoomMemberAsync(Guid.NewGuid(), _bob.Id, ct));
        Assert.Equal([_alice.Id, _bob.Id, _carol.Id], (await Rooms.GetRoomAsync(room.Id, ct))!.Members.Select(m => m.Id));

        Assert.True(await Rooms.RemoveRoomMemberAsync(room.Id, _bob.Id, ct));
        Assert.False(await Rooms.RemoveRoomMemberAsync(room.Id, _bob.Id, ct));
        Assert.False(await Rooms.RemoveRoomMemberAsync(room.Id, _alice.Id, ct));
        Assert.Equal([_alice.Id, _carol.Id], (await Rooms.GetRoomAsync(room.Id, ct))!.Members.Select(m => m.Id));
    }

    [Fact]
    public async Task RoomMessages_AreSentAndReadOnlyByMembers()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await CreateRoomAsync("chat", true, ct);

        var sent = await Messages.AddRoomMessageAsync(_alice.Id, room.Id, "hello room", cancellationToken: ct);

        Assert.NotNull(sent);
        Assert.Equal(room.Id, sent.RoomId);
        Assert.Equal(Guid.Empty, sent.To);
        Assert.Null(await Messages.AddRoomMessageAsync(_bob.Id, room.Id, "outsider", cancellationToken: ct));
        Assert.Null(await Messages.AddRoomMessageAsync(_alice.Id, Guid.NewGuid(), "no room", cancellationToken: ct));
        Assert.Equal(sent.Id, Assert.Single(await Messages.GetRoomMessagesAsync(room.Id, _alice.Id, ct)).Id);
        Assert.Empty(await Messages.GetRoomMessagesAsync(room.Id, _bob.Id, ct));
        Assert.Empty(await Messages.GetConversationAsync(_alice.Id, _alice.Id, ct));

        Assert.True(await Rooms.JoinRoomAsync(room.Id, _bob.Id, ct));
        Assert.Single(await Messages.GetRoomMessagesAsync(room.Id, _bob.Id, ct));
    }

    [Fact]
    public async Task DirectMessages_HaveNoRoom()
    {
        var ct = TestContext.Current.CancellationToken;

        var sent = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "direct", cancellationToken: ct);

        Assert.NotNull(sent);
        Assert.Null(sent.RoomId);
        Assert.Equal(_bob.Id, sent.To);
    }

    [Fact]
    public async Task RoomMessage_AttachmentWithoutText_EditAndReactionsPreserveRoomId()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await CreateRoomAsync("media", true, ct);
        Assert.True(await Rooms.JoinRoomAsync(room.Id, _bob.Id, ct));
        var file = await TestData.UploadAsync(_alice.Id, "img", ct, "pic.png", "image/png");

        var sent = await Messages.AddRoomMessageAsync(_alice.Id, room.Id, null, [file.Id], ct);
        Assert.NotNull(sent);
        Assert.Equal(room.Id, sent.RoomId);
        Assert.Equal("", sent.Text);
        Assert.Equal([file], sent.Attachments);

        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, _bob.Id, "🔥", ct));
        var edited = await Messages.EditMessageAsync(sent.Id, "captioned", _alice.Id, ct);
        Assert.NotNull(edited);
        Assert.Equal(room.Id, edited.RoomId);
        Assert.Equal("captioned", edited.Text);
        Assert.Equal([file], edited.Attachments);
        Assert.Equal([_bob.Username], Assert.Single(edited.Reactions!).Usernames);

        var loaded = Assert.Single(await Messages.GetRoomMessagesAsync(room.Id, _bob.Id, ct));
        Assert.Equal(room.Id, loaded.RoomId);
        Assert.Equal("captioned", loaded.Text);
        Assert.Equal([file], loaded.Attachments);
        Assert.Equal([_bob.Username], Assert.Single(loaded.Reactions!).Usernames);
    }

    [Fact]
    public async Task Wave3Methods_PreCanceledToken_ThrowOperationCanceledException()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await CreateRoomAsync("cancel", true, ct);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Users.SearchUsersAsync("alice", _carol.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Users.GetPinnedUsersAsync(_alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Users.SetPinnedUsersAsync(_alice.Id, [_bob.Id], cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Contacts.GetContactsAsync(_alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Contacts.AddContactAsync(_alice.Id, _bob.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Contacts.RemoveContactAsync(_alice.Id, _bob.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rooms.CreateRoomAsync(_alice.Id, "never", null, true, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rooms.GetRoomAsync(room.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rooms.GetRoomsAsync(_alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rooms.IsRoomMemberAsync(room.Id, _alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rooms.JoinRoomAsync(room.Id, _bob.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rooms.AddRoomMemberAsync(room.Id, _bob.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rooms.RemoveRoomMemberAsync(room.Id, _bob.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Messages.GetRoomMessagesAsync(room.Id, _alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Messages.AddRoomMessageAsync(_alice.Id, room.Id, "hi", cancellationToken: cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Messages.SearchMessagesAsync(_alice.Id, "hi", cancellationToken: cts.Token));
    }

    [Fact]
    public async Task DeleteRoomMessage_RemovesReactionsAttachmentsAndFiles()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await CreateRoomAsync("chat", true, ct);
        Assert.True(await Rooms.JoinRoomAsync(room.Id, _bob.Id, ct));
        var file = await TestData.UploadAsync(_alice.Id, "room file", ct);
        var sent = await Messages.AddRoomMessageAsync(_alice.Id, room.Id, "with file", [file.Id], ct);
        Assert.NotNull(sent);
        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, _bob.Id, "👍", ct));

        Assert.False(await Messages.DeleteMessageAsync(sent.Id, _bob.Id, ct));
        Assert.True(await Messages.DeleteMessageAsync(sent.Id, _alice.Id, ct));

        Assert.Empty(await Messages.GetRoomMessagesAsync(room.Id, _bob.Id, ct));
        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM Messages) + (SELECT COUNT(*) FROM Attachments) + (SELECT COUNT(*) FROM MessageReactions);";
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync(ct)));
    }
}
