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
    public async Task Delete_UnknownUser_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.False(await _avatars.DeleteAsync(Guid.NewGuid(), ct));
    }

    [Fact]
    public async Task Save_InvalidOrCanceledReplacement_KeepsPreviousAvatar()
    {
        var ct = TestContext.Current.CancellationToken;
        string? original = await _avatars.SaveAsync(_alice.Id, new MemoryStream([1, 2]), "image/png", ct);
        Assert.NotNull(original);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _avatars.SaveAsync(_alice.Id, new MemoryStream(), "image/png", ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _avatars.SaveAsync(_alice.Id, new MemoryStream([3]), "image/png", cts.Token));

        Assert.Equal(original, await GetAvatarUrlAsync(ct));
        Assert.Single(StoredFiles());
        Assert.NotNull(_avatars.OpenRead(original));
    }

    [Fact]
    public async Task Save_AndDelete_DoNotAffectOtherUsersAvatar()
    {
        var ct = TestContext.Current.CancellationToken;
        var bob = TestData.MakeAccount("bob_" + TestData.Suffix());
        Assert.True(await _scope.Repository.TryCreateAccountAsync(bob, ct));

        string? aliceUrl = await _avatars.SaveAsync(_alice.Id, new MemoryStream([1]), "image/png", ct);
        string? bobUrl = await _avatars.SaveAsync(bob.Id, new MemoryStream([2]), "image/webp", ct);
        Assert.NotNull(aliceUrl);
        Assert.NotNull(bobUrl);

        Assert.True(await _avatars.DeleteAsync(_alice.Id, ct));

        Assert.Null(await GetAvatarUrlAsync(ct));
        Assert.Equal(bobUrl, (await _scope.Repository.FindAccountByIdAsync(bob.Id, ct))?.AvatarUrl);
        Assert.Null(_avatars.OpenRead(aliceUrl));
        Assert.NotNull(_avatars.OpenRead(bobUrl));
        Assert.Single(StoredFiles());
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

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _avatars.SaveAsync(_alice.Id, null!, "image/png", ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _avatars.SaveAsync(_alice.Id, new MemoryStream([1]), null!, ct));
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

    [Fact]
    public async Task Save_ContentTypeIsCaseInsensitive()
    {
        var ct = TestContext.Current.CancellationToken;

        string? url = await _avatars.SaveAsync(_alice.Id, new MemoryStream([1, 2]), "IMAGE/PNG", ct);

        Assert.NotNull(url);
        Assert.EndsWith(".png", url, StringComparison.Ordinal);
        var download = _avatars.OpenRead(url);
        Assert.NotNull(download);
        await using var stream = download.Content;
        Assert.Equal("image/png", download.ContentType);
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
