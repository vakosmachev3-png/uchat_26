using System.Text.Json;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using Xunit;

namespace UChat.Tests.Protocol;

public sealed class ApiRoutesAndContractsTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly Guid SampleId = Guid.Parse("01234567-89AB-CDEF-0123-456789ABCDEF");
    private const string SampleIdLower = "01234567-89ab-cdef-0123-456789abcdef";
    private const string EmptyGuidLower = "00000000-0000-0000-0000-000000000000";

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
        Assert.Equal("/api/users/search", ApiRoutes.UserSearch);
        Assert.Equal("/api/users/me/avatar", ApiRoutes.MyAvatar);
        Assert.Equal("/api/attachments", ApiRoutes.Attachments);
        Assert.Equal("/api/contacts", ApiRoutes.Contacts);
        Assert.Equal("/api/rooms", ApiRoutes.Rooms);
        Assert.Equal("/api/messages/search", ApiRoutes.MessageSearch);
        Assert.Equal("/hubs/chat", ApiRoutes.ChatHub);
    }

    [Fact]
    public void SignalREvents_MatchExpectedNames()
    {
        Assert.Equal("ReceiveMessage", SignalREvents.ReceiveMessage);
        Assert.Equal("MessageUpdated", SignalREvents.MessageUpdated);
        Assert.Equal("MessageDeleted", SignalREvents.MessageDeleted);
        Assert.Equal("MessageReactionUpdated", SignalREvents.MessageReactionUpdated);
        Assert.Equal("RoomCreatedOrUpdated", SignalREvents.RoomCreatedOrUpdated);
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
    [InlineData("alice", "/api/contacts/alice")]
    [InlineData("", "/api/contacts/")]
    [InlineData("user name", "/api/contacts/user%20name")]
    [InlineData("a&b=c?d#e+f", "/api/contacts/a%26b%3Dc%3Fd%23e%2Bf")]
    [InlineData("a/b%20c", "/api/contacts/a%2Fb%2520c")]
    [InlineData("Олексій", "/api/contacts/%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9")]
    public void Contact_EscapesUsernamePathSegment(string username, string expected)
    {
        Assert.Equal(expected, ApiRoutes.Contact(username));
    }

    [Fact]
    public void Contact_ThrowsOnNullUsername()
    {
        Assert.Throws<ArgumentNullException>(() => ApiRoutes.Contact(null!));
    }

    [Fact]
    public void Room_FormatsGuidAsLowercaseHyphenated()
    {
        Assert.Equal($"/api/rooms/{SampleIdLower}", ApiRoutes.Room(SampleId));
        Assert.Equal($"/api/rooms/{EmptyGuidLower}", ApiRoutes.Room(Guid.Empty));
    }

    [Fact]
    public void RoomMembers_FormatsGuidAsLowercaseHyphenated()
    {
        Assert.Equal($"/api/rooms/{SampleIdLower}/members", ApiRoutes.RoomMembers(SampleId));
        Assert.Equal($"/api/rooms/{EmptyGuidLower}/members", ApiRoutes.RoomMembers(Guid.Empty));
    }

    [Theory]
    [InlineData("alice", $"/api/rooms/{SampleIdLower}/members/alice")]
    [InlineData("", $"/api/rooms/{SampleIdLower}/members/")]
    [InlineData("user name", $"/api/rooms/{SampleIdLower}/members/user%20name")]
    [InlineData("a&b=c?d#e+f", $"/api/rooms/{SampleIdLower}/members/a%26b%3Dc%3Fd%23e%2Bf")]
    [InlineData("a/b%20c", $"/api/rooms/{SampleIdLower}/members/a%2Fb%2520c")]
    [InlineData("Олексій", $"/api/rooms/{SampleIdLower}/members/%D0%9E%D0%BB%D0%B5%D0%BA%D1%81%D1%96%D0%B9")]
    public void RoomMember_EscapesUsernamePathSegment(string username, string expected)
    {
        Assert.Equal(expected, ApiRoutes.RoomMember(SampleId, username));
    }

    [Fact]
    public void RoomMember_ThrowsOnNullUsername()
    {
        Assert.Throws<ArgumentNullException>(() => ApiRoutes.RoomMember(SampleId, null!));
    }

    [Fact]
    public void JoinRoom_FormatsGuidAsLowercaseHyphenated()
    {
        Assert.Equal($"/api/rooms/{SampleIdLower}/join", ApiRoutes.JoinRoom(SampleId));
        Assert.Equal($"/api/rooms/{EmptyGuidLower}/join", ApiRoutes.JoinRoom(Guid.Empty));
    }

    [Fact]
    public void Attachment_FormatsGuidAsLowercaseHyphenated()
    {
        Assert.Equal($"/api/attachments/{SampleIdLower}", ApiRoutes.Attachment(SampleId));
        Assert.Equal($"/api/attachments/{EmptyGuidLower}", ApiRoutes.Attachment(Guid.Empty));
    }

    [Fact]
    public void MessageReactions_FormatsGuidAsLowercaseHyphenated()
    {
        Assert.Equal($"/api/messages/{SampleIdLower}/reactions", ApiRoutes.MessageReactions(SampleId));
        Assert.Equal($"/api/messages/{EmptyGuidLower}/reactions", ApiRoutes.MessageReactions(Guid.Empty));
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
        Assert.Equal($"/api/messages/{SampleIdLower}", ApiRoutes.Message(SampleId));
    }

    [Fact]
    public void Message_FormatsEmptyGuid()
    {
        Assert.Equal($"/api/messages/{EmptyGuidLower}", ApiRoutes.Message(Guid.Empty));
    }

    [Fact]
    public void RegisterRequest_RoundTripsWithAndWithoutEmail()
    {
        var withoutEmail = new RegisterRequest("alice", "secret");
        Assert.Null(withoutEmail.Email);
        Assert.Equal(withoutEmail, RoundTrip(withoutEmail, out var jsonWithoutEmail));
        using (var doc = JsonDocument.Parse(jsonWithoutEmail))
        {
            Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
            Assert.Equal("secret", doc.RootElement.GetProperty("password").GetString());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("email").ValueKind);
        }

        var withEmail = new RegisterRequest("alice", "secret", "alice@example.com");
        Assert.Equal(withEmail, RoundTrip(withEmail, out var jsonWithEmail));
        using (var doc = JsonDocument.Parse(jsonWithEmail))
        {
            Assert.Equal("alice@example.com", doc.RootElement.GetProperty("email").GetString());
        }

        const string omittedEmailJson = """{"username":"alice","password":"secret"}""";
        var deserialized = JsonSerializer.Deserialize<RegisterRequest>(omittedEmailJson, WebJson);
        Assert.Equal(new RegisterRequest("alice", "secret", null), deserialized);
    }

    [Fact]
    public void UserDto_AppliesDefaultsWhenOptionalFieldsOmitted()
    {
        const string json = """{"username":"alice"}""";
        var dto = JsonSerializer.Deserialize<UserDto>(json, WebJson);

        Assert.NotNull(dto);
        Assert.Equal("alice", dto.Username);
        Assert.Null(dto.DisplayName);
        Assert.Null(dto.AvatarUrl);
        Assert.Null(dto.Email);
    }

    [Fact]
    public void UserDto_RoundTripsWithOptionalFieldsPopulated()
    {
        var original = new UserDto("alice", "Alice A", "/api/users/alice/avatar");
        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("username", out _));
        Assert.True(doc.RootElement.TryGetProperty("displayName", out _));
        Assert.True(doc.RootElement.TryGetProperty("avatarUrl", out _));
        Assert.False(doc.RootElement.TryGetProperty("email", out _));
        Assert.Equal(original, roundTripped);
    }

    [Fact]
    public void UserDto_ExcludesEmailFromJsonSerializationAndDeserialization()
    {
        var withEmail = new UserDto("alice", "Alice A", "/api/users/alice/avatar") { Email = "alice@example.com" };
        var json = JsonSerializer.Serialize(withEmail, WebJson);

        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.TryGetProperty("email", out _));

        const string jsonWithEmail = """{"username":"alice","displayName":"Alice A","avatarUrl":"/avatars/1.png","email":"secret@example.com"}""";
        var deserialized = JsonSerializer.Deserialize<UserDto>(jsonWithEmail, WebJson);

        Assert.NotNull(deserialized);
        Assert.Equal("alice", deserialized.Username);
        Assert.Equal("Alice A", deserialized.DisplayName);
        Assert.Equal("/avatars/1.png", deserialized.AvatarUrl);
        Assert.Null(deserialized.Email);
    }

    [Fact]
    public void UserProfileDto_SerializesCamelCaseWithAvatarUrlAndIgnoresAvatarData()
    {
        var withUrl = new UserProfileDto("alice", "Alice", "alice@example.com", "hello bio", "#112233", "/avatars/alice.png");
        var jsonWithUrl = JsonSerializer.Serialize(withUrl, WebJson);
        using (var doc = JsonDocument.Parse(jsonWithUrl))
        {
            Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
            Assert.Equal("Alice", doc.RootElement.GetProperty("displayName").GetString());
            Assert.Equal("alice@example.com", doc.RootElement.GetProperty("email").GetString());
            Assert.Equal("hello bio", doc.RootElement.GetProperty("bio").GetString());
            Assert.Equal("#112233", doc.RootElement.GetProperty("avatarColor").GetString());
            Assert.Equal("/avatars/alice.png", doc.RootElement.GetProperty("avatarUrl").GetString());
            Assert.False(doc.RootElement.TryGetProperty("avatarData", out _));
        }

        byte[] legacyBytes = [1, 2, 3, 255];
        var withLegacyBytes = new UserProfileDto("alice", "Alice", "alice@example.com", "hello bio", "#112233", legacyBytes);
        Assert.Equal(legacyBytes, withLegacyBytes.AvatarData);
        Assert.Null(withLegacyBytes.AvatarUrl);

        var jsonWithLegacyBytes = JsonSerializer.Serialize(withLegacyBytes, WebJson);
        using (var doc = JsonDocument.Parse(jsonWithLegacyBytes))
        {
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("avatarUrl").ValueKind);
            Assert.False(doc.RootElement.TryGetProperty("avatarData", out _));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/avatars/alice.png")]
    public void UserProfileDto_RoundTripsWithCamelCaseAndAvatarUrl(string? avatarUrl)
    {
        var original = new UserProfileDto(
            "alice",
            "Alice",
            "alice@example.com",
            "hello bio",
            "#112233",
            avatarUrl);

        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
        Assert.Equal("Alice", doc.RootElement.GetProperty("displayName").GetString());
        Assert.Equal("alice@example.com", doc.RootElement.GetProperty("email").GetString());
        Assert.Equal("hello bio", doc.RootElement.GetProperty("bio").GetString());
        Assert.Equal("#112233", doc.RootElement.GetProperty("avatarColor").GetString());

        var avatarUrlElement = doc.RootElement.GetProperty("avatarUrl");
        if (avatarUrl is null)
            Assert.Equal(JsonValueKind.Null, avatarUrlElement.ValueKind);
        else
            Assert.Equal(avatarUrl, avatarUrlElement.GetString());

        Assert.False(doc.RootElement.TryGetProperty("avatarData", out _));
        Assert.Equal(original, roundTripped);
        Assert.Null(roundTripped.AvatarData);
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
        Assert.Null(dto.AvatarUrl);
        Assert.Null(dto.AvatarData);
    }

    [Fact]
    public void UpdateProfileRequest_SerializesCamelCaseWithAvatarUrlAndIgnoresAvatarData()
    {
        var withUrl = new UpdateProfileRequest("alice", "Alice", "alice@example.com", "bio", "#abcdef")
        {
            AvatarUrl = "/avatars/alice.png"
        };
        var jsonWithUrl = JsonSerializer.Serialize(withUrl, WebJson);
        using (var doc = JsonDocument.Parse(jsonWithUrl))
        {
            Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
            Assert.Equal("Alice", doc.RootElement.GetProperty("displayName").GetString());
            Assert.Equal("alice@example.com", doc.RootElement.GetProperty("email").GetString());
            Assert.Equal("bio", doc.RootElement.GetProperty("bio").GetString());
            Assert.Equal("#abcdef", doc.RootElement.GetProperty("avatarColor").GetString());
            Assert.Equal("/avatars/alice.png", doc.RootElement.GetProperty("avatarUrl").GetString());
            Assert.False(doc.RootElement.TryGetProperty("avatarData", out _));
        }

        byte[] legacyBytes = [10, 20, 30, 240];
        var withLegacyBytes = new UpdateProfileRequest(null, "Alice", null, null, null, legacyBytes);
        Assert.Equal(legacyBytes, withLegacyBytes.AvatarData);
        Assert.Null(withLegacyBytes.AvatarUrl);

        var jsonWithLegacyBytes = JsonSerializer.Serialize(withLegacyBytes, WebJson);
        using (var doc = JsonDocument.Parse(jsonWithLegacyBytes))
        {
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("username").ValueKind);
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("avatarUrl").ValueKind);
            Assert.False(doc.RootElement.TryGetProperty("avatarData", out _));
        }
    }

    [Theory]
    [InlineData("alice", null)]
    [InlineData(null, "/avatars/alice.png")]
    public void UpdateProfileRequest_RoundTripsWithCamelCaseAndAvatarUrl(string? username, string? avatarUrl)
    {
        var original = new UpdateProfileRequest(
            username,
            "Alice",
            "alice@example.com",
            "bio",
            "#abcdef")
        {
            AvatarUrl = avatarUrl
        };

        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        if (username is null)
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("username").ValueKind);
        else
            Assert.Equal(username, doc.RootElement.GetProperty("username").GetString());

        Assert.Equal("Alice", doc.RootElement.GetProperty("displayName").GetString());
        Assert.Equal("alice@example.com", doc.RootElement.GetProperty("email").GetString());
        Assert.Equal("bio", doc.RootElement.GetProperty("bio").GetString());
        Assert.Equal("#abcdef", doc.RootElement.GetProperty("avatarColor").GetString());

        var avatarUrlElement = doc.RootElement.GetProperty("avatarUrl");
        if (avatarUrl is null)
            Assert.Equal(JsonValueKind.Null, avatarUrlElement.ValueKind);
        else
            Assert.Equal(avatarUrl, avatarUrlElement.GetString());

        Assert.False(doc.RootElement.TryGetProperty("avatarData", out _));
        Assert.Equal(original, roundTripped);
        Assert.Null(roundTripped.AvatarData);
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
    public void SendMessageRequest_CompatibilityConstructorAndSerialization_MatchContract()
    {
        var dm = new SendMessageRequest("bob", "hello");
        Assert.Equal("bob", dm.RecipientUsername);
        Assert.Equal("bob", dm.To);
        Assert.Null(dm.RoomId);
        Assert.Equal("hello", dm.Content);
        Assert.Equal("hello", dm.Text);
        Assert.Null(dm.AttachmentIds);

        var dmJson = JsonSerializer.Serialize(dm, WebJson);
        using (var doc = JsonDocument.Parse(dmJson))
        {
            Assert.Equal("bob", doc.RootElement.GetProperty("To").GetString());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("roomId").ValueKind);
            Assert.Equal("hello", doc.RootElement.GetProperty("Text").GetString());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("attachmentIds").ValueKind);
        }

        var attachmentId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var roomMsg = new SendMessageRequest(null, SampleId, null, [attachmentId]);
        Assert.Equal("", roomMsg.To);
        Assert.Equal("", roomMsg.Text);

        var roomJson = JsonSerializer.Serialize(roomMsg, WebJson);
        using (var doc = JsonDocument.Parse(roomJson))
        {
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("To").ValueKind);
            Assert.Equal(SampleId, doc.RootElement.GetProperty("roomId").GetGuid());
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("Text").ValueKind);
            var ids = doc.RootElement.GetProperty("attachmentIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();
            Assert.Equal([attachmentId], ids);
        }
    }

    [Fact]
    public void SendMessageRequest_RoundTripsDirectAndRoomPayloads()
    {
        var dm = new SendMessageRequest("bob", "hello");
        var dmRoundTripped = RoundTrip(dm, out _);
        Assert.Equal(dm, dmRoundTripped);

        var attachmentId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var roomMsg = new SendMessageRequest(null, SampleId, null, [attachmentId]);
        var roomRoundTripped = RoundTrip(roomMsg, out _);
        Assert.Null(roomRoundTripped.RecipientUsername);
        Assert.Equal(SampleId, roomRoundTripped.RoomId);
        Assert.Null(roomRoundTripped.Content);
        Assert.Equal([attachmentId], roomRoundTripped.AttachmentIds ?? []);
    }

    [Fact]
    public void MessageDto_CompatibilityConstructorAliasesAndSerialization_MatchContract()
    {
        var sentAt = new DateTimeOffset(2026, 12, 17, 14, 30, 0, TimeSpan.FromHours(2));
        var dm = new MessageDto(SampleId, "alice", "bob", "hello", sentAt);

        Assert.Equal("bob", dm.RecipientUsername);
        Assert.Equal("bob", dm.To);
        Assert.Null(dm.RoomId);
        Assert.Equal("hello", dm.Content);
        Assert.Equal("hello", dm.Text);
        Assert.Null(dm.EditedAt);
        Assert.False(dm.IsDeleted);
        Assert.Null(dm.Attachments);
        Assert.Null(dm.Reactions);

        var edited = dm with { Text = "updated" };
        Assert.Equal("updated", edited.Content);
        Assert.Equal("updated", edited.Text);

        var attachment = new AttachmentDto(Guid.NewGuid(), "doc.pdf", "application/pdf", 1234, "/api/attachments/1");
        var reaction = new MessageReactionDto("👍", 2, true);
        var roomMsg = new MessageDto(SampleId, "alice", null, SampleId, null, sentAt, null, false, [attachment], [reaction]);
        Assert.Equal("", roomMsg.To);
        Assert.Equal("", roomMsg.Text);

        var json = JsonSerializer.Serialize(roomMsg, WebJson);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("id", out _));
        Assert.True(doc.RootElement.TryGetProperty("from", out _));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("To").ValueKind);
        Assert.Equal(SampleId, doc.RootElement.GetProperty("roomId").GetGuid());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("Text").ValueKind);
        Assert.True(doc.RootElement.TryGetProperty("sentAt", out _));
        Assert.True(doc.RootElement.TryGetProperty("editedAt", out _));
        Assert.True(doc.RootElement.TryGetProperty("isDeleted", out _));
        Assert.Equal(1, doc.RootElement.GetProperty("attachments").GetArrayLength());
        Assert.Equal(1, doc.RootElement.GetProperty("reactions").GetArrayLength());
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
        Assert.Equal(SampleId, dto.Id);
        Assert.Equal("alice", dto.From);
        Assert.Equal("bob", dto.RecipientUsername);
        Assert.Equal("bob", dto.To);
        Assert.Null(dto.RoomId);
        Assert.Equal("hello", dto.Content);
        Assert.Equal("hello", dto.Text);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 14, 30, 0, TimeSpan.FromHours(2)), dto.SentAt);
        Assert.Null(dto.EditedAt);
        Assert.False(dto.IsDeleted);
        Assert.Null(dto.Attachments);
        Assert.Null(dto.Reactions);
    }

    [Fact]
    public void MessageDto_RoundTripsWithEditedAtIsDeletedAttachmentsAndReactionsPopulated()
    {
        var sentAt = new DateTimeOffset(2026, 12, 17, 14, 30, 0, TimeSpan.FromHours(2));
        var editedAt = sentAt.AddMinutes(5);
        var attachment = new AttachmentDto(
            Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            "photo.png",
            "image/png",
            4096,
            "/api/attachments/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
            "/api/attachments/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee/preview",
            "abc123");
        var reaction = new MessageReactionDto("🔥", 3, true);

        var original = new MessageDto(
            SampleId,
            "alice",
            "bob",
            null,
            "edited",
            sentAt,
            editedAt,
            IsDeleted: true,
            Attachments: [attachment],
            Reactions: [reaction]);

        var roundTripped = RoundTrip(original, out var json);

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("id", out _));
        Assert.True(doc.RootElement.TryGetProperty("from", out _));
        Assert.True(doc.RootElement.TryGetProperty("To", out _));
        Assert.True(doc.RootElement.TryGetProperty("roomId", out _));
        Assert.True(doc.RootElement.TryGetProperty("Text", out _));
        Assert.True(doc.RootElement.TryGetProperty("sentAt", out _));
        Assert.True(doc.RootElement.TryGetProperty("editedAt", out _));
        Assert.True(doc.RootElement.TryGetProperty("isDeleted", out _));
        Assert.True(doc.RootElement.TryGetProperty("attachments", out _));
        Assert.True(doc.RootElement.TryGetProperty("reactions", out _));

        Assert.Equal(original.Id, roundTripped.Id);
        Assert.Equal(original.From, roundTripped.From);
        Assert.Equal(original.RecipientUsername, roundTripped.RecipientUsername);
        Assert.Equal(original.RoomId, roundTripped.RoomId);
        Assert.Equal(original.Content, roundTripped.Content);
        Assert.Equal(original.SentAt, roundTripped.SentAt);
        Assert.Equal(original.EditedAt, roundTripped.EditedAt);
        Assert.Equal(original.IsDeleted, roundTripped.IsDeleted);
        Assert.Equal(original.Attachments, roundTripped.Attachments);
        Assert.Equal(original.Reactions, roundTripped.Reactions);
    }

    [Fact]
    public void EditMessageRequest_RoundTripsAndExposesTextAlias()
    {
        var edit = new EditMessageRequest("updated");
        Assert.Equal("updated", edit.Content);
        Assert.Equal("updated", edit.Text);

        var roundTripped = RoundTrip(edit, out var json);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal("updated", doc.RootElement.GetProperty("Text").GetString());
        }
        Assert.Equal(edit, roundTripped);

        var fromLowercase = JsonSerializer.Deserialize<EditMessageRequest>("""{"text":"lower"}""", WebJson);
        Assert.Equal(new EditMessageRequest("lower"), fromLowercase);
    }

    [Fact]
    public void NewContracts_RoundTripWithCamelCaseAndOptionalDefaults()
    {
        var userSearch = new UserSearchRequest("alice@example.com");
        Assert.Equal(userSearch, RoundTrip(userSearch, out var userSearchJson));
        using (var doc = JsonDocument.Parse(userSearchJson))
        {
            Assert.Equal("alice@example.com", doc.RootElement.GetProperty("query").GetString());
        }

        var avatar = new AvatarResponse("/avatars/alice.png");
        Assert.Equal(avatar, RoundTrip(avatar, out var avatarJson));
        using (var doc = JsonDocument.Parse(avatarJson))
        {
            Assert.Equal("/avatars/alice.png", doc.RootElement.GetProperty("avatarUrl").GetString());
        }

        var attachment = new AttachmentDto(
            SampleId,
            "report.pdf",
            "application/pdf",
            2048,
            $"/api/attachments/{SampleIdLower}",
            $"/api/attachments/{SampleIdLower}/preview",
            "deadbeef");
        Assert.Equal(attachment, RoundTrip(attachment, out var attachmentJson));
        using (var doc = JsonDocument.Parse(attachmentJson))
        {
            Assert.Equal(SampleId, doc.RootElement.GetProperty("id").GetGuid());
            Assert.Equal("report.pdf", doc.RootElement.GetProperty("fileName").GetString());
            Assert.Equal("application/pdf", doc.RootElement.GetProperty("contentType").GetString());
            Assert.Equal(2048, doc.RootElement.GetProperty("size").GetInt64());
            Assert.Equal($"/api/attachments/{SampleIdLower}", doc.RootElement.GetProperty("downloadUrl").GetString());
            Assert.Equal($"/api/attachments/{SampleIdLower}/preview", doc.RootElement.GetProperty("previewUrl").GetString());
            Assert.Equal("deadbeef", doc.RootElement.GetProperty("sha256").GetString());
        }

        var minimalAttachment = JsonSerializer.Deserialize<AttachmentDto>(
            $$"""{"id":"{{SampleIdLower}}","fileName":"a.txt","contentType":"text/plain","size":5,"downloadUrl":"/dl"}""",
            WebJson);
        Assert.Equal(new AttachmentDto(SampleId, "a.txt", "text/plain", 5, "/dl"), minimalAttachment);

        var reaction = new MessageReactionDto("🎉", 4, true);
        Assert.Equal(reaction, RoundTrip(reaction, out var reactionJson));
        using (var doc = JsonDocument.Parse(reactionJson))
        {
            Assert.Equal("🎉", doc.RootElement.GetProperty("emoji").GetString());
            Assert.Equal(4, doc.RootElement.GetProperty("count").GetInt32());
            Assert.True(doc.RootElement.GetProperty("reactedByMe").GetBoolean());
        }

        var toggleReaction = new ToggleMessageReactionRequest("🎉");
        Assert.Equal(toggleReaction, RoundTrip(toggleReaction, out var toggleJson));
        using (var doc = JsonDocument.Parse(toggleJson))
        {
            Assert.Equal("🎉", doc.RootElement.GetProperty("emoji").GetString());
        }

        var reactionEvent = new MessageReactionUpdatedEvent(SampleId, "🎉", "alice", true, 4);
        Assert.Equal(reactionEvent, RoundTrip(reactionEvent, out var reactionEventJson));
        using (var doc = JsonDocument.Parse(reactionEventJson))
        {
            Assert.Equal(SampleId, doc.RootElement.GetProperty("messageId").GetGuid());
            Assert.Equal("🎉", doc.RootElement.GetProperty("emoji").GetString());
            Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
            Assert.True(doc.RootElement.GetProperty("added").GetBoolean());
            Assert.Equal(4, doc.RootElement.GetProperty("count").GetInt32());
        }

        var contact = new ContactDto("bob", "Bob B", "/avatars/bob.png");
        Assert.Equal(contact, RoundTrip(contact, out var contactJson));
        using (var doc = JsonDocument.Parse(contactJson))
        {
            Assert.Equal("bob", doc.RootElement.GetProperty("username").GetString());
            Assert.Equal("Bob B", doc.RootElement.GetProperty("displayName").GetString());
            Assert.Equal("/avatars/bob.png", doc.RootElement.GetProperty("avatarUrl").GetString());
        }

        var minimalContact = JsonSerializer.Deserialize<ContactDto>("""{"username":"bob"}""", WebJson);
        Assert.Equal(new ContactDto("bob"), minimalContact);

        var addContact = new AddContactRequest("bob");
        Assert.Equal(addContact, RoundTrip(addContact, out var addContactJson));
        using (var doc = JsonDocument.Parse(addContactJson))
        {
            Assert.Equal("bob", doc.RootElement.GetProperty("username").GetString());
        }

        var member = new RoomMemberDto("alice", "owner");
        Assert.Equal(member, RoundTrip(member, out var memberJson));
        using (var doc = JsonDocument.Parse(memberJson))
        {
            Assert.Equal("alice", doc.RootElement.GetProperty("username").GetString());
            Assert.Equal("owner", doc.RootElement.GetProperty("role").GetString());
        }

        var createdAt = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(2));
        var room = new RoomDto(SampleId, "general", "Main room", "alice", true, createdAt, [member]);
        var roomRoundTripped = RoundTrip(room, out var roomJson);
        using (var doc = JsonDocument.Parse(roomJson))
        {
            Assert.Equal(SampleId, doc.RootElement.GetProperty("id").GetGuid());
            Assert.Equal("general", doc.RootElement.GetProperty("name").GetString());
            Assert.Equal("Main room", doc.RootElement.GetProperty("description").GetString());
            Assert.Equal("alice", doc.RootElement.GetProperty("createdBy").GetString());
            Assert.True(doc.RootElement.GetProperty("isPublic").GetBoolean());
            Assert.True(doc.RootElement.TryGetProperty("createdAt", out _));
            Assert.Equal(1, doc.RootElement.GetProperty("members").GetArrayLength());
        }
        Assert.Equal(room.Id, roomRoundTripped.Id);
        Assert.Equal(room.Name, roomRoundTripped.Name);
        Assert.Equal(room.Description, roomRoundTripped.Description);
        Assert.Equal(room.CreatedBy, roomRoundTripped.CreatedBy);
        Assert.Equal(room.IsPublic, roomRoundTripped.IsPublic);
        Assert.Equal(room.CreatedAt, roomRoundTripped.CreatedAt);
        Assert.Equal(room.Members, roomRoundTripped.Members);

        var minimalRoom = JsonSerializer.Deserialize<RoomDto>(
            $$"""{"id":"{{SampleIdLower}}","name":"dev","description":null,"createdBy":"alice","isPublic":false,"createdAt":"2026-12-20T10:00:00+02:00"}""",
            WebJson);
        Assert.NotNull(minimalRoom);
        Assert.Null(minimalRoom.Description);
        Assert.Null(minimalRoom.Members);
        Assert.Equal(createdAt, minimalRoom.CreatedAt);

        var createRoom = new CreateRoomRequest("general", "Main room", true);
        Assert.Equal(createRoom, RoundTrip(createRoom, out var createRoomJson));
        using (var doc = JsonDocument.Parse(createRoomJson))
        {
            Assert.Equal("general", doc.RootElement.GetProperty("name").GetString());
            Assert.Equal("Main room", doc.RootElement.GetProperty("description").GetString());
            Assert.True(doc.RootElement.GetProperty("isPublic").GetBoolean());
        }

        var addMember = new AddRoomMemberRequest("bob");
        Assert.Equal(addMember, RoundTrip(addMember, out var addMemberJson));
        using (var doc = JsonDocument.Parse(addMemberJson))
        {
            Assert.Equal("bob", doc.RootElement.GetProperty("username").GetString());
        }

        var roomEvent = new RoomCreatedOrUpdatedEvent(room);
        var roomEventRoundTripped = RoundTrip(roomEvent, out var roomEventJson);
        using (var doc = JsonDocument.Parse(roomEventJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("room", out _));
        }
        Assert.Equal(room.Id, roomEventRoundTripped.Room.Id);
        Assert.Equal(room.Members, roomEventRoundTripped.Room.Members);

        var messageSearch = new MessageSearchRequest("hello", "bob", SampleId);
        Assert.Equal(messageSearch, RoundTrip(messageSearch, out var messageSearchJson));
        using (var doc = JsonDocument.Parse(messageSearchJson))
        {
            Assert.Equal("hello", doc.RootElement.GetProperty("query").GetString());
            Assert.Equal("bob", doc.RootElement.GetProperty("withUsername").GetString());
            Assert.Equal(SampleId, doc.RootElement.GetProperty("roomId").GetGuid());
        }

        var minimalSearch = JsonSerializer.Deserialize<MessageSearchRequest>("""{"query":"hello"}""", WebJson);
        Assert.Equal(new MessageSearchRequest("hello"), minimalSearch);
    }

    [Fact]
    public void MessageSearchResultDto_RoundTripsWithMessagePayload()
    {
        var sentAt = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(2));
        var result = new MessageSearchResultDto(new MessageDto(SampleId, "alice", "bob", "matched", sentAt));

        var roundTripped = RoundTrip(result, out var json);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("message", out _));
        Assert.Equal(result, roundTripped);
    }

    [Fact]
    public void Contracts_DeserializeCaseInsensitivelyFromPascalCaseJson()
    {
        const string pinnedJson = """{"Usernames":["bob","charlie"]}""";
        var pinned = JsonSerializer.Deserialize<PinnedUsersResponse>(pinnedJson, WebJson);
        Assert.NotNull(pinned);
        Assert.Equal(["bob", "charlie"], pinned.Usernames);

        const string errorJson = """{"Code":"bad_request","Message":"Invalid."}""";
        var error = JsonSerializer.Deserialize<ErrorResponse>(errorJson, WebJson);
        Assert.Equal(new ErrorResponse("bad_request", "Invalid."), error);

        const string reactionEventJson = """
            {
                "MessageId": "01234567-89ab-cdef-0123-456789abcdef",
                "Emoji": "👍",
                "Username": "alice",
                "Added": true,
                "Count": 2
            }
            """;
        var reactionEvent = JsonSerializer.Deserialize<MessageReactionUpdatedEvent>(reactionEventJson, WebJson);
        Assert.Equal(new MessageReactionUpdatedEvent(SampleId, "👍", "alice", true, 2), reactionEvent);

        const string roomJson = """
            {
                "Id": "01234567-89ab-cdef-0123-456789abcdef",
                "Name": "general",
                "Description": "desc",
                "CreatedBy": "alice",
                "IsPublic": true,
                "CreatedAt": "2026-12-20T10:00:00+00:00",
                "Members": [{"Username":"alice","Role":"owner"}]
            }
            """;
        var room = JsonSerializer.Deserialize<RoomDto>(roomJson, WebJson);
        Assert.NotNull(room);
        Assert.Equal("general", room.Name);
        Assert.Equal([new RoomMemberDto("alice", "owner")], room.Members ?? []);
    }

    [Fact]
    public void ProfileAndMessageContracts_DeserializeCaseInsensitivelyFromPascalCaseJson()
    {
        const string profileJson = """
            {
                "Username": "alice",
                "DisplayName": "Alice",
                "Email": "alice@example.com",
                "Bio": "hi",
                "AvatarColor": "#000000",
                "AvatarUrl": "/avatars/alice.png"
            }
            """;
        var profile = JsonSerializer.Deserialize<UserProfileDto>(profileJson, WebJson);
        Assert.NotNull(profile);
        Assert.Equal("alice", profile.Username);
        Assert.Equal("Alice", profile.DisplayName);
        Assert.Equal("alice@example.com", profile.Email);
        Assert.Equal("hi", profile.Bio);
        Assert.Equal("#000000", profile.AvatarColor);
        Assert.Equal("/avatars/alice.png", profile.AvatarUrl);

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
    }

    [Fact]
    public void RemainingContracts_RoundTripWithCamelCaseProperties()
    {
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
