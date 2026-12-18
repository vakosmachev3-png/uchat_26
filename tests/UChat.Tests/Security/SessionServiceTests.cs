using UChat.Security;

namespace UChat.Tests.Security;

public class SessionServiceTests
{
    private readonly ISessionService _sessions = new SessionService();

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
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    public void Missing_Or_Malformed_Tokens_Are_Rejected(string? token)
    {
        Assert.False(_sessions.TryValidateSession(token, out var userId));
        Assert.Equal(Guid.Empty, userId);
        Assert.False(_sessions.RevokeSession(token));
    }

    [Fact]
    public void Unknown_Token_Cannot_Access_Another_Service_Instance()
    {
        var token = _sessions.CreateSession(Guid.NewGuid());
        var restarted = new SessionService();
        Assert.False(restarted.TryValidateSession(token, out _));
    }

    [Fact]
    public void Empty_User_Id_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() => _sessions.CreateSession(Guid.Empty));
    }

    [Fact]
    public void Expired_Token_Is_Rejected()
    {
        var clock = new TestClock();
        var service = new SessionService(clock);
        var token = service.CreateSession(Guid.NewGuid());

        clock.Now = clock.Now.AddHours(8);
        Assert.False(service.TryValidateSession(token, out _));
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

