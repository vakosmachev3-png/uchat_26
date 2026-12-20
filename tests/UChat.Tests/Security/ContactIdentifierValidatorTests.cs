using UChat.Security;
using Xunit;

namespace UChat.Tests.Security;

public sealed class ContactIdentifierValidatorTests
{
    private readonly ContactIdentifierValidator _validator = new();

    [Theory]
    [InlineData("  Alice_01  ", "alice_01", ContactIdentifierKind.Username)]
    [InlineData("Bob.Smith-2", "bob.smith-2", ContactIdentifierKind.Username)]
    [InlineData("abc", "abc", ContactIdentifierKind.Username)]
    [InlineData(".bobby", ".bobby", ContactIdentifierKind.Username)]
    [InlineData("bobby.", "bobby.", ContactIdentifierKind.Username)]
    [InlineData("a..b", "a..b", ContactIdentifierKind.Username)]
    [InlineData("..hidden", "..hidden", ContactIdentifierKind.Username)]
    [InlineData("user..name", "user..name", ContactIdentifierKind.Username)]
    [InlineData("  USER.Name+tag@Example.COM ", "user.name+tag@example.com", ContactIdentifierKind.Email)]
    [InlineData("O'Brien@Example.com", "o'brien@example.com", ContactIdentifierKind.Email)]
    [InlineData("user@example.c", "user@example.c", ContactIdentifierKind.Email)]
    [InlineData("user@.example.com", "user@.example.com", ContactIdentifierKind.Email)]
    public void Validate_NormalizesValidUsernameAndEmail(
        string input,
        string expectedNormalized,
        ContactIdentifierKind expectedKind)
    {
        ContactIdentifierValidationResult result = _validator.Validate(
            input,
            requesterUsername: "other_user",
            requesterEmail: "other@example.com");

        Assert.True(result.IsValid);
        Assert.Equal(expectedNormalized, result.NormalizedIdentifier);
        Assert.Equal(expectedKind, result.Kind);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public void Validate_EnforcesUsernameLengthBounds()
    {
        string maxValid = new('a', ContactIdentifierValidator.MaxUsernameLength);
        string tooLong = new('a', ContactIdentifierValidator.MaxUsernameLength + 1);

        Assert.True(_validator.Validate(maxValid).IsValid);
        Assert.False(_validator.Validate(tooLong).IsValid);
    }

    [Fact]
    public void Validate_EnforcesEmailMaxLength()
    {
        string domain = "@example.com";
        string maxValid = new string('a', ContactIdentifierValidator.MaxEmailLength - domain.Length) + domain;
        string tooLong = new string('a', ContactIdentifierValidator.MaxEmailLength - domain.Length + 1) + domain;

        Assert.True(_validator.Validate(maxValid).IsValid);
        Assert.False(_validator.Validate(tooLong).IsValid);
    }

    [Theory]
    [InlineData("Alice", "alice", "alice@example.com")]
    [InlineData("  ALICE  ", "Alice", "alice@example.com")]
    [InlineData("ALICE@EXAMPLE.COM", "alice", "alice@example.com")]
    [InlineData("  alice@Example.com ", "alice", "  Alice@example.com")]
    public void Validate_BlocksSelfAddByUsernameOrEmail(
        string targetIdentifier,
        string requesterUsername,
        string requesterEmail)
    {
        ContactIdentifierValidationResult result = _validator.Validate(
            targetIdentifier,
            requesterUsername,
            requesterEmail);

        Assert.False(result.IsValid);
        Assert.Contains("yourself", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_BlocksSelfAddByUserId()
    {
        Guid sameUserId = Guid.NewGuid();

        ContactIdentifierValidationResult result = _validator.Validate(
            "different_alias",
            requesterUsername: "alice",
            requesterEmail: "alice@example.com",
            requesterUserId: sameUserId,
            targetUserId: sameUserId);

        Assert.False(result.IsValid);
        Assert.Contains("yourself", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("олена")]
    [InlineData("bad name")]
    [InlineData("bad\nname")]
    [InlineData("bad@")]
    [InlineData("@example.com")]
    [InlineData("bad@@example.com")]
    [InlineData("user@localhost")]
    [InlineData("user@.com")]
    [InlineData("user@example.")]
    [InlineData("user@.b.")]
    [InlineData("олена@example.com")]
    public void Validate_RejectsInvalidIdentifiers(string invalidIdentifier)
    {
        ContactIdentifierValidationResult result = _validator.Validate(invalidIdentifier);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }
}