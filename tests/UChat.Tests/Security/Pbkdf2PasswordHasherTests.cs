using System.Text;
using UChat.Security;

namespace UChat.Tests.Security;

public sealed class Pbkdf2PasswordHasherTests
{
    private const string KnownPassword = "UChat-łódź-123";
    private const string KnownSalt = "AAECAwQFBgcICQoLDA0ODw==";
    private const string KnownHash = "tINu5OWYBo/uZiY84qy4rukh2OjmHgERmfEXeJDzPng=";

    private static readonly Lazy<((string Salt, string Hash) First, (string Salt, string Hash) Second)> GeneratedPair =
        new(() =>
        {
            var hasher = new Pbkdf2PasswordHasher();
            return (hasher.HashPassword(KnownPassword), hasher.HashPassword(KnownPassword));
        });

    private readonly IPasswordHasher _hasher = new Pbkdf2PasswordHasher();

    public static TheoryData<string?, string?, string?> InvalidVerifyInputs => new()
    {
        { string.Empty, KnownSalt, KnownHash },
        { null, KnownSalt, KnownHash },
        { KnownPassword, string.Empty, KnownHash },
        { KnownPassword, null, KnownHash },
        { KnownPassword, "   ", KnownHash },
        { KnownPassword, "not-base64!", KnownHash },
        { KnownPassword, Convert.ToBase64String(new byte[15]), KnownHash },
        { KnownPassword, Convert.ToBase64String(new byte[17]), KnownHash },
        { KnownPassword, KnownHash, KnownSalt }, // swapped salt and hash (32 vs 16 bytes)
        { KnownPassword, KnownSalt, string.Empty },
        { KnownPassword, KnownSalt, null },
        { KnownPassword, KnownSalt, "   " },
        { KnownPassword, KnownSalt, "not-base64!" },
        { KnownPassword, KnownSalt, Convert.ToBase64String(new byte[31]) },
        { KnownPassword, KnownSalt, Convert.ToBase64String(new byte[33]) },
    };

    public static TheoryData<string> MismatchedPasswords => new()
    {
        KnownPassword + "!",
        "uchat-łódź-123",
        " " + KnownPassword,
        KnownPassword + " ",
        KnownPassword.Normalize(NormalizationForm.FormD),
    };

    [Fact]
    public void Known_Pbkdf2_Sha256_Vector_Is_Accepted()
    {
        Assert.True(_hasher.VerifyPassword(KnownPassword, KnownSalt, KnownHash));
    }

    [Fact]
    public void HashPassword_Produces_Expected_Lengths_And_RoundTrips()
    {
        var (salt, hash) = GeneratedPair.Value.First;

        Assert.Equal(24, salt.Length);
        Assert.Equal(44, hash.Length);
        Assert.Equal(16, Convert.FromBase64String(salt).Length);
        Assert.Equal(32, Convert.FromBase64String(hash).Length);
        Assert.True(_hasher.VerifyPassword(KnownPassword, salt, hash));
    }

    [Fact]
    public void HashPassword_SamePasswordTwice_ProducesDifferentSaltAndHash()
    {
        var (first, second) = GeneratedPair.Value;

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
        Assert.True(_hasher.VerifyPassword(KnownPassword, first.Salt, first.Hash));
        Assert.True(_hasher.VerifyPassword(KnownPassword, second.Salt, second.Hash));
    }

    [Fact]
    public void HashPassword_NullOrEmpty_Throws()
    {
        var nullEx = Assert.Throws<ArgumentNullException>(() => _hasher.HashPassword(null!));
        Assert.Equal("password", nullEx.ParamName);

        var emptyEx = Assert.Throws<ArgumentException>(() => _hasher.HashPassword(string.Empty));
        Assert.Equal("password", emptyEx.ParamName);
    }

    [Theory]
    [MemberData(nameof(InvalidVerifyInputs))]
    public void VerifyPassword_InvalidInputs_ReturnsFalse(string? password, string? salt, string? hash)
    {
        Assert.False(_hasher.VerifyPassword(password!, salt!, hash!));
    }

    [Theory]
    [MemberData(nameof(MismatchedPasswords))]
    public void VerifyPassword_Mismatched_Password_Variants_Are_Rejected(string candidate)
    {
        Assert.NotEqual(KnownPassword, candidate);
        Assert.False(_hasher.VerifyPassword(candidate, KnownSalt, KnownHash));
    }

    [Fact]
    public void VerifyPassword_CrossPaired_Salt_And_Hash_Is_Rejected()
    {
        var (first, second) = GeneratedPair.Value;
        Assert.False(_hasher.VerifyPassword(KnownPassword, first.Salt, second.Hash));
    }

    [Fact]
    public void VerifyPassword_Single_Bit_Flip_In_Hash_Is_Rejected()
    {
        byte[] hashBytes = Convert.FromBase64String(KnownHash);
        hashBytes[0] ^= 0x01;
        string tamperedHash = Convert.ToBase64String(hashBytes);

        Assert.False(_hasher.VerifyPassword(KnownPassword, KnownSalt, tamperedHash));
    }

    [Fact]
    public void VerifyPassword_WhitespaceOnly_Password_RoundTrips()
    {
        var (salt, hash) = _hasher.HashPassword("   ");

        Assert.True(_hasher.VerifyPassword("   ", salt, hash));
        Assert.False(_hasher.VerifyPassword("  ", salt, hash));
    }

    [Fact]
    public void VerifyPassword_EmbeddedNull_Password_Is_Not_Truncated()
    {
        var (salt, hash) = _hasher.HashPassword("abc\0def");

        Assert.True(_hasher.VerifyPassword("abc\0def", salt, hash));
        Assert.False(_hasher.VerifyPassword("abc", salt, hash));
    }

    [Fact]
    public void VerifyPassword_Long_Password_Is_Not_Truncated()
    {
        string prefix = new('a', 10_000);
        var (salt, hash) = _hasher.HashPassword(prefix + "1");

        Assert.True(_hasher.VerifyPassword(prefix + "1", salt, hash));
        Assert.False(_hasher.VerifyPassword(prefix + "2", salt, hash));
    }

    [Fact]
    public void VerifyPassword_Base64_With_Ascii_Whitespace_Is_Currently_Accepted()
    {
        // Convert.TryFromBase64String ignores ASCII whitespace (' ', '\t', '\r', '\n').
        // Flip this assertion if TryDecode is later tightened to reject padded strings.
        Assert.True(_hasher.VerifyPassword(KnownPassword, " " + KnownSalt + "\n", "\t" + KnownHash + " "));
    }

    [Fact]
    public void Concurrent_Hash_And_Verify_Is_ThreadSafe()
    {
        Parallel.For(0, 4, i =>
        {
            string password = $"{KnownPassword}-{i}";
            var (salt, hash) = _hasher.HashPassword(password);
            Assert.True(_hasher.VerifyPassword(password, salt, hash));
        });
    }
}