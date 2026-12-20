using System.Text;
using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class AttachmentStorageTests : IAsyncLifetime
{
    private TempDbScope _scope = null!;
    private readonly AttachmentStorage _storage = new();

    public ValueTask InitializeAsync()
    {
        _scope = TempDbScope.CreateUninitialized("uchat_attachments_");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _scope.DisposeAsync();

    private static MemoryStream Content(string text) => new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task Save_WritesFileToUploadsFolderAndReturnsMetadata()
    {
        var ct = TestContext.Current.CancellationToken;

        var saved = await _storage.SaveAsync(Content("hello"), "notes.txt", "text/plain", ct);

        Assert.Equal("notes.txt", saved.FileName);
        Assert.Equal("text/plain", saved.ContentType);
        Assert.Equal(5, saved.SizeBytes);
        string file = Assert.Single(Directory.GetFiles(Path.Combine(_scope.DataDirectory, "uploads")));
        Assert.Equal("hello", await File.ReadAllTextAsync(file, ct));
        Assert.Equal("/uploads/" + Path.GetFileName(file), saved.Url);
    }

    [Fact]
    public async Task Save_SameFileNameTwice_KeepsBothFiles()
    {
        var ct = TestContext.Current.CancellationToken;

        var first = await _storage.SaveAsync(Content("one"), "same.txt", "text/plain", ct);
        var second = await _storage.SaveAsync(Content("two"), "same.txt", "text/plain", ct);

        Assert.NotEqual(first.Url, second.Url);
        Assert.Equal(2, Directory.GetFiles(AttachmentStorage.StorageDirectory).Length);
    }

    [Theory]
    [InlineData("../../evil.txt")]
    [InlineData("..\\..\\evil.txt")]
    [InlineData("C:\\temp\\evil.txt")]
    public async Task Save_FileNameWithPath_KeepsOnlyNameAndStaysInsideFolder(string fileName)
    {
        var ct = TestContext.Current.CancellationToken;

        var saved = await _storage.SaveAsync(Content("x"), fileName, "text/plain", ct);

        Assert.Equal("evil.txt", saved.FileName);
        Assert.Single(Directory.GetFiles(_scope.RootPath, "*", SearchOption.AllDirectories));
        Assert.Single(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Save_EmptyContent_ThrowsAndLeavesNoFile()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _storage.SaveAsync(Content(""), "empty.txt", "text/plain", ct));

        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Save_FileAtLimit_IsAccepted()
    {
        var ct = TestContext.Current.CancellationToken;
        using var content = new MemoryStream(new byte[AttachmentStorage.MaxFileSizeBytes]);

        var saved = await _storage.SaveAsync(content, "max.bin", "application/octet-stream", ct);

        Assert.Equal(20 * 1024 * 1024, saved.SizeBytes);
    }

    [Fact]
    public async Task Save_FileOverLimit_ThrowsAndLeavesNoFile()
    {
        var ct = TestContext.Current.CancellationToken;
        using var content = new MemoryStream(new byte[AttachmentStorage.MaxFileSizeBytes + 1]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _storage.SaveAsync(content, "big.bin", "application/octet-stream", ct));

        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Save_Canceled_ThrowsAndLeavesNoFile()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _storage.SaveAsync(Content("x"), "canceled.txt", "text/plain", cts.Token));

        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Fact]
    public async Task Delete_RemovesFileOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var saved = await _storage.SaveAsync(Content("bye"), "a.txt", "text/plain", ct);

        Assert.True(_storage.Delete(saved.Url));
        Assert.False(_storage.Delete(saved.Url));
        Assert.Empty(Directory.GetFiles(AttachmentStorage.StorageDirectory));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/uploads/")]
    [InlineData("/uploads/../uchat.db")]
    [InlineData("/uploads/..\\uchat.db")]
    [InlineData("/uploads/00000000000000000000000000000000")]
    [InlineData("https://example.test/file.png")]
    public async Task InvalidOrUnknownUrl_IsNotResolved(string url)
    {
        var ct = TestContext.Current.CancellationToken;
        await _scope.Repository.InitializeAsync(ct);

        Assert.Null(await _storage.OpenReadAsync(url, Guid.NewGuid(), ct));
        Assert.False(_storage.Delete(url));
        Assert.True(File.Exists(_scope.DbPath));
    }
}
