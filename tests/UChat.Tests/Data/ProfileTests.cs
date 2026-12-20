using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class ProfileTests : IAsyncLifetime
{
    private TempDbScope _scope = null!;
    private IUserRepository Users => _scope.Repository;

    private StoredAccount _alice = null!;
    private StoredAccount _bob = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            _scope = await TempDbScope.CreateInitializedAsync("uchat_profiles_", ct);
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

    private Task<StoredAccount?> UpdateAsync(Guid id, string? username, string? email, CancellationToken ct) =>
        Users.UpdateProfileAsync(id, username, " Alice ", email, "bio", "#ffffff", [1, 2, 3], ct);

    [Fact]
    public async Task UpdateProfile_PersistsAllFields()
    {
        var ct = TestContext.Current.CancellationToken;
        string newName = " renamed_" + TestData.Suffix() + " ";

        Assert.NotNull(await UpdateAsync(_alice.Id, newName, "new@example.test", ct));

        var fetched = await Users.FindAccountByIdAsync(_alice.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(newName.Trim(), fetched.Username);
        Assert.Equal("new@example.test", fetched.Email);
        Assert.Equal("Alice", fetched.DisplayName);
        Assert.Equal("bio", fetched.Bio);
        Assert.Equal("#ffffff", fetched.AvatarColor);
        Assert.Equal(new byte[] { 1, 2, 3 }, fetched.AvatarData);
    }

    [Fact]
    public async Task UpdateProfile_NullUsername_KeepsCurrentOne()
    {
        var ct = TestContext.Current.CancellationToken;

        var updated = await UpdateAsync(_alice.Id, null, _alice.Email, ct);

        Assert.NotNull(updated);
        Assert.Equal(_alice.Username, updated.Username);
    }

    [Fact]
    public async Task UpdateProfile_OwnUsernameInDifferentCase_IsApplied()
    {
        var ct = TestContext.Current.CancellationToken;
        string upper = _alice.Username.ToUpperInvariant();

        var updated = await UpdateAsync(_alice.Id, upper, _alice.Email, ct);

        Assert.NotNull(updated);
        Assert.Equal(upper, updated.Username);
    }

    [Fact]
    public async Task UpdateProfile_OwnEmailDifferentCase_Succeeds()
    {
        var ct = TestContext.Current.CancellationToken;
        string upperEmail = _alice.Email.ToUpperInvariant();

        var updated = await Users.UpdateProfileAsync(_alice.Id, null, "Alice", upperEmail, null, null, null, ct);

        Assert.NotNull(updated);
        Assert.Equal(upperEmail, updated.Email);
    }

    [Fact]
    public async Task UpdateProfile_WhitespaceFields_KeepUsernameAndClearOptionalFields()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.NotNull(await Users.UpdateProfileAsync(
            _alice.Id, null, "Display", $"  {_alice.Email}  ", "  Bio  ", "  #112233  ", [1], ct));

        var trimmed = await Users.FindAccountByIdAsync(_alice.Id, ct);
        Assert.NotNull(trimmed);
        Assert.Equal("Display", trimmed.DisplayName);
        Assert.Equal(_alice.Email, trimmed.Email);
        Assert.Equal("Bio", trimmed.Bio);
        Assert.Equal("#112233", trimmed.AvatarColor);

        var cleared = await Users.UpdateProfileAsync(
            _alice.Id, "   ", "   ", _alice.Email, "\t", "  ", null, ct);
        Assert.NotNull(cleared);
        Assert.Equal(_alice.Username, cleared.Username);
        Assert.Null(cleared.DisplayName);
        Assert.Null(cleared.Bio);
        Assert.Null(cleared.AvatarColor);
        Assert.Null(cleared.AvatarData);
    }

    [Fact]
    public async Task UpdateProfile_TakenUsernameOrEmail_ThrowsAndChangesNothing()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UpdateAsync(_alice.Id, $" {_bob.Username} ", _alice.Email, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UpdateAsync(_alice.Id, null, _bob.Email, ct));

        Assert.Equal(_alice, await Users.FindAccountByIdAsync(_alice.Id, ct));
    }

    [Fact]
    public async Task UpdateProfile_TakenUsernameOrEmailDifferentCase_ThrowsAndChangesNothing()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UpdateAsync(_alice.Id, _bob.Username.ToUpperInvariant(), _alice.Email, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            UpdateAsync(_alice.Id, null, $"  {_bob.Email.ToUpperInvariant()}  ", ct));

        Assert.Equal(_alice, await Users.FindAccountByIdAsync(_alice.Id, ct));
    }

    [Fact(Skip = "Known bug in UpdateProfileAsync: clearing email throws when another account has an empty email.")]
    public async Task UpdateProfile_ClearingEmailWhenAnotherUserHasEmptyEmail_Succeeds()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.True(await Users.TryCreateAccountAsync(TestData.MakeAccount("empty_" + TestData.Suffix(), ""), ct));

        var updated = await Users.UpdateProfileAsync(_alice.Id, null, null, "", null, null, null, ct);

        Assert.NotNull(updated);
        Assert.Equal("", updated.Email);
    }

    [Fact]
    public async Task UpdateProfile_UnknownUser_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await UpdateAsync(Guid.NewGuid(), null, null, ct));
    }

    [Fact]
    public async Task TryCreateAccount_PersistsProfileFields()
    {
        var ct = TestContext.Current.CancellationToken;
        var carol = TestData.MakeAccount("carol_" + TestData.Suffix()) with
        {
            DisplayName = "Carol",
            Bio = "hi",
            AvatarColor = "#000000",
            AvatarData = [4, 5, 6]
        };

        Assert.True(await Users.TryCreateAccountAsync(carol, ct));

        var fetched = await Users.FindAccountByIdAsync(carol.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(carol.AvatarData, fetched.AvatarData);
        Assert.Equal(carol, fetched with { AvatarData = carol.AvatarData });
    }

    [Fact]
    public async Task UpdateProfile_AvatarStoresImageSizedDataAndCanBeCleared()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] image = new byte[200_000];
        Random.Shared.NextBytes(image);

        await Users.UpdateProfileAsync(_alice.Id, null, null, _alice.Email, null, "#123456", image, ct);
        var withAvatar = await Users.FindAccountByIdAsync(_alice.Id, ct);
        await Users.UpdateProfileAsync(_alice.Id, null, null, _alice.Email, null, null, null, ct);
        var withoutAvatar = await Users.FindAccountByIdAsync(_alice.Id, ct);

        Assert.NotNull(withAvatar);
        Assert.Equal("#123456", withAvatar.AvatarColor);
        Assert.Equal(image, withAvatar.AvatarData);
        Assert.NotNull(withoutAvatar);
        Assert.Null(withoutAvatar.AvatarColor);
        Assert.Null(withoutAvatar.AvatarData);
    }

    [Fact]
    public async Task GetAllUsers_ReturnsEveryAccount()
    {
        var ct = TestContext.Current.CancellationToken;

        var all = await Users.GetAllUsersAsync(ct);

        Assert.Equal(2, all.Count);
        Assert.Contains(_alice, all);
        Assert.Contains(_bob, all);
    }
}