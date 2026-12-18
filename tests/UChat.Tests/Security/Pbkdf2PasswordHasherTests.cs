using UChat.Security;

namespace UChat.Tests.Security;

public sealed class Pbkdf2PasswordHasherTests
{
    private static readonly string ValidSalt = Convert.ToBase64String(new byte[16]);
    private static readonly string ValidHash = Convert.ToBase64String(new byte[32]);

    private readonly Pbkdf2PasswordHasher _hasher = new();

    public static TheoryData<string?, string?, string?> InvalidVerifyInputs => new()
    {
        { "", ValidSalt, ValidHash },
        { null, ValidSalt, ValidHash },
        { "secret", "", ValidHash },
        { "secret", null, ValidHash },
        { "secret", "not-base64!", ValidHash },
        { "secret", Convert.ToBase64String(new byte[15]), ValidHash },
        { "secret", Convert.ToBase64String(new byte[17]), ValidHash },
        { "secret", ValidSalt, "" },
        { "secret", ValidSalt, null },
        { "secret", ValidSalt, "not-base64!" },
        { "secret", ValidSalt, Convert.ToBase64String(new byte[31]) },
        { "secret", ValidSalt, Convert.ToBase64String(new byte[33]) },
    };

    [Fact]
    public void HashAndVerify_ValidAndWrongPassword_BehavesCorrectly()
    {
        var (salt, hash) = _hasher.HashPassword("StrongPass123!");

        Assert.Equal(16, Convert.FromBase64String(salt).Length);
        Assert.Equal(32, Convert.FromBase64String(hash).Length);
        Assert.True(_hasher.VerifyPassword("StrongPass123!", salt, hash));
        Assert.False(_hasher.VerifyPassword("WrongPass!", salt, hash));
    }

    [Fact]
    public void HashPassword_SamePasswordTwice_ProducesDifferentSaltAndHash()
    {
        var first = _hasher.HashPassword("StrongPass123!");
        var second = _hasher.HashPassword("StrongPass123!");

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
    }

    [Fact]
    public void HashPassword_NullOrEmpty_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _hasher.HashPassword(null!));
        Assert.Throws<ArgumentException>(() => _hasher.HashPassword(string.Empty));
    }

    [Theory]
    [MemberData(nameof(InvalidVerifyInputs))]
    public void VerifyPassword_InvalidInputs_ReturnsFalse(string? password, string? salt, string? hash)
    {
        Assert.False(_hasher.VerifyPassword(password!, salt!, hash!));
    }
}