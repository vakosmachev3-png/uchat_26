using UChat.Data;
using Xunit;

namespace UChat.Tests.Data;

[Collection(DatabaseCollection.Name)]
public sealed class AccountTests : IAsyncLifetime
{
    private TempDbScope _scope = null!;
    private IUserRepository Users => _scope.Repository;

    private string _s = string.Empty;
    private StoredAccount _alice = null!;
    private StoredAccount _bob = null!;
    private StoredAccount _carol = null!;
    private StoredAccount _tim = null!;
    private readonly Guid _ghostId = Guid.NewGuid();

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        try
        {
            _scope = await TempDbScope.CreateInitializedAsync("uchat_accounts_", ct);
            _s = TestData.Suffix();
            _alice = TestData.MakeAccount("alice_" + _s);
            _bob = TestData.MakeAccount("bob_" + _s);
            _carol = TestData.MakeAccount("carol_" + _s);
            _tim = TestData.MakeAccount("tim_" + _s);

            Assert.True(await Users.TryCreateAccountAsync(_alice, ct));
            Assert.True(await Users.TryCreateAccountAsync(_bob, ct));
            Assert.True(await Users.TryCreateAccountAsync(_carol, ct));
            Assert.True(await Users.TryCreateAccountAsync(_tim, ct));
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
    public async Task TryCreateAccount_NewUser_ReturnsTrue()
    {
        var ct = TestContext.Current.CancellationToken;
        var eve = TestData.MakeAccount("eve_" + _s);

        Assert.True(await Users.TryCreateAccountAsync(eve, ct));
    }

    [Fact]
    public async Task TryCreateAccount_EmptyEmail_ReturnsTrueAndIsRetrievable()
    {
        var ct = TestContext.Current.CancellationToken;
        var noEmailUser = TestData.MakeAccount("noemail_empty_" + _s, "");

        Assert.True(await Users.TryCreateAccountAsync(noEmailUser, ct));

        var fetched = await Users.FindAccountByIdAsync(noEmailUser.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal("", fetched.Email);
    }

    [Fact]
    public async Task TryCreateAccount_MultipleUsersWithEmptyEmail_Allowed()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = TestData.MakeAccount("noemail_e1_" + _s, "");
        var second = TestData.MakeAccount("noemail_e2_" + _s, "");

        Assert.True(await Users.TryCreateAccountAsync(first, ct));
        Assert.True(await Users.TryCreateAccountAsync(second, ct));
    }

    [Fact]
    public async Task TryCreateAccount_MultipleUsersWithWhitespaceEmail_AllowedAndStoredEmpty()
    {
        var ct = TestContext.Current.CancellationToken;
        var ws1 = TestData.MakeAccount("noemail_ws1_" + _s, "   ");
        var ws2 = TestData.MakeAccount("noemail_ws2_" + _s, "\t ");

        Assert.True(await Users.TryCreateAccountAsync(ws1, ct));
        Assert.True(await Users.TryCreateAccountAsync(ws2, ct));

        var fetched1 = await Users.FindAccountByIdAsync(ws1.Id, ct);
        var fetched2 = await Users.FindAccountByIdAsync(ws2.Id, ct);
        Assert.NotNull(fetched1);
        Assert.NotNull(fetched2);
        Assert.Equal("", fetched1.Email);
        Assert.Equal("", fetched2.Email);
    }

    [Fact]
    public async Task TryCreateAccount_EmailIsTrimmedAndWhitespaceDuplicateRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        string trimmedEmail = TestData.RandomEmail();
        var user = TestData.MakeAccount("trimmed_" + _s, $"  {trimmedEmail}  ");

        Assert.True(await Users.TryCreateAccountAsync(user, ct));

        var fetched = await Users.FindAccountByIdAsync(user.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(trimmedEmail, fetched.Email);

        Assert.False(await Users.TryCreateAccountAsync(
            TestData.MakeAccount("dup_trim_" + _s, $" {trimmedEmail.ToUpperInvariant()} "), ct));
    }

    [Fact]
    public async Task TryCreateAccount_DuplicateUsername_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.False(await Users.TryCreateAccountAsync(TestData.MakeAccount(_alice.Username), ct));
    }

    [Fact]
    public async Task TryCreateAccount_DuplicateUsernameDifferentCase_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.False(await Users.TryCreateAccountAsync(
            TestData.MakeAccount(_alice.Username.ToUpperInvariant()), ct));
    }

    [Fact]
    public async Task TryCreateAccount_DuplicateEmail_ReturnsFalseAndStoresNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        string otherName = "new_name_" + _s;

        Assert.False(await Users.TryCreateAccountAsync(TestData.MakeAccount(otherName, _alice.Email), ct));
        Assert.Null(await Users.FindAccountByNameAsync(otherName, ct));
    }

    [Fact]
    public async Task TryCreateAccount_DuplicateEmailDifferentCase_ReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        string otherName = "dup_case_e_" + _s;

        Assert.False(await Users.TryCreateAccountAsync(
            TestData.MakeAccount(otherName, _alice.Email!.ToUpperInvariant()), ct));
        Assert.Null(await Users.FindAccountByNameAsync(otherName, ct));
    }

    [Fact]
    public async Task TryCreateAccount_DuplicateId_ReturnsFalseAndStoresNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        string otherName = "other_" + _s;

        Assert.False(await Users.TryCreateAccountAsync(
            _alice with { Username = otherName, Email = TestData.RandomEmail() }, ct));
        Assert.Null(await Users.FindAccountByNameAsync(otherName, ct));
    }

    [Fact]
    public async Task TryCreateAccount_EmptyGuidId_ThrowsArgumentException()
    {
        var ct = TestContext.Current.CancellationToken;
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            Users.TryCreateAccountAsync(TestData.MakeAccount("empty_" + _s) with { Id = Guid.Empty }, ct));

        Assert.Equal("account", ex.ParamName);
    }

    [Fact]
    public async Task TryCreateAccount_NonUtcCreatedAt_RoundTripsWithOffsetZero()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = new DateTimeOffset(2026, 12, 19, 14, 30, 0, TimeSpan.FromHours(2));
        var account = TestData.MakeAccount("offset_" + _s, createdAt: created);

        Assert.True(await Users.TryCreateAccountAsync(account, ct));

        var fetched = await Users.FindAccountByIdAsync(account.Id, ct);
        Assert.NotNull(fetched);
        Assert.Equal(created, fetched.CreatedAt);
        Assert.Equal(TimeSpan.Zero, fetched.CreatedAt.Offset);
        Assert.Equal(created.UtcDateTime, fetched.CreatedAt.UtcDateTime);
    }

    [Fact]
    public async Task TryCreateAccount_ConcurrentDuplicateUsername_OnlyOneSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        string sharedName = "conc_u_" + _s;

        bool[] results = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => Users.TryCreateAccountAsync(TestData.MakeAccount(sharedName), ct)));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(4, results.Count(r => !r));
    }

    [Fact]
    public async Task TryCreateAccount_ConcurrentDuplicateEmail_OnlyOneSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        string sharedEmail = TestData.RandomEmail();

        bool[] results = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(i => Users.TryCreateAccountAsync(TestData.MakeAccount($"conc_e_{i}_{_s}", sharedEmail), ct)));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(4, results.Count(r => !r));
    }

    [Fact]
    public async Task TryCreateAccount_ConcurrentDuplicateId_OnlyOneSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        Guid sharedId = Guid.NewGuid();

        bool[] results = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(i => Users.TryCreateAccountAsync(
                TestData.MakeAccount($"conc_i_{i}_{_s}") with { Id = sharedId }, ct)));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(4, results.Count(r => !r));
    }

    [Fact]
    public async Task FindAccountById_ExistingUser_ReturnsFullAccount()
    {
        var ct = TestContext.Current.CancellationToken;
        var acc = await Users.FindAccountByIdAsync(_alice.Id, ct);

        Assert.NotNull(acc);
        Assert.Equal(_alice.Id, acc.Id);
        Assert.Equal(_alice.Username, acc.Username);
        Assert.Equal(_alice.Email, acc.Email);
        Assert.Equal("salt-" + _alice.Username, acc.Password.Salt);
        Assert.Equal("hash-" + _alice.Username, acc.Password.Hash);
        Assert.Equal(_alice.CreatedAt, acc.CreatedAt);
        Assert.Equal(TimeSpan.Zero, acc.CreatedAt.Offset);
        Assert.Null(acc.DisplayName);
        Assert.Null(acc.Bio);
        Assert.Null(acc.AvatarColor);
        Assert.Null(acc.AvatarData);
    }

    [Fact]
    public async Task FindAccountById_UnknownOrEmptyId_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Users.FindAccountByIdAsync(_ghostId, ct));
        Assert.Null(await Users.FindAccountByIdAsync(Guid.Empty, ct));
    }

    [Fact]
    public async Task FindAccountByName_ExistingUser_ReturnsMatchingAccount()
    {
        var ct = TestContext.Current.CancellationToken;
        var acc = await Users.FindAccountByNameAsync(_bob.Username, ct);

        Assert.NotNull(acc);
        Assert.Equal(_bob.Id, acc.Id);
        Assert.Equal(_bob.Username, acc.Username);
    }

    [Fact]
    public async Task FindAccountByName_DifferentCase_ReturnsMatchingAccount()
    {
        var ct = TestContext.Current.CancellationToken;
        var acc = await Users.FindAccountByNameAsync(_bob.Username.ToUpperInvariant(), ct);

        Assert.NotNull(acc);
        Assert.Equal(_bob.Id, acc.Id);
        Assert.Equal(_bob.Username, acc.Username);
    }

    [Fact]
    public async Task FindAccountByName_UnknownUser_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Users.FindAccountByNameAsync("ghost_" + _s, ct));
    }

    [Fact]
    public async Task FindAccountByEmail_ExistingUser_ReturnsMatchingAccount()
    {
        var ct = TestContext.Current.CancellationToken;
        var acc = await Users.FindAccountByEmailAsync(_alice.Email!, ct);

        Assert.NotNull(acc);
        Assert.Equal(_alice.Id, acc.Id);
        Assert.Equal(_alice.Username, acc.Username);
        Assert.Equal(_alice.Email, acc.Email);
    }

    [Fact]
    public async Task FindAccountByEmail_TrimsWhitespaceAndIgnoresCase()
    {
        var ct = TestContext.Current.CancellationToken;
        var acc = await Users.FindAccountByEmailAsync($"  {_alice.Email!.ToUpperInvariant()}  ", ct);

        Assert.NotNull(acc);
        Assert.Equal(_alice.Id, acc.Id);
    }

    [Fact]
    public async Task FindAccountByEmail_UnknownEmail_ReturnsNull()
    {
        var ct = TestContext.Current.CancellationToken;

        Assert.Null(await Users.FindAccountByEmailAsync(TestData.RandomEmail(), ct));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task FindAccountByEmail_EmptyOrWhitespace_ReturnsNullWhenNoEmailUsersExist(string email)
    {
        var ct = TestContext.Current.CancellationToken;
        var noEmail = TestData.MakeAccount("noemail_lookup_" + _s, "");
        Assert.True(await Users.TryCreateAccountAsync(noEmail, ct));

        Assert.Null(await Users.FindAccountByEmailAsync(email, ct));
    }

    [Fact]
    public async Task ListUsernames_ExcludesGivenUserId_IncludesOthers()
    {
        var ct = TestContext.Current.CancellationToken;
        var names = await Users.ListUsernamesAsync(_alice.Id, ct);

        Assert.DoesNotContain(_alice.Username, names);
        Assert.Contains(_bob.Username, names);
        Assert.Contains(_carol.Username, names);
    }

    [Fact]
    public async Task ListUsernames_UnknownExcludeId_ReturnsAllUsers()
    {
        var ct = TestContext.Current.CancellationToken;
        var names = await Users.ListUsernamesAsync(_ghostId, ct);

        Assert.Contains(_alice.Username, names);
        Assert.Contains(_bob.Username, names);
        Assert.Contains(_carol.Username, names);
        Assert.Contains(_tim.Username, names);
    }

    [Fact]
    public async Task ListUsernames_EmptySingleAndCaseInsensitiveAscendingOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_list_", ct);
        IUserRepository isolated = scope.Repository;

        Assert.Empty(await isolated.ListUsernamesAsync(Guid.NewGuid(), ct));

        var only = TestData.MakeAccount("delta_" + _s);
        Assert.True(await isolated.TryCreateAccountAsync(only, ct));
        Assert.Empty(await isolated.ListUsernamesAsync(only.Id, ct));
        string[] expectedSingle = [only.Username];
        Assert.Equal(expectedSingle, await isolated.ListUsernamesAsync(Guid.NewGuid(), ct));

        var charlie = TestData.MakeAccount("charlie_" + _s);
        var alpha = TestData.MakeAccount("alpha_" + _s);
        var bravo = TestData.MakeAccount("Bravo_" + _s);
        Assert.True(await isolated.TryCreateAccountAsync(charlie, ct));
        Assert.True(await isolated.TryCreateAccountAsync(alpha, ct));
        Assert.True(await isolated.TryCreateAccountAsync(bravo, ct));

        var names = await isolated.ListUsernamesAsync(only.Id, ct);
        string[] expectedNames = [alpha.Username, bravo.Username, charlie.Username];
        Assert.Equal(expectedNames, names);
    }

    [Fact]
    public async Task GetAllUsers_EmptyDatabase_ReturnsEmptyList()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = await TempDbScope.CreateInitializedAsync("uchat_all_empty_", ct);
        IUserRepository isolated = scope.Repository;

        Assert.Empty(await isolated.GetAllUsersAsync(ct));
    }

    [Fact]
    public async Task UserRepository_PreCanceledToken_ThrowsOperationCanceledException()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Users.TryCreateAccountAsync(TestData.MakeAccount("cancel_" + _s), cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Users.FindAccountByIdAsync(_alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Users.FindAccountByNameAsync(_alice.Username, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Users.FindAccountByEmailAsync(_alice.Email!, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Users.ListUsernamesAsync(_alice.Id, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Users.GetAllUsersAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Users.UpdateProfileAsync(
                _alice.Id, "cancel_u_" + _s, "Canceled", _alice.Email, "bio", "#000000", null, cts.Token));

        Assert.Equal(_alice, await Users.FindAccountByIdAsync(_alice.Id, ct));
    }
}