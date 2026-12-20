using System.IO.Compression;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class AttachmentLifecycleTests : IAsyncLifetime
{
    private readonly AttachmentStorage _storage = new();
    private TempDbScope _scope = null!;
    private IUserRepository Users => _scope.Repository;
    private IMessageRepository Messages => _scope.Repository;

    private StoredAccount _alice = null!;
    private StoredAccount _bob = null!;
    private StoredAccount _carol = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            _scope = await TempDbScope.CreateInitializedAsync("uchat_lifecycle_", ct);
            _alice = TestData.MakeAccount("alice_" + TestData.Suffix());
            _bob = TestData.MakeAccount("bob_" + TestData.Suffix());
            _carol = TestData.MakeAccount("carol_" + TestData.Suffix());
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

    private async Task<ChatMessage> SendFilesAsync(string? text, CancellationToken ct, params string[] contents)
    {
        var ids = new List<Guid>();
        foreach (string content in contents)
            ids.Add((await TestData.UploadAsync(_alice.Id, content, ct)).Id);
        var message = await Messages.AddMessageAsync(_alice.Id, _bob.Id, text, ids, ct);
        Assert.NotNull(message);
        Assert.Equal(contents.Length, message.Attachments?.Count);
        return message;
    }

    private Task<ChatMessage> SendFileAsync(string content, CancellationToken ct) => SendFilesAsync(null, ct, content);

    private static string[] StoredFiles() => Directory.GetFiles(AttachmentStorage.StorageDirectory);

    [Fact]
    public async Task Download_SenderAndRecipient_ReceiveContentAndMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("secret", ct);

        foreach (Guid userId in new[] { _alice.Id, _bob.Id })
        {
            var download = await _storage.OpenReadAsync(message.Attachments![0].Id, userId, ct);
            Assert.Equal("secret", await TestData.ReadAsync(download, ct));
            Assert.Equal(message.Attachments[0], download!.Attachment);
        }
    }

    [Fact]
    public async Task Download_UnrelatedOrUnknownUser_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("secret", ct);

        Assert.Null(await _storage.OpenReadAsync(message.Attachments![0].Id, _carol.Id, ct));
        Assert.Null(await _storage.OpenReadAsync(message.Attachments![0].Id, Guid.NewGuid(), ct));
        Assert.Null(await _storage.OpenReadAsync(message.Attachments![0].Id, Guid.Empty, ct));
    }

    [Fact]
    public async Task Download_FileNotSentYet_IsAvailableOnlyToUploader()
    {
        var ct = TestContext.Current.CancellationToken;
        var saved = await TestData.UploadAsync(_alice.Id, "draft", ct);

        Assert.Equal("draft", await TestData.ReadAsync(await _storage.OpenReadAsync(saved.Id, _alice.Id, ct), ct));
        Assert.Null(await _storage.OpenReadAsync(saved.Id, _bob.Id, ct));
    }

    [Fact]
    public async Task Download_RoomFile_FollowsCurrentMembership()
    {
        var ct = TestContext.Current.CancellationToken;
        IRoomRepository rooms = _scope.Repository;
        var room = await rooms.CreateRoomAsync(_alice.Id, "files", null, false, ct);
        Assert.NotNull(room);
        Assert.True(await rooms.AddRoomMemberAsync(room.Id, _bob.Id, ct));
        var file = await TestData.UploadAsync(_bob.Id, "room file", ct);
        Assert.NotNull(await Messages.AddRoomMessageAsync(_bob.Id, room.Id, null, [file.Id], ct));

        Assert.Equal("room file", await TestData.ReadAsync(await _storage.OpenReadAsync(file.Id, _alice.Id, ct), ct));
        Assert.Null(await _storage.OpenReadAsync(file.Id, _carol.Id, ct));

        Assert.True(await rooms.AddRoomMemberAsync(room.Id, _carol.Id, ct));
        Assert.Equal("room file", await TestData.ReadAsync(await _storage.OpenReadAsync(file.Id, _carol.Id, ct), ct));

        Assert.True(await rooms.RemoveRoomMemberAsync(room.Id, _bob.Id, ct));
        Assert.Null(await _storage.OpenReadAsync(file.Id, _bob.Id, ct));
    }

    [Fact]
    public async Task SeveralFiles_AreKeptInUploadOrderAndDeletedWithMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFilesAsync("three files", ct, "a", "bb", "ccc");

        var fetched = await Messages.GetMessageAsync(message.Id, ct);

        Assert.NotNull(fetched);
        Assert.Equal([1, 2, 3], fetched.Attachments!.Select(a => a.SizeBytes));
        Assert.Equal(message.Attachments, fetched.Attachments);
        Assert.Equal(3, StoredFiles().Length);

        Assert.True(await Messages.DeleteMessageAsync(message.Id, _alice.Id, ct));

        Assert.Empty(StoredFiles());
        foreach (var file in message.Attachments!)
            Assert.Null(await _storage.OpenReadAsync(file.Id, _alice.Id, ct));
    }

    [Fact]
    public async Task DeleteAttachment_OnlyUploaderAndNeverLeavesAnEmptyMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFilesAsync(null, ct, "first", "second");
        Guid first = message.Attachments![0].Id;
        Guid second = message.Attachments[1].Id;

        Assert.False(await _storage.DeleteAsync(first, _bob.Id, ct));
        Assert.True(await _storage.DeleteAsync(first, _alice.Id, ct));
        Assert.False(await _storage.DeleteAsync(second, _alice.Id, ct));

        var fetched = await Messages.GetMessageAsync(message.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(second, Assert.Single(fetched.Attachments!).Id);
        Assert.Single(StoredFiles());
    }

    [Fact]
    public async Task DeleteMessage_DeletesOnlyItsOwnFile()
    {
        var ct = TestContext.Current.CancellationToken;
        var victim = await SendFileAsync("delete me", ct);
        var sibling = await SendFileAsync("keep me", ct);

        Assert.True(await Messages.DeleteMessageAsync(victim.Id, _alice.Id, ct));

        string file = Assert.Single(StoredFiles());
        Assert.Equal(sibling.Attachments![0].Id.ToString("N"), Path.GetFileName(file));
    }

    [Fact]
    public async Task DeleteMessage_NotAllowed_KeepsFile()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("keep me", ct);

        Assert.False(await Messages.DeleteMessageAsync(message.Id, _bob.Id, ct));

        Assert.Single(StoredFiles());
    }

    [Fact]
    public async Task DeleteMessage_WhileFileIsBeingDownloaded_Succeeds()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("busy", ct);
        var download = await _storage.OpenReadAsync(message.Attachments![0].Id, _bob.Id, ct);
        Assert.NotNull(download);

        await using (download.Content)
            Assert.True(await Messages.DeleteMessageAsync(message.Id, _alice.Id, ct));

        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task DeleteMessage_FileCannotBeDeleted_KeepsMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("locked", ct);
        var repository = new SqliteChatRepository(new FailingStorage());

        await Assert.ThrowsAsync<IOException>(() => repository.DeleteMessageAsync(message.Id, _alice.Id, ct));

        Assert.NotNull(await Messages.GetMessageAsync(message.Id, ct));
        Assert.Single(StoredFiles());
    }

    [Fact]
    public async Task AddMessage_FileThatCannotBeUsed_ThrowsAndSendsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var sent = await SendFileAsync("once", ct);
        var foreign = await TestData.UploadAsync(_bob.Id, "from bob", ct);
        var own = await TestData.UploadAsync(_alice.Id, "fine", ct);

        foreach (Guid unusable in new[] { sent.Attachments![0].Id, foreign.Id, Guid.NewGuid() })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Messages.AddMessageAsync(_alice.Id, _bob.Id, "text", [own.Id, unusable], ct));
        }

        Assert.Single(await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct));
        Assert.NotNull(await Messages.AddMessageAsync(_alice.Id, _bob.Id, null, [own.Id, own.Id], ct));
    }

    [Fact]
    public async Task AddRoomMessage_UnusableAttachment_ThrowsAndSendsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        IRoomRepository rooms = _scope.Repository;
        var room = await rooms.CreateRoomAsync(_alice.Id, "media", null, true, ct);
        Assert.NotNull(room);
        Assert.True(await rooms.JoinRoomAsync(room.Id, _bob.Id, ct));
        var sent = await SendFileAsync("once", ct);
        var foreign = await TestData.UploadAsync(_bob.Id, "from bob", ct);
        var own = await TestData.UploadAsync(_alice.Id, "fine", ct);

        foreach (Guid unusable in new[] { sent.Attachments![0].Id, foreign.Id, Guid.NewGuid() })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Messages.AddRoomMessageAsync(_alice.Id, room.Id, "text", [own.Id, unusable], ct));
        }

        Assert.Empty(await Messages.GetRoomMessagesAsync(room.Id, _alice.Id, ct));
    }

    [Fact]
    public async Task AddRoomMessage_BlankWithoutAttachments_AndNonMemberWithAttachment()
    {
        var ct = TestContext.Current.CancellationToken;
        IRoomRepository rooms = _scope.Repository;
        var room = await rooms.CreateRoomAsync(_alice.Id, "media", null, false, ct);
        Assert.NotNull(room);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Messages.AddRoomMessageAsync(_alice.Id, room.Id, "   ", [], ct));

        var bobFile = await TestData.UploadAsync(_bob.Id, "outsider file", ct);
        Assert.Null(await Messages.AddRoomMessageAsync(_bob.Id, room.Id, null, [bobFile.Id], ct));
        Assert.Equal("outsider file", await TestData.ReadAsync(await _storage.OpenReadAsync(bobFile.Id, _bob.Id, ct), ct));
        Assert.Null(await _storage.OpenReadAsync(bobFile.Id, _alice.Id, ct));
    }

    [Fact]
    public async Task DeleteAttachment_MessageWithText_AllowsDeletingLastAttachment()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFilesAsync("still has text", ct, "only file");
        Guid fileId = message.Attachments![0].Id;

        Assert.True(await _storage.DeleteAsync(fileId, _alice.Id, ct));

        var fetched = await Messages.GetMessageAsync(message.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("still has text", fetched.Text);
        Assert.Empty(fetched.Attachments!);
        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task AddMessage_EmptyAttachmentIdsWithoutText_ThrowsArgumentException()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Messages.AddMessageAsync(_alice.Id, _bob.Id, "   ", [], ct));
    }

    [Fact]
    public async Task DeleteAttachment_UnsentFileByOtherUser_ReturnsFalseAndKeepsFile()
    {
        var ct = TestContext.Current.CancellationToken;
        var draft = await TestData.UploadAsync(_alice.Id, "draft", ct);

        Assert.False(await _storage.DeleteAsync(draft.Id, _bob.Id, ct));

        Assert.Single(StoredFiles());
        Assert.Equal("draft", await TestData.ReadAsync(await _storage.OpenReadAsync(draft.Id, _alice.Id, ct), ct));
    }

    [Fact]
    public async Task Backup_ContainsDatabaseAndUploadsAndCanBeRestored()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("backed up", ct);
        await File.WriteAllTextAsync(Path.Combine(AttachmentStorage.StorageDirectory, "unfinished.tmp"), "x", ct);
        string? avatar = await new AvatarStorage().SaveAsync(_alice.Id, new MemoryStream([1]), "image/png", ct);
        Assert.NotNull(avatar);
        string destination = Path.Combine(_scope.RootPath, "backups");

        string backup = await new BackupService().CreateBackupAsync(destination, ct);

        Assert.Equal(backup, Assert.Single(Directory.GetFiles(destination)));
        string restored = Path.Combine(_scope.RootPath, "restored");
        ZipFile.ExtractToDirectory(backup, restored);
        Assert.Equal(
            [avatar.TrimStart('/'), "uchat.db", $"uploads/{message.Attachments![0].Id:N}"],
            Directory.GetFiles(restored, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(restored, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));

        Assert.True(await Messages.DeleteMessageAsync(message.Id, _alice.Id, ct));
        Environment.SetEnvironmentVariable("UCHAT_DATA", restored);

        var restoredMessage = Assert.Single(await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct));
        Assert.Equal(message.Attachments, restoredMessage.Attachments);
        var download = await _storage.OpenReadAsync(message.Attachments![0].Id, _bob.Id, ct);
        Assert.Equal("backed up", await TestData.ReadAsync(download, ct));
    }

    [Fact]
    public async Task Backup_WithoutUploads_ContainsDatabaseOnly()
    {
        var ct = TestContext.Current.CancellationToken;

        string backup = await new BackupService().CreateBackupAsync(Path.Combine(_scope.RootPath, "backups"), ct);

        using var archive = ZipFile.OpenRead(backup);
        Assert.Equal("uchat.db", Assert.Single(archive.Entries).FullName);
    }

    [Fact]
    public async Task Backup_InvalidDirectoryOrCanceled_ThrowsAndLeavesNoFiles()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = new BackupService();

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.CreateBackupAsync(null!, ct));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateBackupAsync("   ", ct));

        string destination = Path.Combine(_scope.RootPath, "canceled_backups");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateBackupAsync(destination, cts.Token));
        Assert.Empty(Directory.GetFiles(destination));
    }

    private sealed class FailingStorage : IAttachmentStorage
    {
        public Task<StoredAttachment?> SaveAsync(Guid uploaderId, Stream content, string fileName, string contentType, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AttachmentDownload?> OpenReadAsync(Guid attachmentId, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid attachmentId, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public bool DeleteFile(Guid attachmentId) => throw new IOException("locked");
    }
}
