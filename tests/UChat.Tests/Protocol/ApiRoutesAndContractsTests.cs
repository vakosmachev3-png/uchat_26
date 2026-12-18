using System.Text.Json;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using Xunit;

namespace UChat.Tests.Protocol;

public sealed class ApiRoutesAndContractsTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("user name", "/api/messages?withUsername=user%20name")]
    [InlineData("a&b=c?d#e+f", "/api/messages?withUsername=a%26b%3Dc%3Fd%23e%2Bf")]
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
    public void MessageDto_AppliesDefaultsAndPreservesOffsetWhenOptimalFieldsOmitted()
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
}