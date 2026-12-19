using System.Text.Json;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using Xunit;

namespace UChat.Tests.Protocol;

public sealed class ApiRoutesAndContractsTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static T RoundTrip<T>(T value, out string json) where T : class
    {
        json = JsonSerializer.Serialize(value, WebJson);
        var deserialized = JsonSerializer.Deserialize<T>(json, WebJson);
        Assert.NotNull(deserialized);
        return deserialized;
    }

    [Fact]
    public void RouteConstants_MatchExpectedPaths()
    {
        Assert.Equal("/api/auth/register", ApiRoutes.Register);
        Assert.Equal("/api/auth/login", ApiRoutes.Login);
        Assert.Equal("/api/auth/logout", ApiRoutes.Logout);
        Assert.Equal("/api/users", ApiRoutes.Users);
        Assert.Equal("/api/messages", ApiRoutes.Messages);
        Assert.Equal("/hubs/chat", ApiRoutes.ChatHub);
    }

    [Theory]
    [InlineData("alice", "/api/messages?withUsername=alice")]
    [InlineData("", "/api/messages?withUsername=")]
    [InlineData("user name", "/api/messages?withUsername=user%20name")]
    [InlineData("a&b=c?d#e+f", "/api/messages?withUsername=a%26b%3Dc%3Fd%23e%2Bf")]
    [InlineData("a/b%20c", "/api/messages?withUsername=a%2Fb%2520c")]
    [InlineData("Олексій", "/api/messages?withUsername=%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9")]
    public void Convo_EscapesUsernameQueryParameter(string username, string expected)
    {
        Assert.Equal(expected, ApiRoutes.Convo(username));
    }

    [Fact]
    public void Convo_ThrowsOnNullUsername()
    {
        Assert.Throws<ArgumentNullException>(() => ApiRoutes.Convo(null!));
    }

    [Fact]
    public void Message_FormatsGuidAsLowercaseHyphenated()
    {
        var id = Guid.Parse("01234567-89AB-CDEF-0123-456789ABCDEF");

        Assert.Equal(
            "/api/messages/01234567-89ab-cdef-0123-456789abcdef",
            ApiRoutes.Message(id));
    }

    [Fact]
    public void Message_FormatsEmptyGuid()
    {
        Assert.Equal(
            "/api/messages/00000000-0000-0000-0000-000000000000",
            ApiRoutes.Message(Guid.Empty));
    }

    [Fact]
    public void MessageDto_AppliesDefaultsAndPreservesOffsetWhenOptionalFieldsOmitted()
    {
        const string json = """
            {
                "id": "01234567-89ab-cdef-0123-456789abcdef",
                "from": "alice",
                "to": "bob",
                "text": "hello",
                "sentAt": "2026-12-17T14:30:00+02:00"
            }
            """;
        var dto = JsonSerializer.Deserialize<MessageDto>(json, WebJson);

        Assert.NotNull(dto);
        Assert.Equal(Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"), dto.Id);
        Assert.Equal("alice", dto.From);
        Assert.Equal("bob", dto.To);
        Assert.Equal("hello", dto.Text);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 14, 30, 0, TimeSpan.FromHours(2)), dto.SentAt);
        Assert.Null(dto.EditedAt);
        Assert.False(dto.IsDeleted);
    }

    [Fact]
    public void MessageDto_RoundTripsWithEditedAtAndIsDeletedPopulated()
    {
        var sentAt = new DateTimeOffset(2026, 12, 17, 14, 30, 0, TimeSpan.FromHours(2));
        var editedAt = sentAt.AddMinutes(5);
        var original = new MessageDto(
            Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"),
            "alice",
            "bob",
            "edited",
            sentAt,
            editedAt,
            IsDeleted: true);

        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("id", out _));
        Assert.True(doc.RootElement.TryGetProperty("from", out _));
        Assert.True(doc.RootElement.TryGetProperty("to", out _));
        Assert.True(doc.RootElement.TryGetProperty("text", out _));
        Assert.True(doc.RootElement.TryGetProperty("sentAt", out _));
        Assert.True(doc.RootElement.TryGetProperty("editedAt", out _));
        Assert.True(doc.RootElement.TryGetProperty("isDeleted", out _));
        Assert.Equal(original, roundTripped);
    }

    [Fact]
    public void RemainingContracts_RoundTripWithCamelCaseProperties()
    {
        var register = new RegisterRequest("alice", "secret");
        Assert.Equal(register, RoundTrip(register, out var registerJson));
        using (var doc = JsonDocument.Parse(registerJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("username", out _));
            Assert.True(doc.RootElement.TryGetProperty("password", out _));
        }

        var login = new LoginRequest("alice", "secret");
        Assert.Equal(login, RoundTrip(login, out var loginJson));
        using (var doc = JsonDocument.Parse(loginJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("username", out _));
            Assert.True(doc.RootElement.TryGetProperty("password", out _));
        }

        var auth = new AuthResponse("jwt-token", "alice");
        Assert.Equal(auth, RoundTrip(auth, out var authJson));
        using (var doc = JsonDocument.Parse(authJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("token", out _));
            Assert.True(doc.RootElement.TryGetProperty("username", out _));
        }

        var user = new UserDto("alice");
        Assert.Equal(user, RoundTrip(user, out var userJson));
        using (var doc = JsonDocument.Parse(userJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("username", out _));
        }

        var send = new SendMessageRequest("bob", "hello");
        Assert.Equal(send, RoundTrip(send, out var sendJson));
        using (var doc = JsonDocument.Parse(sendJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("to", out _));
            Assert.True(doc.RootElement.TryGetProperty("text", out _));
        }

        var edit = new EditMessageRequest("updated");
        Assert.Equal(edit, RoundTrip(edit, out var editJson));
        using (var doc = JsonDocument.Parse(editJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("text", out _));
        }

        var deleted = new MessageDeletedEvent(Guid.Parse("11111111-2222-3333-4444-555555555555"));
        Assert.Equal(deleted, RoundTrip(deleted, out var deletedJson));
        using (var doc = JsonDocument.Parse(deletedJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("id", out _));
        }

        var error = new ErrorResponse("bad_request", "Invalid input.");
        Assert.Equal(error, RoundTrip(error, out var errorJson));
        using (var doc = JsonDocument.Parse(errorJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("code", out _));
            Assert.True(doc.RootElement.TryGetProperty("message", out _));
        }
    }
}