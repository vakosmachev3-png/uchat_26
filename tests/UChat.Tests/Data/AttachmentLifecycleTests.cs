using System.IO.Compression;
using System.Text;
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

    private Task<StoredAttachment> SaveAsync(string content, CancellationToken ct) =>
        _storage.SaveAsync(new MemoryStream(Encoding.UTF8.GetBytes(content)), "file.txt", "text/plain", ct);

    private async Task<ChatMessage> SendFileAsync(string content, CancellationToken ct)
    {
        var message = await Messages.AddMessageAsync(_alice.Id, _bob.Id, null, await SaveAsync(content, ct), ct);
        Assert.NotNull(message);
        Assert.NotNull(message.Attachment);
        return message;
    }

    private static string[] StoredFiles() => Directory.GetFiles(AttachmentStorage.StorageDirectory);

    [Fact]
    public async Task Download_SenderAndRecipient_ReceiveContentAndMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("secret", ct);

        foreach (Guid userId in new[] { _alice.Id, _bob.Id })
        {
            var download = await _storage.OpenReadAsync(message.Attachment!.Url, userId, ct);
            Assert.NotNull(download);
            Assert.Equal(message.Attachment, download.Attachment);
            using var reader = new StreamReader(download.Content);
            Assert.Equal("secret", await reader.ReadToEndAsync(ct));
        }
    }

    [Fact]
    public async Task Download_UnrelatedOrUnknownUser_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("secret", ct);

        Assert.Null(await _storage.OpenReadAsync(message.Attachment!.Url, _carol.Id, ct));
        Assert.Null(await _storage.OpenReadAsync(message.Attachment.Url, Guid.NewGuid(), ct));
        Assert.Null(await _storage.OpenReadAsync(message.Attachment.Url, Guid.Empty, ct));
    }

    [Fact]
    public async Task Download_FileNotAttachedToMessage_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var saved = await SaveAsync("not sent", ct);

        Assert.Null(await _storage.OpenReadAsync(saved.Url, _alice.Id, ct));
    }

    [Fact]
    public async Task DeleteMessage_DeletesOnlyItsOwnFile()
    {
        var ct = TestContext.Current.CancellationToken;
        var victim = await SendFileAsync("delete me", ct);
        var sibling = await SendFileAsync("keep me", ct);

        Assert.True(await Messages.DeleteMessageAsync(victim.Id, _alice.Id, ct));

        string file = Assert.Single(StoredFiles());
        Assert.EndsWith(Path.GetFileName(file), sibling.Attachment!.Url, StringComparison.Ordinal);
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
        var download = await _storage.OpenReadAsync(message.Attachment!.Url, _bob.Id, ct);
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
    public async Task AddMessage_FileOfAnotherMessage_Throws()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("once", ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Messages.AddMessageAsync(_carol.Id, _alice.Id, "mine now", message.Attachment, ct));
    }

    [Fact]
    public async Task OversizedAttachmentOrAvatar_Throws()
    {
        var ct = TestContext.Current.CancellationToken;
        var attachment = new StoredAttachment("/uploads/a", "a.bin", "application/octet-stream", AttachmentStorage.MaxFileSizeBytes + 1);
        byte[] avatar = new byte[AttachmentStorage.MaxFileSizeBytes + 1];

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Messages.AddMessageAsync(_alice.Id, _bob.Id, "big", attachment, ct));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Users.UpdateProfileAsync(_alice.Id, null, null, _alice.Email, null, null, avatar, ct));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Users.TryCreateAccountAsync(TestData.MakeAccount("big_" + TestData.Suffix()) with { AvatarData = avatar }, ct));
    }

    [Fact]
    public async Task Backup_ContainsDatabaseAndUploadsAndCanBeRestored()
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await SendFileAsync("backed up", ct);
        await File.WriteAllTextAsync(Path.Combine(AttachmentStorage.StorageDirectory, "unfinished.tmp"), "x", ct);
        string destination = Path.Combine(_scope.RootPath, "backups");

        string backup = await new BackupService().CreateBackupAsync(destination, ct);

        Assert.Equal(backup, Assert.Single(Directory.GetFiles(destination)));
        string restored = Path.Combine(_scope.RootPath, "restored");
        ZipFile.ExtractToDirectory(backup, restored);
        Assert.Equal(
            ["uchat.db", message.Attachment!.Url.TrimStart('/')],
            Directory.GetFiles(restored, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(restored, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));

        Assert.True(await Messages.DeleteMessageAsync(message.Id, _alice.Id, ct));
        Environment.SetEnvironmentVariable("UCHAT_DATA", restored);

        var restoredMessage = Assert.Single(await Messages.GetConversationAsync(_alice.Id, _bob.Id, ct));
        Assert.Equal(message.Attachment, restoredMessage.Attachment);
        var download = await _storage.OpenReadAsync(message.Attachment.Url, _bob.Id, ct);
        Assert.NotNull(download);
        using var reader = new StreamReader(download.Content);
        Assert.Equal("backed up", await reader.ReadToEndAsync(ct));
    }

    [Fact]
    public async Task Backup_WithoutUploads_ContainsDatabaseOnly()
    {
        var ct = TestContext.Current.CancellationToken;

        string backup = await new BackupService().CreateBackupAsync(Path.Combine(_scope.RootPath, "backups"), ct);

        using var archive = ZipFile.OpenRead(backup);
        Assert.Equal("uchat.db", Assert.Single(archive.Entries).FullName);
    }

    private sealed class FailingStorage : IAttachmentStorage
    {
        public Task<StoredAttachment> SaveAsync(Stream content, string fileName, string contentType, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AttachmentDownload?> OpenReadAsync(string url, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public bool Delete(string url) => throw new IOException("locked");
    }
}
