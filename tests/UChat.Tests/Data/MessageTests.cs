using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class MessageTests : IAsyncLifetime
{
    private TempDbScope _scope = null!;
    private IUserRepository Users => _scope.Repository;
    private IMessageRepository Messages => _scope.Repository;

    private string _s = string.Empty;
    private StoredAccount _alice = null!;
    private StoredAccount _bob = null!;
    private StoredAccount _carol = null!;
    private readonly Guid _ghostId = Guid.NewGuid();
    private readonly Guid _anotherGhostId = Guid.NewGuid();

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            _scope = await TempDbScope.CreateInitializedAsync("uchat_messages_", ct);
            _s = TestData.Suffix();
            _alice = TestData.MakeAccount("msg_alice_" + _s);
            _bob = TestData.MakeAccount("msg_bob_" + _s);
            _carol = TestData.MakeAccount("msg_carol_" + _s);

            Assert.True(await Users.TryCreateAccountAsync(_alice, ct));
            Assert.True(await Users.TryCreateAccountAsync(_bob, ct));
            Assert.True(await Users.TryCreateAccountAsync(_carol, ct));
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

    [Fact]
    public async Task AddMessage_ValidUsers_ReturnsPopulatedUtcMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);

        var message = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Hi Bob!", ct);

        Assert.NotNull(message);
        Assert.NotEqual(Guid.Empty, message.Id);
        Assert.Equal(_alice.Id, message.From);
        Assert.Equal(_bob.Id, message.To);
        Assert.Equal("Hi Bob!", message.Text);
        Assert.False(message.IsEdited);
        Assert.Null(message.EditedAt);
        Assert.Equal(TimeSpan.Zero, message.SentAt.Offset);
        Assert.InRange(message.SentAt, before, DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task AddMessage_UnknownSender_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Messages.AddMessageAsync(_ghostId, _bob.Id, "boo", ct));
    }

    [Fact]
    public async Task AddMessage_UnknownRecipient_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Messages.AddMessageAsync(_alice.Id, _ghostId, "boo", ct));
    }

    [Fact]
    public async Task AddMessage_BothUsersUnknown_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Messages.AddMessageAsync(_ghostId, _anotherGhostId, "boo", ct));
    }

    [Fact]
    public async Task AddMessage_NullText_ThrowsArgumentNullExceptionBeforeDb()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            Messages.AddMessageAsync(_ghostId, _anotherGhostId, null!, ct));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task AddMessage_EmptyOrWhitespace_ThrowsArgumentExceptionBeforeDb(string invalid)
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Messages.AddMessageAsync(_ghostId, _anotherGhostId, invalid, ct));
    }

    [Theory]
    [InlineData("  padded text  ")]
    [InlineData("line1\nline2")]
    [InlineData("Привіт, світе! 🚀🔥")]
    public async Task AddMessage_PreservesWhitespaceMultilineCyrillicAndEmoji(string payload)
    {
        var ct = TestContext.Current.CancellationToken;
        var created = await Messages.AddMessageAsync(_alice.Id, _bob.Id, payload, ct);
        Assert.NotNull(created);
        Assert.Equal(payload, created.Text);

        var fetched = await Messages.GetMessageAsync(created.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(payload, fetched.Text);
    }

    [Fact]
    public async Task AddMessage_SelfMessage_SucceedsAndReturnedOnceInConversation()
    {
        var ct = TestContext.Current.CancellationToken;
        var selfMsg = await Messages.AddMessageAsync(_alice.Id, _alice.Id, "Note to self", ct);
        Assert.NotNull(selfMsg);
        Assert.Equal(_alice.Id, selfMsg.From);
        Assert.Equal(_alice.Id, selfMsg.To);

        var conv = await Messages.GetConversationAsync(_alice.Id, _alice.Id, ct);
        Assert.Single(conv, m => m.Id == selfMsg.Id);
        Assert.All(conv, m =>
        {
            Assert.Equal(_alice.Id, m.From);
            Assert.Equal(_alice.Id, m.To);
        });
    }

    [Fact]
    public async Task GetMessage_ValidId_ReturnsMatchingMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Hi Bob!", ct);
        Assert.NotNull(created);

        var fetched = await Messages.GetMessageAsync(created.Id, ct);

        Assert.NotNull(fetched);
        Assert.Equal(created.Id, fetched.Id);
        Assert.Equal(_alice.Id, fetched.From);
        Assert.Equal(_bob.Id, fetched.To);
        Assert.Equal("Hi Bob!", fetched.Text);
        Assert.Equal(created.SentAt, fetched.SentAt);
        Assert.Equal(TimeSpan.Zero, fetched.SentAt.Offset);
        Assert.False(fetched.IsEdited);
        Assert.Null(fetched.EditedAt);
    }

    [Fact]
    public async Task GetMessage_UnknownId_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Messages.GetMessageAsync(_ghostId, ct));
    }

    [Fact]
    public async Task GetMessage_EmptyGuid_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Messages.GetMessageAsync(Guid.Empty, ct));
    }

    [Fact]
    public async Task DeleteMessage_SenderDeletesOwnMessage_ReturnsTrueAndRemovesMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var messageToDelete = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "I will delete this", ct);
        Assert.NotNull(messageToDelete);

        Assert.True(await Messages.DeleteMessageAsync(messageToDelete.Id, _alice.Id, ct));
        Assert.Null(await Messages.GetMessageAsync(messageToDelete.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_LeavesSiblingMessagesAndUsersIntact()
    {
        var ct = TestContext.Current.CancellationToken;
        var victim = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Delete only me", ct);
        var sibling = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Keep me", ct);
        Assert.NotNull(victim);
        Assert.NotNull(sibling);

        Assert.True(await Messages.DeleteMessageAsync(victim.Id, _alice.Id, ct));
        Assert.Null(await Messages.GetMessageAsync(victim.Id, ct));
        Assert.NotNull(await Messages.GetMessageAsync(sibling.Id, ct));
        Assert.NotNull(await Users.FindAccountByIdAsync(_alice.Id, ct));
        Assert.NotNull(await Users.FindAccountByIdAsync(_bob.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_UnknownMessageId_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.False(await Messages.DeleteMessageAsync(_ghostId, _alice.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_RecipientCannotDelete_ReturnsFalseAndKeepsMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var messageToDelete = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Bob cannot delete this", ct);
        Assert.NotNull(messageToDelete);

        Assert.False(await Messages.DeleteMessageAsync(messageToDelete.Id, _bob.Id, ct));
        Assert.NotNull(await Messages.GetMessageAsync(messageToDelete.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_UnrelatedUserCannotDelete_ReturnsFalseAndKeepsMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var messageToDelete = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Carol cannot delete this", ct);
        Assert.NotNull(messageToDelete);

        Assert.False(await Messages.DeleteMessageAsync(messageToDelete.Id, _carol.Id, ct));
        Assert.NotNull(await Messages.GetMessageAsync(messageToDelete.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_GhostUserCannotDelete_ReturnsFalseAndKeepsMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var messageToDelete = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Ghost cannot delete this", ct);
        Assert.NotNull(messageToDelete);

        Assert.False(await Messages.DeleteMessageAsync(messageToDelete.Id, _ghostId, ct));
        Assert.NotNull(await Messages.GetMessageAsync(messageToDelete.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_AlreadyDeleted_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        var msg = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Delete me twice", ct);
        Assert.NotNull(msg);

        Assert.True(await Messages.DeleteMessageAsync(msg.Id, _alice.Id, ct));
        Assert.False(await Messages.DeleteMessageAsync(msg.Id, _alice.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_ConcurrentDeletes_OnlyOneSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        var msg = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Race condition delete", ct);
        Assert.NotNull(msg);

        bool[] results = await Task.WhenAll(
            Messages.DeleteMessageAsync(msg.Id, _alice.Id, ct),
            Messages.DeleteMessageAsync(msg.Id, _alice.Id, ct),
            Messages.DeleteMessageAsync(msg.Id, _alice.Id, ct));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(2, results.Count(r => !r));
        Assert.Null(await Messages.GetMessageAsync(msg.Id, ct));
    }

    [Fact]
    public async Task EditMessage_SenderUpdatesTextAndFlags_PreservesImmutableFields()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Original text", ct);
        Assert.NotNull(original);

        var edited = await Messages.EditMessageAsync(original.Id, "Edited text", _alice.Id, ct);
        Assert.NotNull(edited);
        Assert.Equal(original.Id, edited.Id);
        Assert.Equal(original.From, edited.From);
        Assert.Equal(original.To, edited.To);
        Assert.Equal(original.SentAt, edited.SentAt);
        Assert.Equal("Edited text", edited.Text);
        Assert.True(edited.IsEdited);
        Assert.NotNull(edited.EditedAt);
        Assert.Equal(TimeSpan.Zero, edited.EditedAt?.Offset);
        Assert.True(edited.EditedAt >= original.SentAt);

        var fetched = await Messages.GetMessageAsync(original.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(edited.Id, fetched.Id);
        Assert.Equal(edited.From, fetched.From);
        Assert.Equal(edited.To, fetched.To);
        Assert.Equal(original.SentAt, fetched.SentAt);
        Assert.Equal(edited.EditedAt, fetched.EditedAt);
        Assert.Equal("Edited text", fetched.Text);
        Assert.True(fetched.IsEdited);
    }

    [Fact]
    public async Task EditMessage_IdenticalText_SetsIsEditedAndEditedAt()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Same text", ct);
        Assert.NotNull(original);

        var edited = await Messages.EditMessageAsync(original.Id, "Same text", _alice.Id, ct);
        Assert.NotNull(edited);
        Assert.Equal("Same text", edited.Text);
        Assert.True(edited.IsEdited);
        Assert.NotNull(edited.EditedAt);
        Assert.Equal(original.SentAt, edited.SentAt);
        Assert.True(edited.EditedAt >= original.SentAt);
    }

    [Fact]
    public async Task EditMessage_NullText_ThrowsArgumentNullExceptionAndLeavesMessageIntact()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Stay intact", ct);
        Assert.NotNull(original);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            Messages.EditMessageAsync(original.Id, null!, _alice.Id, ct));

        var fetched = await Messages.GetMessageAsync(original.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("Stay intact", fetched.Text);
        Assert.False(fetched.IsEdited);
        Assert.Null(fetched.EditedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task EditMessage_EmptyOrWhitespace_ThrowsArgumentExceptionAndLeavesMessageIntact(string invalid)
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Stay intact", ct);
        Assert.NotNull(original);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Messages.EditMessageAsync(original.Id, invalid, _alice.Id, ct));

        var fetched = await Messages.GetMessageAsync(original.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("Stay intact", fetched.Text);
        Assert.False(fetched.IsEdited);
        Assert.Null(fetched.EditedAt);
    }

    [Fact]
    public async Task EditMessage_UnknownMessageId_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Messages.EditMessageAsync(_ghostId, "What have I edited????", _alice.Id, ct));
    }

    [Fact]
    public async Task EditMessage_RecipientCannotEdit_ReturnsNullAndLeavesMessageIntact()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Do not edit", ct);
        Assert.NotNull(original);

        Assert.Null(await Messages.EditMessageAsync(original.Id, "Hacked by Bob", _bob.Id, ct));

        var fetched = await Messages.GetMessageAsync(original.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("Do not edit", fetched.Text);
        Assert.False(fetched.IsEdited);
        Assert.Null(fetched.EditedAt);
    }

    [Fact]
    public async Task EditMessage_UnrelatedUserCannotEdit_ReturnsNullAndLeavesMessageIntact()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Do not edit", ct);
        Assert.NotNull(original);

        Assert.Null(await Messages.EditMessageAsync(original.Id, "Hacked by Carol", _carol.Id, ct));

        var fetched = await Messages.GetMessageAsync(original.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("Do not edit", fetched.Text);
        Assert.False(fetched.IsEdited);
        Assert.Null(fetched.EditedAt);
    }

    [Fact]
    public async Task EditMessage_GhostUserCannotEdit_ReturnsNullAndLeavesMessageIntact()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Do not edit", ct);
        Assert.NotNull(original);

        Assert.Null(await Messages.EditMessageAsync(original.Id, "Hacked by Ghost", _ghostId, ct));

        var fetched = await Messages.GetMessageAsync(original.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("Do not edit", fetched.Text);
        Assert.False(fetched.IsEdited);
        Assert.Null(fetched.EditedAt);
    }

    [Fact]
    public async Task EditMessage_DeletedMessage_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var msg = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Delete then edit", ct);
        Assert.NotNull(msg);
        Assert.True(await Messages.DeleteMessageAsync(msg.Id, _alice.Id, ct));

        Assert.Null(await Messages.EditMessageAsync(msg.Id, "Too late", _alice.Id, ct));
    }

    [Fact]
    public async Task EditMessage_MultipleEdits_UpdatesTextAndEditedAtPreservesSentAt()
    {
        var ct = TestContext.Current.CancellationToken;
        var msg = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Version 1", ct);
        Assert.NotNull(msg);

        var firstEdit = await Messages.EditMessageAsync(msg.Id, "Version 2", _alice.Id, ct);
        Assert.NotNull(firstEdit);
        Assert.Equal("Version 2", firstEdit.Text);
        Assert.True(firstEdit.IsEdited);

        var secondEdit = await Messages.EditMessageAsync(msg.Id, "Version 3", _alice.Id, ct);
        Assert.NotNull(secondEdit);
        Assert.Equal(msg.Id, secondEdit.Id);
        Assert.Equal(msg.From, secondEdit.From);
        Assert.Equal(msg.To, secondEdit.To);
        Assert.Equal(msg.SentAt, secondEdit.SentAt);
        Assert.Equal("Version 3", secondEdit.Text);
        Assert.True(secondEdit.IsEdited);
        Assert.True(secondEdit.EditedAt >= firstEdit.EditedAt);

        var fetched = await Messages.GetMessageAsync(msg.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("Version 3", fetched.Text);
        Assert.Equal(secondEdit.EditedAt, fetched.EditedAt);
        Assert.Equal(msg.SentAt, fetched.SentAt);
    }

    [Fact]
    public async Task GetConversation_ContainsExpectedMessagesAndExcludesOtherConversations()
    {
        var ct = TestContext.Current.CancellationToken;
        var m1 = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Hi Bob!", ct);
        var m2 = await Messages.AddMessageAsync(_bob.Id, _alice.Id, "Hello Alice!", ct);
        var m3 = await Messages.AddMessageAsync(_alice.Id, _carol.Id, "Hey Carol", ct);
        Assert.NotNull(m1);
        Assert.NotNull(m2);
        Assert.NotNull(m3);

        var conv = await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct);

        Assert.Contains(conv, m => m.Id == m1.Id && m.Text == "Hi Bob!" && m.From == _alice.Id && m.To == _bob.Id);
        Assert.Contains(conv, m => m.Id == m2.Id && m.Text == "Hello Alice!" && m.From == _bob.Id && m.To == _alice.Id);
        Assert.DoesNotContain(conv, m => m.Id == m3.Id);
    }

    [Fact]
    public async Task GetConversation_ArgumentOrderDoesNotMatter()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.NotNull(await Messages.AddMessageAsync(_alice.Id, _bob.Id, "First", ct));
        Assert.NotNull(await Messages.AddMessageAsync(_bob.Id, _alice.Id, "Second", ct));

        var a = await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct);
        var b = await Messages.GetConversationAsync(_bob.Id, _alice.Id, ct);

        Assert.Equal(a.Select(m => m.Id), b.Select(m => m.Id));
    }

    [Fact]
    public async Task GetConversation_OrderedBySentAtThenId()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.NotNull(await Messages.AddMessageAsync(_alice.Id, _bob.Id, "One", ct));
        Assert.NotNull(await Messages.AddMessageAsync(_bob.Id, _alice.Id, "Two", ct));
        Assert.NotNull(await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Three", ct));

        var conv = await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct);
        var expectedIds = conv
            .OrderBy(m => m.SentAt)
            .ThenBy(m => TempDbScope.ToSqliteGuid(m.Id), StringComparer.Ordinal)
            .Select(m => m.Id);

        Assert.Equal(expectedIds, conv.Select(m => m.Id));
    }

    [Fact]
    public async Task GetConversation_SameTickTieBreakerOrdersById()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Tie 1", ct);
        var second = await Messages.AddMessageAsync(_bob.Id, _alice.Id, "Tie 2", ct);
        Assert.NotNull(first);
        Assert.NotNull(second);

        long fixedTicks = DateTimeOffset.UtcNow.UtcTicks;
        await using (var connection = await _scope.OpenConnectionAsync(foreignKeys: true, ct))
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE Messages SET SentAt = $ticks WHERE Id IN ($id1, $id2);";
            cmd.Parameters.AddWithValue("$ticks", fixedTicks);
            cmd.Parameters.AddWithValue("$id1", TempDbScope.ToSqliteGuid(first.Id));
            cmd.Parameters.AddWithValue("$id2", TempDbScope.ToSqliteGuid(second.Id));
            Assert.Equal(2, await cmd.ExecuteNonQueryAsync(ct));
        }

        var conv = await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct);
        Guid[] expectedIds = new[] { first.Id, second.Id }
            .OrderBy(TempDbScope.ToSqliteGuid, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expectedIds, conv.Select(m => m.Id));
    }

    [Fact]
    public async Task GetConversation_ReflectsEditedMessageAndOmitsDeletedMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var toEdit = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Before conv edit", ct);
        var toDelete = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Before conv delete", ct);
        Assert.NotNull(toEdit);
        Assert.NotNull(toDelete);

        var edited = await Messages.EditMessageAsync(toEdit.Id, "After conv edit", _alice.Id, ct);
        Assert.NotNull(edited);
        Assert.True(await Messages.DeleteMessageAsync(toDelete.Id, _alice.Id, ct));

        var conv = await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct);
        var convEdited = Assert.Single(conv, m => m.Id == toEdit.Id);
        Assert.Equal("After conv edit", convEdited.Text);
        Assert.True(convEdited.IsEdited);
        Assert.Equal(edited.EditedAt, convEdited.EditedAt);
        Assert.DoesNotContain(conv, m => m.Id == toDelete.Id);
    }

    [Fact]
    public async Task GetConversation_AliceCarol_IsolatedToOneMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var m1 = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Hi Bob!", ct);
        var m2 = await Messages.AddMessageAsync(_bob.Id, _alice.Id, "Hello Alice!", ct);
        var m3 = await Messages.AddMessageAsync(_alice.Id, _carol.Id, "Hey Carol", ct);
        Assert.NotNull(m1);
        Assert.NotNull(m2);
        Assert.NotNull(m3);

        var conv = await Messages.GetConversationAsync(_alice.Id, _carol.Id, ct);

        var single = Assert.Single(conv);
        Assert.Equal(m3.Id, single.Id);
        Assert.DoesNotContain(conv, m => m.Id == m1.Id || m.Id == m2.Id);
    }

    [Fact]
    public async Task GetConversation_NoMessages_ReturnsEmptyList()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Empty(await Messages.GetConversationAsync(_bob.Id, _carol.Id, ct));
    }

    [Fact]
    public async Task GetConversation_UnknownUser_ReturnsEmptyList()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Empty(await Messages.GetConversationAsync(_alice.Id, _ghostId, ct));
    }

    [Fact]
    public async Task MessageRepository_PreCanceledToken_ThrowsOperationCanceledException()
    {
        var ct = TestContext.Current.CancellationToken;
        var msg = await Messages.AddMessageAsync(_alice.Id, _bob.Id, "Cancel test", ct);
        Assert.NotNull(msg);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Messages.AddMessageAsync(_alice.Id, _bob.Id, "Should not save", cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Messages.AddMessageAsync(
                _alice.Id,
                _bob.Id,
                "Should not save",
                new StoredAttachment("/uploads/cancel", "c.txt", "text/plain", 1),
                cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Messages.GetMessageAsync(msg.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Messages.GetConversationAsync(_alice.Id, _bob.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Messages.DeleteMessageAsync(msg.Id, _alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Messages.EditMessageAsync(msg.Id, "Should not save", _alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Messages.ToggleReactionAsync(msg.Id, _alice.Id, "👍", cts.Token));

        Assert.NotNull(await Messages.GetMessageAsync(msg.Id, ct));
    }
}