using UChat.Security;

namespace UChat.Tests;

public class PasswordHasherTests
{
    private readonly IPasswordHasher _hasher = new Pbkdf2PasswordHasher();
    private const string Password = "UChat-łódź-123";

    [Fact]
    public void Same_Password_Produces_Different_Salts_And_Hashes()
    {
        var first = _hasher.HashPassword(Password);
        var second = _hasher.HashPassword(Password);

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
        Assert.True(_hasher.VerifyPassword(Password, first.Salt, first.Hash));
        Assert.True(_hasher.VerifyPassword(Password, second.Salt, second.Hash));
    }

    [Fact]
    public void Wrong_Password_Is_Rejected()
    {
        var (salt, hash) = _hasher.HashPassword(Password);
        Assert.False(_hasher.VerifyPassword(Password + "!", salt, hash));
    }

    [Fact]
    public void Known_Pbkdf2_Sha256_Vector_Is_Accepted()
    {
        Assert.True(_hasher.VerifyPassword(Password, "AAECAwQFBgcICQoLDA0ODw==",
            "tINu5OWYBo/uZiY84qy4rukh2OjmHgERmfEXeJDzPng="));
    }

    [Fact]
    public void Empty_Password_Cannot_Be_Hashed()
    {
        Assert.Throws<ArgumentException>(() => _hasher.HashPassword(""));
    }

    [Theory]
    [InlineData("invalid!", "bad")]
    [InlineData("AA==", "AA==")]
    [InlineData("AAECAwQFBgcICQoLDA0ODw==", "AA==")]
    public void Malformed_Database_Values_Are_Rejected(string salt, string hash)
    {
        Assert.False(_hasher.VerifyPassword(Password, salt, hash));
    }
}
