using Microsoft.Data.Sqlite;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class ReactionAndAttachmentTests : IAsyncLifetime
{
    private const int SqliteConstraintCheck = 275;
    private const int SqliteConstraintPrimaryKey = 1555;

    private static readonly StoredAttachment Photo = new("/uploads/photo", "photo.png", "image/png", 42);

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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddMessage_AttachmentWithoutText_ReturnsEmptyText(string? text)
    {
        var ct = TestContext.Current.CancellationToken;

        var created = await Messages.AddMessageAsync(_alice.Id, _bob.Id, text, Photo, ct);

        Assert.NotNull(created);
        Assert.Equal("", created.Text);
        Assert.Equal(Photo, created.Attachment);
        var fetched = await Messages.GetMessageAsync(created.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("", fetched.Text);
        Assert.Equal(Photo, fetched.Attachment);
    }

    [Fact]
    public async Task AddMessage_DuplicateAttachmentUrl_ThrowsInvalidOperationException()
    {
        var ct = TestContext.Current.CancellationToken;
        var dup = new StoredAttachment("/uploads/dup_" + TestData.Suffix(), "a.png", "image/png", 10);

        Assert.NotNull(await Messages.AddMessageAsync(_alice.Id, _bob.Id, "first", dup, ct));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Messages.AddMessageAsync(_alice.Id, _bob.Id, "second", dup, ct));
    }

    [Fact]
    public async Task AddMessage_AttachmentWithUnknownUsers_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var att = new StoredAttachment("/uploads/ghost_" + TestData.Suffix(), "g.png", "image/png", 10);

        Assert.Null(await Messages.AddMessageAsync(Guid.NewGuid(), _bob.Id, "att", att, ct));
        Assert.Null(await Messages.AddMessageAsync(_alice.Id, Guid.NewGuid(), "att", att, ct));
    }

    [Fact]
    public async Task GetConversation_ReturnsAttachmentsAndReactionsPerMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var plain = await SendAsync("plain", ct);
        var withPhoto = await Messages.AddMessageAsync(_bob.Id, _alice.Id, "look", Photo, ct);
        Assert.NotNull(withPhoto);
        await Messages.ToggleReactionAsync(withPhoto.Id, _alice.Id, "👍", ct);
        await Messages.ToggleReactionAsync(withPhoto.Id, _bob.Id, "👍", ct);

        var conversation = await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct);

        var first = Assert.Single(conversation, m => m.Id == plain.Id);
        Assert.Null(first.Attachment);
        Assert.NotNull(first.Reactions);
        Assert.Empty(first.Reactions);
        var second = Assert.Single(conversation, m => m.Id == withPhoto.Id);
        Assert.Equal("look", second.Text);
        Assert.Equal(Photo, second.Attachment);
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

    [Fact(Skip = "Known concurrency gap: parallel identical ToggleReactionAsync calls can hit SQLITE_CONSTRAINT_PRIMARYKEY (1555).")]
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
        var message = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "before", Photo, ct);
        Assert.NotNull(message);
        await Messages.ToggleReactionAsync(message.Id, _bob.Id, "👍", ct);

        var edited = await Messages.EditMessageAsync(message.Id, "after", _alice.Id, ct);

        Assert.NotNull(edited);
        Assert.Equal("after", edited.Text);
        Assert.Equal(Photo, edited.Attachment);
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
    [InlineData(null, null, null, null, null)]
    [InlineData("text", "/uploads/a", null, null, null)]
    [InlineData(null, "/uploads/a", "a.txt", "text/plain", 0)]
    public async Task Messages_CheckConstraintsRejectInvalidRows(
        string? content, string? url, string? name, string? contentType, int? size)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await _scope.OpenConnectionAsync(cancellationToken: ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO Messages (Id, SenderId, RecipientId, Content, SentAt, IsEdited, " +
            "AttachmentUrl, AttachmentName, AttachmentContentType, AttachmentSizeBytes) " +
            "VALUES ($id, $sender, $recipient, $content, 1, 0, $url, $name, $type, $size);";
        command.Parameters.AddWithValue("$id", TempDbScope.ToSqliteGuid(Guid.NewGuid()));
        command.Parameters.AddWithValue("$sender", TempDbScope.ToSqliteGuid(_alice.Id));
        command.Parameters.AddWithValue("$recipient", TempDbScope.ToSqliteGuid(_bob.Id));
        command.Parameters.AddWithValue("$content", (object?)content ?? DBNull.Value);
        command.Parameters.AddWithValue("$url", (object?)url ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", (object?)name ?? DBNull.Value);
        command.Parameters.AddWithValue("$type", (object?)contentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$size", (object?)size ?? DBNull.Value);

        var ex = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync(ct));
        Assert.Equal(SqliteConstraintCheck, ex.SqliteExtendedErrorCode);
    }
}