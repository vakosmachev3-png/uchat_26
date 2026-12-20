namespace UChat.Security;

public sealed record FileValidationResult(
    bool IsValid,
    string? ErrorMessage = null,
    string? DetectedContentType = null,
    string? SanitizedFileName = null)
{
    public static FileValidationResult Success(string? detectedContentType = null, string? sanitizedFileName = null) =>
        new(true, null, detectedContentType, sanitizedFileName);

    public static FileValidationResult Failure(string errorMessage) =>
        new(false, errorMessage);
}

public interface IFileValidator
{
    FileValidationResult ValidateAvatar(
        Stream content,
        string fileName,
        string? declaredContentType = null,
        long? declaredLength = null);

    FileValidationResult ValidateGeneralFile(
        Stream content,
        string fileName,
        string? declaredContentType = null,
        long? declaredLength = null);

    bool TrySanitizeFileName(string? fileName, out string sanitizedFileName, out string? errorMessage);

    string SanitizeFileName(string fileName);

    string ComputeSha256(Stream content);

    Task<string> ComputeSha256Async(Stream content, CancellationToken cancellationToken = default);
}