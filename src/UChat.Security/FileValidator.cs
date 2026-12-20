using System.Security.Cryptography;

namespace UChat.Security;

public sealed class FileValidator : IFileValidator
{
    public const long MaxAvatarSizeBytes = 5L * 1024 * 1024;
    public const long MaxGeneralFileSizeBytes = 50L * 1024 * 1024;
    public const int MaxFileNameLength = 255;

    private static readonly Dictionary<string, string[]> AllowedAvatarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = [".jpg", ".jpeg"],
        ["image/png"] = [".png"],
        ["image/webp"] = [".webp"],
    };

    private static readonly Dictionary<string, string[]> KnownSignatureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = [".jpg", ".jpeg"],
        ["image/png"] = [".png"],
        ["image/webp"] = [".webp"],
        ["image/gif"] = [".gif"],
        ["application/pdf"] = [".pdf"],
        ["application/zip"] = [".zip"],
    };

    private static readonly HashSet<string> ValidatedExtensions = new(
        KnownSignatureExtensions.Values.SelectMany(exts => exts),
        StringComparer.OrdinalIgnoreCase);

    public FileValidationResult ValidateAvatar(
        Stream content,
        string fileName,
        string? declaredContentType = null,
        long? declaredLength = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!TrySanitizeFileName(fileName, out string sanitizedName, out string? nameError))
        {
            return FileValidationResult.Failure(nameError!);
        }

        if (!TryValidateSize(content, declaredLength, MaxAvatarSizeBytes, "Avatar", out string? sizeError))
        {
            return FileValidationResult.Failure(sizeError!);
        }

        (_, string? detectedType) = InspectHeader(content);
        if (detectedType is null || !AllowedAvatarExtensions.ContainsKey(detectedType))
        {
            return FileValidationResult.Failure("Unsupported or spoofed image signature. Allowed avatar formats: JPEG, PNG, WebP.");
        }

        string extension = Path.GetExtension(sanitizedName);
        if (!AllowedAvatarExtensions[detectedType].Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return FileValidationResult.Failure($"File extension '{extension}' does not match detected image type '{detectedType}'.");
        }

        if (!IsDeclaredContentTypeCompatible(declaredContentType, detectedType))
        {
            return FileValidationResult.Failure($"Declared content type '{declaredContentType}' does not match detected image type '{detectedType}'.");
        }

        return FileValidationResult.Success(detectedType, sanitizedName);
    }

    public FileValidationResult ValidateGeneralFile(
        Stream content,
        string fileName,
        string? declaredContentType = null,
        long? declaredLength = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!TrySanitizeFileName(fileName, out string sanitizedName, out string? nameError))
        {
            return FileValidationResult.Failure(nameError!);
        }

        if (!TryValidateSize(content, declaredLength, MaxGeneralFileSizeBytes, "File", out string? sizeError))
        {
            return FileValidationResult.Failure(sizeError!);
        }

        (bool isExecutable, string? detectedType) = InspectHeader(content);
        if (isExecutable)
        {
            return FileValidationResult.Failure("Executable file signatures are not allowed.");
        }

        string extension = Path.GetExtension(sanitizedName);
        string? normalizedDeclaredType = NormalizeContentType(declaredContentType);
        bool claimsKnownFormat = ValidatedExtensions.Contains(extension)
            || (normalizedDeclaredType is not null && KnownSignatureExtensions.ContainsKey(normalizedDeclaredType));

        if (claimsKnownFormat)
        {
            if (detectedType is null)
            {
                return FileValidationResult.Failure("Spoofed file signature detected.");
            }

            if (ValidatedExtensions.Contains(extension)
                && !KnownSignatureExtensions[detectedType].Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                return FileValidationResult.Failure($"File extension '{extension}' does not match detected file type '{detectedType}'.");
            }

            if (!IsDeclaredContentTypeCompatible(declaredContentType, detectedType))
            {
                return FileValidationResult.Failure($"Declared content type '{declaredContentType}' does not match detected file type '{detectedType}'.");
            }

            return FileValidationResult.Success(detectedType, sanitizedName);
        }

        return FileValidationResult.Success(detectedType ?? normalizedDeclaredType ?? "application/octet-stream", sanitizedName);
    }

    public bool TrySanitizeFileName(string? fileName, out string sanitizedFileName, out string? errorMessage)
    {
        sanitizedFileName = string.Empty;

        if (string.IsNullOrWhiteSpace(fileName))
        {
            errorMessage = "File name cannot be empty.";
            return false;
        }

        foreach (char c in fileName)
        {
            if (char.IsControl(c))
            {
                errorMessage = "File name contains disallowed control or header injection characters.";
                return false;
            }

            if (c is '"' or ';')
            {
                errorMessage = "File name contains disallowed header injection characters.";
                return false;
            }

            if (c is '/' or '\\' or ':')
            {
                errorMessage = "File name must not contain path separators or drive specifiers.";
                return false;
            }
        }

        string trimmed = fileName.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxFileNameLength)
        {
            errorMessage = $"File name length must be between 1 and {MaxFileNameLength} characters.";
            return false;
        }

        if (trimmed is "." or ".."
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains("%2e%2e", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "File name contains disallowed path traversal sequence.";
            return false;
        }

        if (trimmed.EndsWith('.'))
        {
            errorMessage = "File name must not end with a dot.";
            return false;
        }

        sanitizedFileName = trimmed;
        errorMessage = null;
        return true;
    }

    public string SanitizeFileName(string fileName)
    {
        if (!TrySanitizeFileName(fileName, out string sanitized, out string? error))
        {
            throw new ArgumentException(error, nameof(fileName));
        }

        return sanitized;
    }

    public string ComputeSha256(Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);

        long originalPosition = content.CanSeek ? content.Position : 0;
        try
        {
            byte[] hash = SHA256.HashData(content);
            return Convert.ToHexStringLower(hash);
        }
        finally
        {
            if (content.CanSeek)
            {
                content.Position = originalPosition;
            }
        }
    }

    public async Task<string> ComputeSha256Async(Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        long originalPosition = content.CanSeek ? content.Position : 0;
        try
        {
            byte[] hash = await SHA256.HashDataAsync(content, cancellationToken);
            return Convert.ToHexStringLower(hash);
        }
        finally
        {
            if (content.CanSeek)
            {
                content.Position = originalPosition;
            }
        }
    }

    private static bool TryValidateSize(
        Stream content,
        long? declaredLength,
        long maxBytes,
        string label,
        out string? errorMessage)
    {
        if (declaredLength.HasValue)
        {
            if (declaredLength.Value <= 0)
            {
                errorMessage = $"{label} cannot be empty.";
                return false;
            }

            if (declaredLength.Value > maxBytes)
            {
                errorMessage = $"{label} size exceeds maximum allowed limit of {maxBytes} bytes.";
                return false;
            }
        }

        if (content.CanSeek)
        {
            long remaining = content.Length - content.Position;
            if (remaining <= 0)
            {
                errorMessage = $"{label} cannot be empty.";
                return false;
            }

            if (remaining > maxBytes)
            {
                errorMessage = $"{label} size exceeds maximum allowed limit of {maxBytes} bytes.";
                return false;
            }
        }
        else if (!declaredLength.HasValue)
        {
            errorMessage = $"{label} size cannot be verified for a non-seekable stream without declared length.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    private static (bool IsExecutable, string? DetectedContentType) InspectHeader(Stream content)
    {
        long originalPosition = content.CanSeek ? content.Position : 0;
        try
        {
            Span<byte> buffer = stackalloc byte[12];
            int bytesRead = ReadHeaderBytes(content, buffer);
            ReadOnlySpan<byte> header = buffer[..bytesRead];

            if (HasExecutableSignature(header))
            {
                return (true, null);
            }

            return (false, DetectKnownMagicBytes(header));
        }
        finally
        {
            if (content.CanSeek)
            {
                content.Position = originalPosition;
            }
        }
    }

    private static bool HasExecutableSignature(ReadOnlySpan<byte> header)
    {
        // Windows PE (MZ)
        if (header.Length >= 2 && header[0] == 0x4D && header[1] == 0x5A)
        {
            return true;
        }

        // Linux ELF (\x7FELF)
        if (header.Length >= 4
            && header[0] == 0x7F
            && header[1] == 0x45
            && header[2] == 0x4C
            && header[3] == 0x46)
        {
            return true;
        }

        // macOS Mach-O
        if (header.Length >= 4
            && ((header[0] == 0xFE && header[1] == 0xED && header[2] == 0xFA && (header[3] is 0xCE or 0xCF))
                || ((header[0] is 0xCE or 0xCF) && header[1] == 0xFA && header[2] == 0xED && header[3] == 0xFE)))
        {
            return true;
        }

        return false;
    }

    private static string? DetectKnownMagicBytes(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (header.Length >= 8
            && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
            && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
        {
            return "image/png";
        }

        if (header.Length >= 12
            && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
            && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
        {
            return "image/webp";
        }

        if (header.Length >= 6
            && header[0] == 0x47 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x38
            && (header[4] is 0x37 or 0x39) && header[5] == 0x61)
        {
            return "image/gif";
        }

        if (header.Length >= 5
            && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46 && header[4] == 0x2D)
        {
            return "application/pdf";
        }

        if (header.Length >= 4
            && header[0] == 0x50 && header[1] == 0x4B
            && ((header[2] == 0x03 && header[3] == 0x04)
                || (header[2] == 0x05 && header[3] == 0x06)
                || (header[2] == 0x07 && header[3] == 0x08)))
        {
            return "application/zip";
        }

        return null;
    }

    private static int ReadHeaderBytes(Stream stream, Span<byte> buffer)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer[totalRead..]);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }

    private static bool IsDeclaredContentTypeCompatible(string? declaredContentType, string detectedType)
    {
        string? normalized = NormalizeContentType(declaredContentType);
        return normalized is null || string.Equals(normalized, detectedType, StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return null;
        }

        int separatorIndex = contentType.IndexOf(';');
        string mediaType = separatorIndex >= 0 ? contentType[..separatorIndex] : contentType;
        string trimmed = mediaType.Trim();
        return trimmed.Length == 0 ? null : trimmed.ToLowerInvariant();
    }
}