namespace UChat.Security;

public sealed class ContactIdentifierValidator : IContactIdentifierValidator
{
    public const int MinUsernameLength = 2;
    public const int MaxUsernameLength = 64;
    public const int MaxEmailLength = 254;
    public const int MaxEmailLocalPartLength = 64;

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
                    $"Contact username must be {MinUsernameLength}-{MaxUsernameLength} characters and contain only letters, digits, '.', '_', or '-'.");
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

        if (username.StartsWith('.') || username.EndsWith('.') || username.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in username)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('_' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidEmail(string email)
    {
        if (email.Length > MaxEmailLength)
        {
            return false;
        }

        int atIndex = email.IndexOf('@');
        if (atIndex <= 0 || atIndex != email.LastIndexOf('@') || atIndex == email.Length - 1)
        {
            return false;
        }

        string localPart = email[..atIndex];
        string domainPart = email[(atIndex + 1)..];

        if (localPart.Length > MaxEmailLocalPartLength
            || localPart.StartsWith('.')
            || localPart.EndsWith('.')
            || localPart.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in localPart)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('.' or '_' or '-' or '+'))
            {
                return false;
            }
        }

        if (!domainPart.Contains('.') || domainPart.StartsWith('.') || domainPart.EndsWith('.'))
        {
            return false;
        }

        string[] labels = domainPart.Split('.');
        if (labels.Length < 2)
        {
            return false;
        }

        foreach (string label in labels)
        {
            if (label.Length is 0 or > 63 || label.StartsWith('-') || label.EndsWith('-'))
            {
                return false;
            }

            foreach (char c in label)
            {
                if (!char.IsLetterOrDigit(c) && c != '-')
                {
                    return false;
                }
            }
        }

        string tld = labels[^1];
        return tld.Length >= 2 && tld.All(char.IsLetter);
    }
}