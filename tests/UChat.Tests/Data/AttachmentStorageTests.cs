using System.Text;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class AttachmentStorageTests : IAsyncLifetime
{
    private TempDbScope _scope = null!;
    private readonly AttachmentStorage _storage = new();

    private StoredAccount _alice = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _scope = await TempDbScope.CreateInitializedAsync("uchat_attachments_", ct);
        _alice = TestData.MakeAccount("alice_" + TestData.Suffix());
        Assert.True(await _scope.Repository.TryCreateAccountAsync(_alice, ct));
    }

    public ValueTask DisposeAsync() => _scope.DisposeAsync();

    private static MemoryStream Content(string text) => new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task Save_WritesFileToUploadsFolderAndReturnsMetadata()
    {
        var ct = TestContext.Current.CancellationToken;

        var saved = await _storage.SaveAsync(_alice.Id, Content("hello"), "notes.txt", "text/plain", ct);
        Assert.NotNull(saved);

        Assert.Equal("notes.txt", saved.FileName);
        Assert.Equal("text/plain", saved.ContentType);
        Assert.Equal(5, saved.SizeBytes);
        string file = Assert.Single(Directory.GetFiles(Path.Combine(_scope.DataDirectory, "uploads")));
        Assert.Equal("hello", await File.ReadAllTextAsync(file, ct));
        Assert.Equal(saved.Id.ToString("N"), Path.GetFileName(file));
    }

    [Fact]
    public async Task Save_SameFileNameTwice_KeepsBothFiles()
    {
        var ct = TestContext.Current.CancellationToken;

        var first = await _storage.SaveAsync(_alice.Id, Content("one"), "same.txt", "text/plain", ct);
        var second = await _storage.SaveAsync(_alice.Id, Content("two"), "same.txt", "text/plain", ct);

        Assert.NotEqual(first?.Id, second?.Id);
        Assert.Equal(2, Directory.GetFiles(AttachmentStorage.StorageDirectory).Length);
    }

    [Theory]
    [InlineData("../../evil.txt")]
    [InlineData("..\\..\\evil.txt")]
    [InlineData("C:\\temp\\evil.txt")]
    public async Task Save_FileNameWithPath_KeepsOnlyNameAndStaysInsideFolder(string fileName)
    {
        var ct = TestContext.Current.CancellationToken;

        var saved = await _storage.SaveAsync(_alice.Id, Content("x"), fileName, "text/plain", ct);
        Assert.NotNull(saved);

        Assert.Equal("evil.txt", saved.FileName);
        Assert.Equal(
            Directory.GetFiles(AttachmentStorage.StorageDirectory),
            Directory.GetFiles(_scope.RootPath, "*", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).StartsWith("uchat.db", StringComparison.Ordinal)));
        Assert.Single(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Save_EmptyContent_ThrowsAndLeavesNoFile()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _storage.SaveAsync(_alice.Id, Content(""), "empty.txt", "text/plain", ct));

        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Save_FileAtLimit_IsAccepted()
    {
        var ct = TestContext.Current.CancellationToken;
        using var content = new MemoryStream(new byte[AttachmentStorage.MaxFileSizeBytes]);

        var saved = await _storage.SaveAsync(_alice.Id, content, "max.bin", "application/octet-stream", ct);
        Assert.NotNull(saved);

        Assert.Equal(20 * 1024 * 1024, saved.SizeBytes);
    }

    [Fact]
    public async Task Save_FileOverLimit_ThrowsAndLeavesNoFile()
    {
        var ct = TestContext.Current.CancellationToken;
        using var content = new MemoryStream(new byte[AttachmentStorage.MaxFileSizeBytes + 1]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _storage.SaveAsync(_alice.Id, content, "big.bin", "application/octet-stream", ct));

        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Save_Canceled_ThrowsAndLeavesNoFile()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _storage.SaveAsync(_alice.Id, Content("x"), "canceled.txt", "text/plain", cts.Token));

        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Save_UnknownUploader_ReturnsNullAndLeavesNoFile()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await _storage.SaveAsync(Guid.NewGuid(), Content("x"), "a.txt", "text/plain", ct));

        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Delete_UnsentFile_RemovesItOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var saved = await TestData.UploadAsync(_alice.Id, "bye", ct);

        Assert.True(await _storage.DeleteAsync(saved.Id, _alice.Id, ct));
        Assert.False(await _storage.DeleteAsync(saved.Id, _alice.Id, ct));
        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
        Assert.Null(await _storage.OpenReadAsync(saved.Id, _alice.Id, ct));
    }

    [Fact]
    public async Task UnknownId_IsNotFound()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await _storage.OpenReadAsync(Guid.NewGuid(), _alice.Id, ct));
        Assert.False(await _storage.DeleteAsync(Guid.NewGuid(), _alice.Id, ct));
        Assert.False(_storage.DeleteFile(Guid.NewGuid()));
    }

    [Fact]
    public async Task Save_InvalidArguments_ThrowAndLeaveNoFiles()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _storage.SaveAsync(_alice.Id, null!, "a.txt", "text/plain", ct));
        foreach (string badName in new[] { "", "   ", "/", "\\", "folder/" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                _storage.SaveAsync(_alice.Id, Content("x"), badName, "text/plain", ct));
        }
        foreach (string badType in new[] { "", "   " })
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                _storage.SaveAsync(_alice.Id, Content("x"), "a.txt", badType, ct));
        }

        Assert.False(Directory.Exists(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task OpenRead_MissingFileOnDisk_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;
        var saved = await TestData.UploadAsync(_alice.Id, "vanished", ct);
        Assert.True(_storage.DeleteFile(saved.Id));

        Assert.Null(await _storage.OpenReadAsync(saved.Id, _alice.Id, ct));
    }
}
