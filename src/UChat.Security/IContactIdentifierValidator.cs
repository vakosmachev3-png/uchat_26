namespace UChat.Security;

public enum ContactIdentifierKind
{
    Unknown,
    Username,
    Email,
}

public sealed record ContactIdentifierValidationResult(
    bool IsValid,
    string? NormalizedIdentifier = null,
    ContactIdentifierKind Kind = ContactIdentifierKind.Unknown,
    string? ErrorMessage = null)
{
    public static ContactIdentifierValidationResult Success(string normalizedIdentifier, ContactIdentifierKind kind) =>
        new(true, normalizedIdentifier, kind);

    public static ContactIdentifierValidationResult Failure(string errorMessage) =>
        new(false, null, ContactIdentifierKind.Unknown, errorMessage);
}

public interface IContactIdentifierValidator
{
    string Normalize(string? identifier);

    ContactIdentifierValidationResult Validate(
        string? targetIdentifier,
        string? requesterUsername = null,
        string? requesterEmail = null,
        Guid? requesterUserId = null,
        Guid? targetUserId = null);
}