using Microsoft.Data.Sqlite;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class ReactionAndAttachmentTests : IAsyncLifetime
{
    private const int SqliteConstraintCheck = 275;
    private const int SqliteConstraintPrimaryKey = 1555;

    private TempDbScope _scope = null!;
    private IUserRepository Users => _scope.Repository;
    private IMessageRepository Messages => _scope.Repository;

    private StoredAccount _alice = null!;
    private StoredAccount _bob = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            _scope = await TempDbScope.CreateInitializedAsync("uchat_reactions_", ct);
            _alice = TestData.MakeAccount("alice_" + TestData.Suffix());
            _bob = TestData.MakeAccount("bob_" + TestData.Suffix());
            Assert.True(await Users.TryCreateAccountAsync(_alice, ct));
            Assert.True(await Users.TryCreateAccountAsync(_bob, ct));
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_scope != null)
            await _scope.DisposeAsync();
    }

    private async Task<ChatMessage> SendAsync(string text, CancellationToken ct)
    {
        var message = await Messages.AddMessageAsync(_alice.Id, _bob.Id, text, ct);
        Assert.NotNull(message);
        return message;
    }

    private static Task<StoredAttachment> UploadPhotoAsync(StoredAccount uploader, CancellationToken ct) =>
        TestData.UploadAsync(uploader.Id, "photo", ct, "photo.png", "image/png");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddMessage_AttachmentWithoutText_ReturnsEmptyText(string? text)
    {
        var ct = TestContext.Current.CancellationToken;

        var photo = await UploadPhotoAsync(_alice, ct);

        var created = await Messages.AddMessageAsync(_alice.Id, _bob.Id, text, [photo.Id], ct);

        Assert.NotNull(created);
        Assert.Equal("", created.Text);
        Assert.Equal([photo], created.Attachments);
        var fetched = await Messages.GetMessageAsync(created.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("", fetched.Text);
        Assert.Equal([photo], fetched.Attachments);
    }

    [Fact]
    public async Task AddMessage_DuplicateAttachment_ThrowsInvalidOperationException()
    {
        var ct = TestContext.Current.CancellationToken;
        var dup = await UploadPhotoAsync(_alice, ct);

        Assert.NotNull(await Messages.AddMessageAsync(_alice.Id, _bob.Id, "first", [dup.Id], ct));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Messages.AddMessageAsync(_alice.Id, _bob.Id, "second", [dup.Id], ct));
    }

    [Fact]
    public async Task AddMessage_AttachmentWithUnknownUsers_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var att = await UploadPhotoAsync(_alice, ct);

        Assert.Null(await Messages.AddMessageAsync(Guid.NewGuid(), _bob.Id, "att", [att.Id], ct));
        Assert.Null(await Messages.AddMessageAsync(_alice.Id, Guid.NewGuid(), "att", [att.Id], ct));
    }

    [Fact]
    public async Task GetConversation_ReturnsAttachmentsAndReactionsPerMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var plain = await SendAsync("plain", ct);
        var photo = await UploadPhotoAsync(_bob, ct);
        var withPhoto = await Messages.AddMessageAsync(_bob.Id, _alice.Id, "look", [photo.Id], ct);
        Assert.NotNull(withPhoto);
        await Messages.ToggleReactionAsync(withPhoto.Id, _alice.Id, "👍", ct);
        await Messages.ToggleReactionAsync(withPhoto.Id, _bob.Id, "👍", ct);

        var conversation = await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct);

        var first = Assert.Single(conversation, m => m.Id == plain.Id);
        Assert.NotNull(first.Attachments);
        Assert.Empty(first.Attachments);
        Assert.NotNull(first.Reactions);
        Assert.Empty(first.Reactions);
        var second = Assert.Single(conversation, m => m.Id == withPhoto.Id);
        Assert.Equal("look", second.Text);
        Assert.Equal([photo], second.Attachments);
        Assert.NotNull(second.Reactions);
        var reaction = Assert.Single(second.Reactions);
        Assert.Equal("👍", reaction.Emoji);
        Assert.Equal(2, reaction.Count);
        Assert.Equal([_alice.Username, _bob.Username], reaction.Usernames);
    }

    [Fact]
    public async Task ToggleReaction_AddsThenRemoves()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("react", ct);

        var added = await Messages.ToggleReactionAsync(message.Id, _bob.Id, "🔥", ct);
        var removed = await Messages.ToggleReactionAsync(message.Id, _bob.Id, "🔥", ct);

        Assert.NotNull(added);
        Assert.Equal([_bob.Username], Assert.Single(added).Usernames);
        Assert.NotNull(removed);
        Assert.Empty(removed);
    }

    [Fact]
    public async Task ToggleReaction_RemovesOnlyOwnMatchingEmoji()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("react", ct);
        await Messages.ToggleReactionAsync(message.Id, _alice.Id, "👍", ct);
        await Messages.ToggleReactionAsync(message.Id, _bob.Id, "👍", ct);
        await Messages.ToggleReactionAsync(message.Id, _bob.Id, "🔥", ct);

        var result = await Messages.ToggleReactionAsync(message.Id, _bob.Id, "👍", ct);

        Assert.NotNull(result);
        Assert.Equal(2, result.Count);
        Assert.Equal([_alice.Username], Assert.Single(result, r => r.Emoji == "👍").Usernames);
        Assert.Equal([_bob.Username], Assert.Single(result, r => r.Emoji == "🔥").Usernames);
    }

    [Fact]
    public async Task ToggleReaction_SimultaneousCalls_AreAppliedOneAfterAnother()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("race", ct);

        for (int i = 0; i < 20; i++)
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                Task.Run(() => Messages.ToggleReactionAsync(message.Id, _bob.Id, "👍", ct), ct)));
        }

        var fetched = await Messages.GetMessageAsync(message.Id, ct);
        Assert.NotNull(fetched);
        Assert.Empty(fetched.Reactions!);
    }

    [Fact]
    public async Task Reactions_UsernamesAreSortedLikeOtherUserLists()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("sorting", ct);
        foreach (string username in new[] { "a_b", "a0b" })
        {
            var account = TestData.MakeAccount(username);
            Assert.True(await Users.TryCreateAccountAsync(account, ct));
            Assert.NotNull(await Messages.ToggleReactionAsync(message.Id, account.Id, "👍", ct));
        }

        var fetched = await Messages.GetMessageAsync(message.Id, ct);

        Assert.NotNull(fetched);
        Assert.Equal(["a0b", "a_b"], Assert.Single(fetched.Reactions!).Usernames);
    }

    [Fact]
    public async Task ToggleReaction_OutOfOrderInserts_SortsByEmojiOrdinalThenUsernames()
    {
        var ct = TestContext.Current.CancellationToken;
        var carol = TestData.MakeAccount("carol_" + TestData.Suffix());
        Assert.True(await Users.TryCreateAccountAsync(carol, ct));
        var message = await SendAsync("order", ct);

        await Messages.ToggleReactionAsync(message.Id, carol.Id, "🔥", ct);
        await Messages.ToggleReactionAsync(message.Id, _bob.Id, "🔥", ct);
        await Messages.ToggleReactionAsync(message.Id, _alice.Id, "🔥", ct);
        await Messages.ToggleReactionAsync(message.Id, _alice.Id, "👍", ct);
        await Messages.ToggleReactionAsync(message.Id, _alice.Id, "❤️", ct);
        var result = await Messages.ToggleReactionAsync(message.Id, _bob.Id, ":)", ct);

        Assert.NotNull(result);
        string[] expectedEmojis = [":)", "❤️", "👍", "🔥"];
        Assert.Equal(expectedEmojis, result.Select(r => r.Emoji));
        string[] expectedUsers = [_alice.Username, _bob.Username, carol.Username];
        Assert.Equal(expectedUsers, Assert.Single(result, r => r.Emoji == "🔥").Usernames);
    }

    [Fact]
    public async Task ToggleReaction_NullEmoji_ThrowsArgumentNullException()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            Messages.ToggleReactionAsync(Guid.NewGuid(), _alice.Id, null!, ct));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task ToggleReaction_EmptyOrWhitespaceEmoji_ThrowsArgumentException(string invalid)
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Messages.ToggleReactionAsync(Guid.NewGuid(), _alice.Id, invalid, ct));
    }

    [Fact]
    public async Task ToggleReaction_UnknownMessageOrUser_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("react", ct);

        Assert.Null(await Messages.ToggleReactionAsync(Guid.NewGuid(), _bob.Id, "👍", ct));
        Assert.Null(await Messages.ToggleReactionAsync(message.Id, Guid.NewGuid(), "👍", ct));
    }

    [Fact]
    public async Task ToggleReaction_ConcurrentIdenticalAdds_DoesNotThrow()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("race", ct);

        await Task.WhenAll(
            Messages.ToggleReactionAsync(message.Id, _alice.Id, "👍", ct),
            Messages.ToggleReactionAsync(message.Id, _alice.Id, "👍", ct));
    }

    [Fact]
    public async Task EditMessage_KeepsAttachmentAndReactions()
    {
        var ct = TestContext.Current.CancellationToken;
        var photo = await UploadPhotoAsync(_alice, ct);
        var message = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "before", [photo.Id], ct);
        Assert.NotNull(message);
        await Messages.ToggleReactionAsync(message.Id, _bob.Id, "👍", ct);

        var edited = await Messages.EditMessageAsync(message.Id, "after", _alice.Id, ct);

        Assert.NotNull(edited);
        Assert.Equal("after", edited.Text);
        Assert.Equal([photo], edited.Attachments);
        Assert.NotNull(edited.Reactions);
        Assert.Single(edited.Reactions);
    }

    [Fact]
    public async Task DeleteMessage_CascadesToReactions()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("delete", ct);
        await Messages.ToggleReactionAsync(message.Id, _bob.Id, "👍", ct);

        Assert.True(await Messages.DeleteMessageAsync(message.Id, _alice.Id, ct));

        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM MessageReactions;";
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync(ct)));
    }

    [Fact]
    public async Task MessageReactions_PrimaryKeyIsMessageUserEmoji()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendAsync("key", ct);
        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT group_concat(name) FROM (SELECT name FROM pragma_table_info('MessageReactions') WHERE pk > 0 ORDER BY pk);";
        Assert.Equal("MessageId,UserId,Emoji", (string?)await command.ExecuteScalarAsync(ct));

        command.CommandText = "INSERT INTO MessageReactions (MessageId, UserId, Emoji) VALUES ($message, $user, 'x');";
        command.Parameters.AddWithValue("$message", TempDbScope.ToSqliteGuid(message.Id));
        command.Parameters.AddWithValue("$user", TempDbScope.ToSqliteGuid(_bob.Id));
        await command.ExecuteNonQueryAsync(ct);
        var ex = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync(ct));
        Assert.Equal(SqliteConstraintPrimaryKey, ex.SqliteExtendedErrorCode);
    }

    [Theory]
    [InlineData(false, false, "text")]
    [InlineData(true, true, "text")]
    [InlineData(true, false, "   ")]
    public async Task Messages_CheckConstraintsRejectInvalidRows(bool hasRecipient, bool hasRoom, string content)
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await _scope.Repository.CreateRoomAsync(_alice.Id, "room", null, true, ct);
        Assert.NotNull(room);

        var ex = await Assert.ThrowsAsync<SqliteException>(() => InsertRawMessageAsync(
            hasRecipient ? _bob.Id : null, hasRoom ? room.Id : null, content, ct));

        Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Messages_WithExactlyOneTarget_AreAccepted(bool toRoom)
    {
        var ct = TestContext.Current.CancellationToken;
        var room = await _scope.Repository.CreateRoomAsync(_alice.Id, "room", null, true, ct);
        Assert.NotNull(room);

        Assert.Equal(1, await InsertRawMessageAsync(toRoom ? null : _bob.Id, toRoom ? room.Id : null, "text", ct));
    }

    private async Task<int> InsertRawMessageAsync(Guid? recipientId, Guid? roomId, string content, CancellationToken ct)
    {
        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Messages (Id, SenderId, RecipientId, RoomId, Content, SentAt, IsEdited) " +
            "VALUES ($id, $sender, $recipient, $room, $content, 1, 0);";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(Guid.NewGuid()));
        command.Parameters.AddWithValue("$sender", TempDbScope.ToSqliteGuid(_alice.Id));
        command.Parameters.AddWithValue("$recipient", recipientId is { } r ? TempDbScope.ToSqliteGuid(r) : DBNull.Value);
        command.Parameters.AddWithValue("$room", roomId is { } o ? TempDbScope.ToSqliteGuid(o) : DBNull.Value);
        command.Parameters.AddWithValue("$content", content);
        return await command.ExecuteNonQueryAsync(ct);
    }
}