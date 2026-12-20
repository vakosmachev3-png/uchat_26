namespace UChat.Security;

public sealed class ContactIdentifierValidator : IContactIdentifierValidator
{
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 32;
    public const int MaxEmailLength = 254;

    public string Normalize(string? identifier) =>
        string.IsNullOrWhiteSpace(identifier)
            ? string.Empty
            : identifier.Trim().ToLowerInvariant();

    public ContactIdentifierValidationResult Validate(
        string? targetIdentifier,
        string? requesterUsername = null,
        string? requesterEmail = null,
        Guid? requesterUserId = null,
        Guid? targetUserId = null)
    {
        if (requesterUserId.HasValue
            && targetUserId.HasValue
            && requesterUserId.Value != Guid.Empty
            && requesterUserId.Value == targetUserId.Value)
        {
            return ContactIdentifierValidationResult.Failure("You cannot add yourself as a contact.");
        }

        if (string.IsNullOrWhiteSpace(targetIdentifier))
        {
            return ContactIdentifierValidationResult.Failure("Contact identifier cannot be empty.");
        }

        foreach (char c in targetIdentifier)
        {
            if (char.IsControl(c))
            {
                return ContactIdentifierValidationResult.Failure("Contact identifier contains invalid control characters.");
            }
        }

        string normalized = Normalize(targetIdentifier);
        if (normalized.Any(char.IsWhiteSpace))
        {
            return ContactIdentifierValidationResult.Failure("Contact identifier must not contain whitespace.");
        }

        ContactIdentifierKind kind;
        if (normalized.Contains('@'))
        {
            if (!IsValidEmail(normalized))
            {
                return ContactIdentifierValidationResult.Failure("Contact email format is invalid.");
            }

            kind = ContactIdentifierKind.Email;
        }
        else
        {
            if (!IsValidUsername(normalized))
            {
                return ContactIdentifierValidationResult.Failure(
                    $"Contact username must be {MinUsernameLength}-{MaxUsernameLength} characters and contain only English letters, digits, '.', '_', or '-'.");
            }

            kind = ContactIdentifierKind.Username;
        }

        string normalizedRequesterUsername = Normalize(requesterUsername);
        string normalizedRequesterEmail = Normalize(requesterEmail);

        if ((!string.IsNullOrEmpty(normalizedRequesterUsername)
                && string.Equals(normalized, normalizedRequesterUsername, StringComparison.Ordinal))
            || (!string.IsNullOrEmpty(normalizedRequesterEmail)
                && string.Equals(normalized, normalizedRequesterEmail, StringComparison.Ordinal)))
        {
            return ContactIdentifierValidationResult.Failure("You cannot add yourself as a contact.");
        }

        return ContactIdentifierValidationResult.Success(normalized, kind);
    }

    private static bool IsValidUsername(string username)
    {
        if (username.Length < MinUsernameLength || username.Length > MaxUsernameLength)
        {
            return false;
        }

        foreach (char c in username)
        {
            if (!IsAsciiUsernameChar(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAsciiUsernameChar(char c) =>
        (c is >= 'a' and <= 'z')
        || (c is >= 'A' and <= 'Z')
        || (c is >= '0' and <= '9')
        || c is '_' or '.' or '-';

    private static bool IsValidEmail(string email)
    {
        if (email.Length > MaxEmailLength)
        {
            return false;
        }

        foreach (char c in email)
        {
            if (c is < '!' or > '~')
            {
                return false;
            }
        }

        int atIndex = email.IndexOf('@');
        if (atIndex <= 0 || atIndex != email.LastIndexOf('@') || atIndex == email.Length - 1)
        {
            return false;
        }

        ReadOnlySpan<char> domainPart = email.AsSpan(atIndex + 1);
        return domainPart.Length >= 3 && domainPart[1..^1].Contains('.');
    }
}