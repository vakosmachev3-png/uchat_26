using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class MessageSearchTests : IAsyncLifetime
{
    private TempDbScope _scope = null!;
    private IMessageRepository Messages => _scope.Repository;

    private StoredAccount _alice = null!;
    private StoredAccount _bob = null!;
    private StoredAccount _carol = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _scope = await TempDbScope.CreateInitializedAsync("uchat_search_", ct);
        _alice = TestData.MakeAccount("alice");
        _bob = TestData.MakeAccount("bob");
        _carol = TestData.MakeAccount("carol");
        foreach (var account in new[] { _alice, _bob, _carol })
            Assert.True(await _scope.Repository.TryCreateAccountAsync(account, ct));
    }

    public ValueTask DisposeAsync() => _scope.DisposeAsync();

    private async Task SendAsync(StoredAccount from, StoredAccount to, string text, CancellationToken ct) =>
        Assert.NotNull(await Messages.AddMessageAsync(from.Id, to.Id, text, ct));

    private async Task<string[]> SearchAsync(StoredAccount user, string query, CancellationToken ct, Guid? roomId = null) =>
        (await Messages.SearchMessagesAsync(user.Id, query, roomId, cancellationToken: ct)).Select(m => m.Text).ToArray();

    [Theory]
    [InlineData("HELLO", "Say hello there")]
    [InlineData("  there ", "Say hello there")]
    [InlineData("100%", "100% sure")]
    [InlineData("a_b", "a_b file")]
    [InlineData("c:\\x", "c:\\x path")]
    [InlineData("привіт", "привіт усім")]
    public async Task Search_MatchesPartOfTextLiterally(string query, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (string text in new[] { "Say hello there", "100% sure", "1000 sure", "a_b file", "axb file", "c:\\x path", "привіт усім" })
            await SendAsync(_alice, _bob, text, ct);

        Assert.Equal([expected], await SearchAsync(_bob, query, ct));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("missing")]
    public async Task Search_BlankOrUnmatchedQuery_ReturnsNothing(string query)
    {
        var ct = TestContext.Current.CancellationToken;
        await SendAsync(_alice, _bob, "some text", ct);

        Assert.Empty(await SearchAsync(_alice, query, ct));
    }

    [Fact]
    public async Task Search_ReturnsOnlyMessagesTheUserCanSee()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await _scope.Repository.CreateRoomAsync(_alice.Id, "room", null, true, ct);
        Assert.NotNull(room);
        await SendAsync(_alice, _bob, "secret direct", ct);
        Assert.NotNull(await Messages.AddRoomMessageAsync(_alice.Id, room.Id, "secret room", cancellationToken: ct));

        Assert.Equal(["secret room", "secret direct"], await SearchAsync(_alice, "secret", ct));
        Assert.Equal(["secret direct"], await SearchAsync(_bob, "secret", ct));
        Assert.Empty(await SearchAsync(_carol, "secret", ct));
        Assert.Equal(["secret room"], await SearchAsync(_alice, "secret", ct, room.Id));
        Assert.Empty(await SearchAsync(_bob, "secret", ct, room.Id));

        Assert.True(await _scope.Repository.JoinRoomAsync(room.Id, _carol.Id, ct));
        Assert.Equal(["secret room"], await SearchAsync(_carol, "secret", ct));
        Assert.True(await _scope.Repository.RemoveRoomMemberAsync(room.Id, _carol.Id, ct));
        Assert.Empty(await SearchAsync(_carol, "secret", ct));
    }

    [Fact]
    public async Task Search_WithUser_ReturnsOnlyThatConversation()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await _scope.Repository.CreateRoomAsync(_alice.Id, "room", null, true, ct);
        Assert.NotNull(room);
        Assert.True(await _scope.Repository.JoinRoomAsync(room.Id, _bob.Id, ct));
        await SendAsync(_alice, _bob, "plan one", ct);
        await SendAsync(_bob, _alice, "plan two", ct);
        await SendAsync(_alice, _carol, "plan three", ct);
        await SendAsync(_bob, _carol, "plan four", ct);
        Assert.NotNull(await Messages.AddRoomMessageAsync(_bob.Id, room.Id, "plan room", cancellationToken: ct));

        var withBob = await Messages.SearchMessagesAsync(_alice.Id, "plan", withUserId: _bob.Id, cancellationToken: ct);
        var withSelf = await Messages.SearchMessagesAsync(_alice.Id, "plan", withUserId: _alice.Id, cancellationToken: ct);

        Assert.Equal(["plan two", "plan one"], withBob.Select(m => m.Text));
        Assert.Empty(withSelf);
    }

    [Fact]
    public async Task Search_ReturnsNewestFirstUpToLimit()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (string text in new[] { "item 1", "item 2", "item 3" })
            await SendAsync(_alice, _bob, text, ct);

        var found = await Messages.SearchMessagesAsync(_alice.Id, "item", limit: 2, cancellationToken: ct);

        Assert.Equal(["item 3", "item 2"], found.Select(m => m.Text));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Messages.SearchMessagesAsync(_alice.Id, "item", limit: 0, cancellationToken: ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Messages.SearchMessagesAsync(_alice.Id, "item", limit: -5, cancellationToken: ct));
    }

    [Fact]
    public async Task Search_WithBothRoomIdAndWithUserId_ReturnsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await _scope.Repository.CreateRoomAsync(_alice.Id, "room", null, true, ct);
        Assert.NotNull(room);
        Assert.True(await _scope.Repository.JoinRoomAsync(room.Id, _bob.Id, ct));
        await SendAsync(_alice, _bob, "overlap direct", ct);
        Assert.NotNull(await Messages.AddRoomMessageAsync(_alice.Id, room.Id, "overlap room", cancellationToken: ct));

        var found = await Messages.SearchMessagesAsync(
            _alice.Id, "overlap", roomId: room.Id, withUserId: _bob.Id, cancellationToken: ct);

        Assert.Empty(found);
    }

    [Fact]
    public async Task Search_WithSelf_FindsDirectMessagesToSelf()
    {
        var ct = TestContext.Current.CancellationToken;
        await SendAsync(_alice, _alice, "note to self", ct);
        await SendAsync(_alice, _bob, "note to bob", ct);

        var found = await Messages.SearchMessagesAsync(_alice.Id, "note", withUserId: _alice.Id, cancellationToken: ct);

        Assert.Equal(["note to self"], found.Select(m => m.Text));
    }

    [Fact]
    public async Task Search_ReturnsRoomIdAndReactions()
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await _scope.Repository.CreateRoomAsync(_alice.Id, "private", null, false, ct);
        Assert.NotNull(room);
        var sent = await Messages.AddRoomMessageAsync(_alice.Id, room.Id, "findable room msg", cancellationToken: ct);
        Assert.NotNull(sent);
        Assert.NotNull(await Messages.ToggleReactionAsync(sent.Id, _alice.Id, "👍", ct));

        Assert.Empty(await SearchAsync(_bob, "findable", ct));
        var found = Assert.Single(await Messages.SearchMessagesAsync(_alice.Id, "findable", cancellationToken: ct));
        Assert.Equal(room.Id, found.RoomId);
        Assert.Equal([_alice.Username], Assert.Single(found.Reactions!).Usernames);
    }

    [Fact]
    public async Task Search_FindsEditedTextAndForgetsDeletedMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        var file = await TestData.UploadAsync(_alice.Id, "content", ct);
        var message = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "old words", [file.Id], ct);
        Assert.NotNull(message);
        Assert.NotNull(await Messages.EditMessageAsync(message.Id, "new words", _alice.Id, ct));

        Assert.Empty(await SearchAsync(_bob, "old", ct));
        var found = Assert.Single(await Messages.SearchMessagesAsync(_bob.Id, "new", cancellationToken: ct));
        Assert.Equal([file], found.Attachments);

        Assert.True(await Messages.DeleteMessageAsync(message.Id, _alice.Id, ct));
        Assert.Empty(await SearchAsync(_bob, "new", ct));
    }

    [Fact]
    public async Task Search_IgnoresAttachmentOnlyMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        var file = await TestData.UploadAsync(_alice.Id, "binary", ct, "match.txt", "text/plain");
        Assert.NotNull(await Messages.AddMessageAsync(_alice.Id, _bob.Id, null, [file.Id], ct));
        await SendAsync(_alice, _bob, "match text", ct);

        Assert.Equal(["match text"], await SearchAsync(_bob, "match", ct));
    }
}
