using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using UChat.Security;

namespace UChat.Tests.Security;

public sealed class SessionServiceTests
{
    private readonly ISessionService _sessions = new SessionService();

    public static IEnumerable<TheoryDataRow<string?>> MalformedTokens =>
    [
        new(null),
        new(string.Empty),
        new("   "),
        new("invalid"),
        new(new string('A', 63)),
        new(new string('A', 65)),
        new(new string('G', 64)),
        new(new string('é', 64)),
        new(new string('A', 64)),
    ];

    [Fact]
    public void Fresh_Tokens_Resolve_To_Their_Own_Users()
    {
        Guid alice = Guid.NewGuid();
        Guid bob = Guid.NewGuid();
        string first = _sessions.CreateSession(alice);
        string second = _sessions.CreateSession(bob);

        Assert.NotEqual(first, second);
        Assert.True(_sessions.TryValidateSession(first, out var firstId));
        Assert.True(_sessions.TryValidateSession(second, out var secondId));
        Assert.Equal(alice, firstId);
        Assert.Equal(bob, secondId);
    }

    [Fact]
    public void CreateSession_Returns_64_Char_Uppercase_Hex_Token()
    {
        string token = _sessions.CreateSession(Guid.NewGuid());

        Assert.Equal(64, token.Length);
        Assert.All(token, c => Assert.True(char.IsAsciiHexDigitUpper(c)));
    }

    [Fact]
    public void Multiple_Sessions_For_Same_User_Remain_Valid_Across_Repeated_Reads()
    {
        Guid userId = Guid.NewGuid();
        string first = _sessions.CreateSession(userId);
        string second = _sessions.CreateSession(userId);

        Assert.NotEqual(first, second);
        Assert.True(_sessions.TryValidateSession(first, out var firstRead));
        Assert.True(_sessions.TryValidateSession(first, out var secondRead));
        Assert.True(_sessions.TryValidateSession(second, out var otherId));
        Assert.Equal(userId, firstRead);
        Assert.Equal(userId, secondRead);
        Assert.Equal(userId, otherId);
    }

    [Fact]
    public void Logout_Immediately_Revokes_Only_The_Selected_Session()
    {
        Guid userId = Guid.NewGuid();
        string first = _sessions.CreateSession(userId);
        string second = _sessions.CreateSession(userId);

        Assert.NotEqual(first, second);
        Assert.True(_sessions.RevokeSession(first));
        Assert.False(_sessions.TryValidateSession(first, out var id));
        Assert.Equal(Guid.Empty, id);
        Assert.False(_sessions.RevokeSession(first));
        Assert.True(_sessions.TryValidateSession(second, out var otherId));
        Assert.Equal(userId, otherId);
    }

    [Theory]
    [MemberData(nameof(MalformedTokens))]
    public void Missing_Or_Malformed_Tokens_Are_Rejected(string? token)
    {
        Assert.False(_sessions.TryValidateSession(token, out var userId));
        Assert.Equal(Guid.Empty, userId);
        Assert.False(_sessions.RevokeSession(token));
    }

    [Fact]
    public void Active_Token_With_Whitespace_Padding_Wrong_Case_Or_Digest_Is_Rejected()
    {
        Guid userId = Guid.NewGuid();
        string token;
        do
        {
            token = _sessions.CreateSession(userId);
        } while (token == token.ToLowerInvariant());

        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        string[] variants =
        [
            " " + token,
            token + " ",
            token.ToLowerInvariant(),
            digest,
        ];

        foreach (string variant in variants)
        {
            Assert.False(_sessions.TryValidateSession(variant, out var id));
            Assert.Equal(Guid.Empty, id);
            Assert.False(_sessions.RevokeSession(variant));
        }

        Assert.True(_sessions.TryValidateSession(token, out var validId));
        Assert.Equal(userId, validId);
    }

    [Fact]
    public void TryValidateSession_Resets_Prepopulated_UserId_On_Failure()
    {
        Guid expected = Guid.NewGuid();
        string validToken = _sessions.CreateSession(expected);

        Assert.True(_sessions.TryValidateSession(validToken, out var resolved));
        Assert.Equal(expected, resolved);

        Assert.False(_sessions.TryValidateSession(new string('0', 64), out resolved));
        Assert.Equal(Guid.Empty, resolved);

        Assert.True(_sessions.TryValidateSession(validToken, out resolved));
        Assert.Equal(expected, resolved);

        Assert.False(_sessions.TryValidateSession(null, out resolved));
        Assert.Equal(Guid.Empty, resolved);
    }

    [Fact]
    public void Unknown_Token_Cannot_Access_Or_Revoke_Another_Service_Instance()
    {
        Guid userId = Guid.NewGuid();
        string token = _sessions.CreateSession(userId);
        var restarted = new SessionService();

        Assert.False(restarted.TryValidateSession(token, out var resolved));
        Assert.Equal(Guid.Empty, resolved);
        Assert.False(restarted.RevokeSession(token));

        Assert.True(_sessions.TryValidateSession(token, out var originalId));
        Assert.Equal(userId, originalId);
    }

    [Fact]
    public void Empty_User_Id_Is_Rejected()
    {
        var ex = Assert.Throws<ArgumentException>(() => _sessions.CreateSession(Guid.Empty));
        Assert.Equal("userId", ex.ParamName);
    }

    [Fact]
    public void Token_Is_Valid_One_Tick_Before_Expiry_And_Invalid_At_Exact_Expiry()
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        Guid userId = Guid.NewGuid();
        string token = service.CreateSession(userId);

        clock.Now = clock.Now.AddHours(8).AddTicks(-1);
        Assert.True(service.TryValidateSession(token, out var resolved));
        Assert.Equal(userId, resolved);

        clock.Now = clock.Now.AddTicks(1);
        Assert.False(service.TryValidateSession(token, out resolved));
        Assert.Equal(Guid.Empty, resolved);
    }

    [Fact]
    public void Validate_On_Expired_Token_Removes_Entry_Even_If_Clock_Rewinds()
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        DateTimeOffset start = clock.Now;
        string token = service.CreateSession(Guid.NewGuid());

        clock.Now = start.AddHours(8);
        Assert.False(service.TryValidateSession(token, out var resolved));
        Assert.Equal(Guid.Empty, resolved);

        clock.Now = start.AddHours(7);
        Assert.False(service.TryValidateSession(token, out resolved));
        Assert.Equal(Guid.Empty, resolved);
    }

    [Fact]
    public void RevokeSession_Succeeds_One_Tick_Before_Expiry()
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        string token = service.CreateSession(Guid.NewGuid());

        clock.Now = clock.Now.AddHours(8).AddTicks(-1);
        Assert.True(service.RevokeSession(token));
        Assert.False(service.TryValidateSession(token, out var resolved));
        Assert.Equal(Guid.Empty, resolved);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RevokeSession_At_Or_After_Expiry_Returns_False_And_Removes_Entry(long ticksPastExpiry)
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        DateTimeOffset start = clock.Now;
        string token = service.CreateSession(Guid.NewGuid());

        clock.Now = start.AddHours(8).AddTicks(ticksPastExpiry);
        Assert.False(service.RevokeSession(token));

        clock.Now = start.AddHours(7);
        Assert.False(service.TryValidateSession(token, out var resolved));
        Assert.Equal(Guid.Empty, resolved);
    }

    [Fact]
    public void Staggered_Sessions_Expire_Independently()
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        DateTimeOffset start = clock.Now;
        Guid alice = Guid.NewGuid();
        Guid bob = Guid.NewGuid();

        string oldToken = service.CreateSession(alice);
        clock.Now = start.AddHours(4);
        string newToken = service.CreateSession(bob);

        clock.Now = start.AddHours(8);
        Assert.False(service.TryValidateSession(oldToken, out var oldId));
        Assert.Equal(Guid.Empty, oldId);
        Assert.True(service.TryValidateSession(newToken, out var newId));
        Assert.Equal(bob, newId);
    }

    [Fact]
    public void Periodic_Cleanup_Runs_On_Five_Minute_Interval_In_CreateSession()
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        DateTimeOffset t0 = clock.Now;

        Guid userA = Guid.NewGuid();
        string tokenA = service.CreateSession(userA); // expires at 8h00m; next cleanup 0h05m

        clock.Now = t0.AddHours(7).AddMinutes(59);
        Guid userB = Guid.NewGuid();
        string tokenB = service.CreateSession(userB); // triggers no-op cleanup; next cleanup 8h04m

        clock.Now = t0.AddHours(8).AddMinutes(1);
        Guid userC = Guid.NewGuid();
        string tokenC = service.CreateSession(userC); // before 8h04m; cleanup skipped

        // Rewind before tokenA's expiry to check whether cleanup evicted it yet.
        clock.Now = t0.AddHours(7).AddMinutes(59);
        Assert.True(service.TryValidateSession(tokenA, out var idA));
        Assert.Equal(userA, idA);

        clock.Now = t0.AddHours(8).AddMinutes(4);
        Guid userD = Guid.NewGuid();
        string tokenD = service.CreateSession(userD); // hits 8h04m; evicts tokenA

        clock.Now = t0.AddHours(7).AddMinutes(59);
        Assert.False(service.TryValidateSession(tokenA, out idA));
        Assert.Equal(Guid.Empty, idA);
        Assert.True(service.TryValidateSession(tokenB, out var idB));
        Assert.Equal(userB, idB);
        Assert.True(service.TryValidateSession(tokenC, out var idC));
        Assert.Equal(userC, idC);
        Assert.True(service.TryValidateSession(tokenD, out var idD));
        Assert.Equal(userD, idD);
    }

    [Fact]
    public void Concurrent_CreateSession_Produces_Unique_Valid_Tokens()
    {
        var issued = new ConcurrentBag<(string Token, Guid UserId)>();

        Parallel.For(0, 200, _ =>
        {
            Guid userId = Guid.NewGuid();
            string token = _sessions.CreateSession(userId);
            issued.Add((token, userId));
        });

        Assert.Equal(200, issued.Count);
        Assert.Equal(200, issued.Select(x => x.Token).Distinct(StringComparer.Ordinal).Count());

        foreach (var (token, userId) in issued)
        {
            Assert.True(_sessions.TryValidateSession(token, out var resolved));
            Assert.Equal(userId, resolved);
        }
    }

    [Fact]
    public void Concurrent_RevokeSession_Succeeds_Exactly_Once()
    {
        for (int attempt = 0; attempt < 25; attempt++)
        {
            string token = _sessions.CreateSession(Guid.NewGuid());
            using var ready = new CountdownEvent(2);
            using var start = new ManualResetEventSlim(false);
            bool firstResult = false;
            bool secondResult = false;

            var t1 = new Thread(() =>
            {
                ready.Signal();
                start.Wait();
                firstResult = _sessions.RevokeSession(token);
            });
            var t2 = new Thread(() =>
            {
                ready.Signal();
                start.Wait();
                secondResult = _sessions.RevokeSession(token);
            });

            t1.Start();
            t2.Start();
            ready.Wait(TestContext.Current.CancellationToken);
            start.Set();
            t1.Join();
            t2.Join();

            Assert.NotEqual(firstResult, secondResult);
            Assert.False(_sessions.TryValidateSession(token, out var resolved));
            Assert.Equal(Guid.Empty, resolved);
        }
    }

    [Fact]
    public void Concurrent_Create_Validate_And_Revoke_Around_Cleanup_Is_ThreadSafe()
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        DateTimeOffset t0 = clock.Now;

        string expiredToken = service.CreateSession(Guid.NewGuid()); // expires at 8h00m; next cleanup 0h05m

        clock.Now = t0.AddHours(1);
        Guid keptUserId = Guid.NewGuid();
        string keptToken = service.CreateSession(keptUserId); // expires at 9h00m; next cleanup 1h05m

        // Past expiredToken's expiry and _nextCleanup (1h05m), before keptToken's expiry (9h00m).
        clock.Now = t0.AddHours(8).AddMinutes(6);

        Parallel.For(0, 100, i =>
        {
            Guid userId = Guid.NewGuid();
            string tempToken = service.CreateSession(userId);
            Assert.True(service.TryValidateSession(tempToken, out var resolved));
            Assert.Equal(userId, resolved);

            Assert.True(service.TryValidateSession(keptToken, out var keptResolved));
            Assert.Equal(keptUserId, keptResolved);

            if (i % 2 == 0)
            {
                Assert.True(service.RevokeSession(tempToken));
            }
        });

        Assert.True(service.TryValidateSession(keptToken, out var finalKeptId));
        Assert.Equal(keptUserId, finalKeptId);

        clock.Now = t0.AddHours(7);
        Assert.False(service.TryValidateSession(expiredToken, out var expiredId));
        Assert.Equal(Guid.Empty, expiredId);
    }

    private sealed class TestClock : TimeProvider
    {
        private long _utcTicks = DateTimeOffset.UnixEpoch.UtcTicks;

        public DateTimeOffset Now
        {
            get => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _utcTicks, value.UtcTicks);
        }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}