using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class AvatarStorageTests : IAsyncLifetime
{
    private readonly AvatarStorage _avatars = new();
    private TempDbScope _scope = null!;
    private StoredAccount _alice = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _scope = await TempDbScope.CreateInitializedAsync("uchat_avatars_", ct);
        _alice = TestData.MakeAccount("alice_" + TestData.Suffix());
        Assert.True(await _scope.Repository.TryCreateAccountAsync(_alice, ct));
    }

    public ValueTask DisposeAsync() => _scope.DisposeAsync();

    private async Task<string?> GetAvatarUrlAsync(CancellationToken ct) =>
        (await _scope.Repository.FindAccountByIdAsync(_alice.Id, ct))?.AvatarUrl;

    private static string[] StoredFiles() =>
        Directory.Exists(AvatarStorage.StorageDirectory) ? Directory.GetFiles(AvatarStorage.StorageDirectory) : [];

    [Theory]
    [InlineData("image/png", ".png")]
    [InlineData("image/jpeg", ".jpg")]
    [InlineData("image/gif", ".gif")]
    [InlineData("image/webp", ".webp")]
    public async Task Save_StoresImageAndUrl(string contentType, string extension)
    {
        var ct = TestContext.Current.CancellationToken;

        string? url = await _avatars.SaveAsync(_alice.Id, new MemoryStream([1, 2, 3]), contentType, ct);

        Assert.NotNull(url);
        Assert.Equal("/avatars/" + Path.GetFileName(Assert.Single(StoredFiles())), url);
        Assert.EndsWith(extension, url, StringComparison.Ordinal);
        Assert.Equal(url, await GetAvatarUrlAsync(ct));
        var download = _avatars.OpenRead(url);
        Assert.NotNull(download);
        await using var content = download.Content;
        Assert.Equal(contentType, download.ContentType);
        Assert.Equal(3, content.Length);
    }

    [Fact]
    public async Task Save_SecondAvatar_ReplacesFirstFile()
    {
        var ct = TestContext.Current.CancellationToken;
        string? first = await _avatars.SaveAsync(_alice.Id, new MemoryStream([1]), "image/png", ct);
        string? second = await _avatars.SaveAsync(_alice.Id, new MemoryStream([2]), "image/png", ct);

        Assert.NotEqual(first, second);
        Assert.Equal(second, await GetAvatarUrlAsync(ct));
        Assert.Null(_avatars.OpenRead(first!));
        Assert.Single(StoredFiles());
    }

    [Fact]
    public async Task UpdateProfile_KeepsAvatar()
    {
        var ct = TestContext.Current.CancellationToken;
        string? url = await _avatars.SaveAsync(_alice.Id, new MemoryStream([1]), "image/png", ct);

        var updated = await _scope.Repository.UpdateProfileAsync(_alice.Id, null, "Alice", null, null, null, ct);

        Assert.NotNull(updated);
        Assert.Equal(url, updated.AvatarUrl);
        Assert.Single(StoredFiles());
    }

    [Fact]
    public async Task Delete_RemovesUrlAndFile()
    {
        var ct = TestContext.Current.CancellationToken;
        await _avatars.SaveAsync(_alice.Id, new MemoryStream([1]), "image/png", ct);

        Assert.True(await _avatars.DeleteAsync(_alice.Id, ct));
        Assert.True(await _avatars.DeleteAsync(_alice.Id, ct));

        Assert.Null(await GetAvatarUrlAsync(ct));
        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task Delete_FilesAreGone_StillClearsUrl()
    {
        var ct = TestContext.Current.CancellationToken;
        await _avatars.SaveAsync(_alice.Id, new MemoryStream([1]), "image/png", ct);
        Directory.Delete(AvatarStorage.StorageDirectory, recursive: true);

        Assert.True(await _avatars.DeleteAsync(_alice.Id, ct));

        Assert.Null(await GetAvatarUrlAsync(ct));
    }

    [Fact]
    public async Task Save_InvalidInput_LeavesNoFileAndNoUrl()
    {
        var ct = TestContext.Current.CancellationToken;
        using var tooBig = new MemoryStream(new byte[AttachmentStorage.MaxFileSizeBytes + 1]);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _avatars.SaveAsync(_alice.Id, new MemoryStream([1]), "image/svg+xml", ct));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _avatars.SaveAsync(_alice.Id, new MemoryStream(), "image/png", ct));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _avatars.SaveAsync(_alice.Id, tooBig, "image/png", ct));
        Assert.Null(await _avatars.SaveAsync(Guid.NewGuid(), new MemoryStream([1]), "image/png", ct));

        Assert.Null(await GetAvatarUrlAsync(ct));
        Assert.Empty(StoredFiles());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/avatars/")]
    [InlineData("/avatars/../uchat.db")]
    [InlineData("/avatars/..\\uchat.db")]
    [InlineData("/avatars/00000000000000000000000000000000.png")]
    [InlineData("/avatars/00000000000000000000000000000000.exe")]
    [InlineData("https://example.test/avatar.png")]
    public void OpenRead_InvalidOrUnknownUrl_ReturnsNull(string url) =>
        Assert.Null(_avatars.OpenRead(url));
}
