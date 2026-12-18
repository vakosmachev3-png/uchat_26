namespace UChat.Data
{
    public sealed record ChatMessage(Guid Id, Guid From, Guid To, string Text, DateTimeOffset SentAt, bool IsEdited, DateTimeOffset? EditedAt);
    public sealed record StoredAccount(Guid Id, string Username, PasswordDigest Password, string Email, DateTimeOffset CreatedAt);
    public sealed record PasswordDigest(string Salt, string Hash);
}

