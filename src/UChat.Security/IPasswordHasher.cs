namespace UChat.Security;

public interface IPasswordHasher
{
    (string Salt, string Hash) HashPassword(string password);
    bool VerifyPassword(string password, string salt, string hash);
}