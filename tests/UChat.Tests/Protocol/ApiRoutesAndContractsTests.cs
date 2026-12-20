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
        Assert.Equal("/api/users/me/profile", ApiRoutes.MyProfile);
        Assert.Equal("/api/users/me/pinned", ApiRoutes.MyPinnedUsers);
        Assert.Equal("/hubs/chat", ApiRoutes.ChatHub);
    }

    [Theory]
    [InlineData("alice", "/api/users/alice/profile")]
    [InlineData("", "/api/users//profile")]
    [InlineData("user name", "/api/users/user%20name/profile")]
    [InlineData("a&b=c?d#e+f", "/api/users/a%26b%3Dc%3Fd%23e%2Bf/profile")]
    [InlineData("a/b%20c", "/api/users/a%2Fb%2520c/profile")]
    [InlineData("Олексій", "/api/users/%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9/profile")]
    public void UserProfile_EscapesUsernamePathSegment(string username, string expected)
    {
        Assert.Equal(expected, ApiRoutes.UserProfile(username));
    }

    [Fact]
    public void UserProfile_ThrowsOnNullUsername()
    {
        Assert.Throws<ArgumentNullException>(() => ApiRoutes.UserProfile(null!));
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
    public void UserDto_AppliesDefaultsWhenOptionalFieldsOmitted()
    {
        const string json = """{"username":"alice"}""";
        var dto = JsonSerializer.Deserialize<UserDto>(json, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("alice", dto.Username);
        Assert.Null(dto.DisplayName);
        Assert.Null(dto.Email);
    }

    [Fact]
    public void UserDto_RoundTripsWithOptionalFieldsPopulated()
    {
        var original = new UserDto("alice", "Alice A", "alice@example.com");
        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("username", out _));
        Assert.True(doc.RootElement.TryGetProperty("displayName", out _));
        Assert.True(doc.RootElement.TryGetProperty("email", out _));
        Assert.Equal(original, roundTripped);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3, 255 })]
    public void UserProfileDto_RoundTripsWithCamelCaseAndBase64AvatarData(byte[]? avatarData)
    {
        var original = new UserProfileDto(
            "alice",
            "Alice",
            "alice@example.com",
            "hello bio",
            "#112233",
            avatarData);

        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
        Assert.Equal("Alice", doc.RootElement.GetProperty("displayName").GetString());
        Assert.Equal("alice@example.com", doc.RootElement.GetProperty("email").GetString());
        Assert.Equal("hello bio", doc.RootElement.GetProperty("bio").GetString());
        Assert.Equal("#112233", doc.RootElement.GetProperty("avatarColor").GetString());

        var avatarElement = doc.RootElement.GetProperty("avatarData");
        if (avatarData is null)
            Assert.Equal(JsonValueKind.Null, avatarElement.ValueKind);
        else
            Assert.Equal(Convert.ToBase64String(avatarData), avatarElement.GetString());

        Assert.Equal(original.Username, roundTripped.Username);
        Assert.Equal(original.DisplayName, roundTripped.DisplayName);
        Assert.Equal(original.Email, roundTripped.Email);
        Assert.Equal(original.Bio, roundTripped.Bio);
        Assert.Equal(original.AvatarColor, roundTripped.AvatarColor);
        Assert.Equal(original.AvatarData, roundTripped.AvatarData);
    }

    [Fact]
    public void UserProfileDto_AppliesDefaultsWhenOptionalFieldsOmitted()
    {
        const string json = """{"username":"alice"}""";
        var dto = JsonSerializer.Deserialize<UserProfileDto>(json, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("alice", dto.Username);
        Assert.Null(dto.DisplayName);
        Assert.Null(dto.Email);
        Assert.Null(dto.Bio);
        Assert.Null(dto.AvatarColor);
        Assert.Null(dto.AvatarData);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 10, 20, 30, 240 })]
    public void UpdateProfileRequest_RoundTripsWithCamelCaseAndBase64AvatarData(byte[]? avatarData)
    {
        var original = new UpdateProfileRequest(
            "alice",
            "Alice",
            "alice@example.com",
            "bio",
            "#abcdef",
            avatarData);

        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
        Assert.Equal("Alice", doc.RootElement.GetProperty("displayName").GetString());
        Assert.Equal("alice@example.com", doc.RootElement.GetProperty("email").GetString());
        Assert.Equal("bio", doc.RootElement.GetProperty("bio").GetString());
        Assert.Equal("#abcdef", doc.RootElement.GetProperty("avatarColor").GetString());

        var avatarElement = doc.RootElement.GetProperty("avatarData");
        if (avatarData is null)
            Assert.Equal(JsonValueKind.Null, avatarElement.ValueKind);
        else
            Assert.Equal(Convert.ToBase64String(avatarData), avatarElement.GetString());

        Assert.Equal(original.Username, roundTripped.Username);
        Assert.Equal(original.DisplayName, roundTripped.DisplayName);
        Assert.Equal(original.Email, roundTripped.Email);
        Assert.Equal(original.Bio, roundTripped.Bio);
        Assert.Equal(original.AvatarColor, roundTripped.AvatarColor);
        Assert.Equal(original.AvatarData, roundTripped.AvatarData);
    }

    [Theory]
    [InlineData(new object[] { new string[0] })]
    [InlineData(new object[] { new string[] { "bob", "charlie" } })]
    public void PinnedUsersContracts_RoundTripWithCamelCaseArrays(string[] usernames)
    {
        var response = new PinnedUsersResponse(usernames);
        var roundTrippedResponse = RoundTrip(response, out var responseJson);
        using (var doc = JsonDocument.Parse(responseJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("usernames", out var arr));
            Assert.Equal(JsonValueKind.Array, arr.ValueKind);
        }
        Assert.Equal(response.Usernames, roundTrippedResponse.Usernames);

        var request = new UpdatePinnedUsersRequest(usernames);
        var roundTrippedRequest = RoundTrip(request, out var requestJson);
        using (var doc = JsonDocument.Parse(requestJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("usernames", out var arr));
            Assert.Equal(JsonValueKind.Array, arr.ValueKind);
        }
        Assert.Equal(request.Usernames, roundTrippedRequest.Usernames);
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
    public void Contracts_DeserializeCaseInsensitivelyFromPascalCaseJson()
    {
        const string profileJson = """
            {
                "Username": "alice",
                "DisplayName": "Alice",
                "Email": "alice@example.com",
                "Bio": "hi",
                "AvatarColor": "#000000",
                "AvatarData": "AQID"
            }
            """;
        var profile = JsonSerializer.Deserialize<UserProfileDto>(profileJson, WebJson);
        Assert.NotNull(profile);
        Assert.Equal("alice", profile.Username);
        Assert.Equal("Alice", profile.DisplayName);
        Assert.Equal("alice@example.com", profile.Email);
        Assert.Equal("hi", profile.Bio);
        Assert.Equal("#000000", profile.AvatarColor);
        Assert.Equal(new byte[] { 1, 2, 3 }, profile.AvatarData);

        const string pinnedJson = """{"Usernames":["bob","charlie"]}""";
        var pinned = JsonSerializer.Deserialize<PinnedUsersResponse>(pinnedJson, WebJson);
        Assert.NotNull(pinned);
        Assert.Equal(["bob", "charlie"], pinned.Usernames);

        const string messageJson = """
            {
                "Id": "01234567-89ab-cdef-0123-456789abcdef",
                "From": "alice",
                "To": "bob",
                "Text": "hello",
                "SentAt": "2026-12-17T14:30:00+00:00",
                "IsDeleted": true
            }
            """;
        var msg = JsonSerializer.Deserialize<MessageDto>(messageJson, WebJson);
        Assert.NotNull(msg);
        Assert.Equal("hello", msg.Text);
        Assert.True(msg.IsDeleted);

        const string errorJson = """{"Code":"bad_request","Message":"Invalid."}""";
        var error = JsonSerializer.Deserialize<ErrorResponse>(errorJson, WebJson);
        Assert.Equal(new ErrorResponse("bad_request", "Invalid."), error);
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