using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace UChat.Data
{
    public sealed record ChatMessage(Guid Id, string From, string To, string Text, DateTimeOffset SentAt);
    public sealed record StoredAccount(Guid Id, string Username, PasswordDigest Password, string PhoneNumber, DateTime CreatedAt);
    public sealed record PasswordDigest(string Salt, string Hash);
}