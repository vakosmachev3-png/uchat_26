using System.Security.Cryptography;

namespace UChat.Security;

public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 600_000;

    public (string Salt, string Hash) HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        Span<byte> hash = stackalloc byte[HashSize];
        DeriveKey(password, salt, hash);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    public bool VerifyPassword(string password, string salt, string hash)
    {
        Span<byte> saltBytes = stackalloc byte[SaltSize];
        Span<byte> expected = stackalloc byte[HashSize];

        if (string.IsNullOrEmpty(password) ||
            !TryDecode(salt, saltBytes) || !TryDecode(hash, expected))
        {
            return false;
        }

        Span<byte> actual = stackalloc byte[HashSize];
        DeriveKey(password, saltBytes, actual);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static void DeriveKey(string password, ReadOnlySpan<byte> salt, Span<byte> destination)
    {
        Rfc2898DeriveBytes.Pbkdf2(password, salt, destination, Iterations, HashAlgorithmName.SHA256);
    }

    private static bool TryDecode(string value, Span<byte> destination)
    {
        return !string.IsNullOrEmpty(value)
            && Convert.TryFromBase64String(value, destination, out int written)
            && written == destination.Length;
    }
}
