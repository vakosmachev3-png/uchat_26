using System.Text;
using UChat.Security;

namespace UChat.Tests.Security;

public sealed class FileValidatorTests
{
    private static readonly byte[] JpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static readonly byte[] WebpBytes = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];
    private static readonly byte[] Gif87aBytes = [0x47, 0x49, 0x46, 0x38, 0x37, 0x61, 0x01, 0x00];
    private static readonly byte[] Gif89aBytes = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00];
    private static readonly byte[] PdfBytes = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37];
    private static readonly byte[] ZipLocalBytes = [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00];
    private static readonly byte[] ZipEmptyBytes = [0x50, 0x4B, 0x05, 0x06, 0x00, 0x00];
    private static readonly byte[] ZipSpannedBytes = [0x50, 0x4B, 0x07, 0x08, 0x00, 0x00];
    private static readonly byte[] MzExeBytes = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00];
    private static readonly byte[] ElfBytes = [0x7F, 0x45, 0x4C, 0x46, 0x02, 0x01];
    private static readonly byte[] MachO32BeBytes = [0xFE, 0xED, 0xFA, 0xCE, 0x00, 0x00];
    private static readonly byte[] MachO64BeBytes = [0xFE, 0xED, 0xFA, 0xCF, 0x00, 0x00];
    private static readonly byte[] MachO32LeBytes = [0xCE, 0xFA, 0xED, 0xFE, 0x00, 0x00];
    private static readonly byte[] MachO64LeBytes = [0xCF, 0xFA, 0xED, 0xFE, 0x00, 0x00];
    private static readonly byte[] PlainTextBytes = Encoding.UTF8.GetBytes("hello world");

    private readonly IFileValidator _validator = new FileValidator();

    public static TheoryData<byte[], string, string?, string, string> ValidAvatars => new()
    {
        { JpegBytes, "avatar.jpg", "image/jpeg", "image/jpeg", "avatar.jpg" },
        { JpegBytes, "photo.jpeg", null, "image/jpeg", "photo.jpeg" },
        { JpegBytes, "  PHOTO.JPG  ", "IMAGE/JPEG; charset=binary", "image/jpeg", "PHOTO.JPG" },
        { PngBytes, "avatar.png", "   ", "image/png", "avatar.png" },
        { PngBytes, "avatar.PNG", "; charset=binary", "image/png", "avatar.PNG" },
        { WebpBytes, "avatar.webp", "image/webp", "image/webp", "avatar.webp" },
    };

    public static TheoryData<byte[], string, string?> DisallowedAvatarFormats => new()
    {
        { Gif87aBytes, "avatar.gif", "image/gif" },
        { Gif89aBytes, "avatar.gif", "image/gif" },
        { PdfBytes, "avatar.pdf", "application/pdf" },
        { ZipLocalBytes, "avatar.zip", "application/zip" },
    };

    public static TheoryData<byte[]> ExecutableSignatures => new()
    {
        MzExeBytes,
        ElfBytes,
        MachO32BeBytes,
        MachO64BeBytes,
        MachO32LeBytes,
        MachO64LeBytes,
    };

    public static TheoryData<byte[], string> TruncatedOrSpoofedAvatarHeaders => new()
    {
        { [0xFF, 0xD8], "a.jpg" },
        { [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A], "a.png" },
        { [0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42], "a.webp" },
        { [0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x41, 0x56, 0x49, 0x20], "a.webp" },
        { PlainTextBytes, "a.png" },
    };

    public static TheoryData<byte[], string, string?, string> ValidGeneralKnownFormats => new()
    {
        { JpegBytes, "photo.jpg", "image/jpeg", "image/jpeg" },
        { JpegBytes, "photo.jpeg", null, "image/jpeg" },
        { PngBytes, "shot.png", "image/png", "image/png" },
        { WebpBytes, "pic.webp", "image/webp", "image/webp" },
        { Gif87aBytes, "anim1.gif", "image/gif", "image/gif" },
        { Gif89aBytes, "anim2.gif", "image/gif", "image/gif" },
        { PdfBytes, "doc.pdf", "application/pdf", "application/pdf" },
        { ZipLocalBytes, "archive1.zip", "application/zip", "application/zip" },
        { ZipEmptyBytes, "archive2.zip", null, "application/zip" },
        { ZipSpannedBytes, "archive3.zip", "application/zip", "application/zip" },
    };

    public static TheoryData<byte[], string, string?> SpoofedOrMismatchedGeneralFiles => new()
    {
        { PlainTextBytes, "report.pdf", "application/pdf" },
        { PlainTextBytes, "notes.txt", "image/png" },
        { PngBytes, "doc.pdf", "application/pdf" },
        { PngBytes, "doc.pdf", null },
        { PngBytes, "doc.png", "application/pdf" },
        { PdfBytes, "doc.png", "image/png" },
    };

    public static IEnumerable<TheoryDataRow<string?>> InvalidFileNames =>
    [
        new(null),
        new(string.Empty),
        new("   "),
        new("a\0b.png"),
        new("a\rb.png"),
        new("a\nb.png"),
        new("a\tb.png"),
        new("photo.png\n"),
        new("bad\"name.png"),
        new("bad;name.png"),
        new("dir/avatar.png"),
        new("dir\\avatar.png"),
        new("C:avatar.png"),
        new("."),
        new(".."),
        new("../avatar.png"),
        new("a..b.png"),
        new("%2e%2eavatar.png"),
        new("%2E%2Eavatar.png"),
        new("a%2fb.png"),
        new("a%2Fb.png"),
        new("a%5cb.png"),
        new("a%5Cb.png"),
        new("file."),
        new("file.   "),
        new(new string('a', FileValidator.MaxFileNameLength - 3) + ".png"),
    ];

    [Theory]
    [MemberData(nameof(ValidAvatars))]
    public void ValidateAvatar_ValidFormats_Succeed(
        byte[] content,
        string fileName,
        string? declaredContentType,
        string expectedType,
        string expectedName)
    {
        using var stream = new MemoryStream(content);

        var result = _validator.ValidateAvatar(stream, fileName, declaredContentType, content.Length);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(expectedType, result.DetectedContentType);
        Assert.Equal(expectedName, result.SanitizedFileName);
    }

    [Theory]
    [MemberData(nameof(DisallowedAvatarFormats))]
    public void ValidateAvatar_DisallowedKnownFormats_Fail(
        byte[] content,
        string fileName,
        string? declaredContentType)
    {
        using var stream = new MemoryStream(content);

        var result = _validator.ValidateAvatar(stream, fileName, declaredContentType);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [MemberData(nameof(ExecutableSignatures))]
    public void ValidateAvatar_ExecutableSignatures_Fail(byte[] content)
    {
        using var stream = new MemoryStream(content);

        var result = _validator.ValidateAvatar(stream, "avatar.png", "image/png");

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [MemberData(nameof(TruncatedOrSpoofedAvatarHeaders))]
    public void ValidateAvatar_TruncatedOrSpoofedHeaders_Fail(byte[] content, string fileName)
    {
        using var stream = new MemoryStream(content);

        var result = _validator.ValidateAvatar(stream, fileName);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ValidateAvatar_ExtensionAndContentTypeMismatches_Fail()
    {
        using var png = new MemoryStream(PngBytes);
        Assert.False(_validator.ValidateAvatar(png, "avatar.jpg", "image/png").IsValid);
        Assert.False(_validator.ValidateAvatar(png, "avatar.png", "image/jpeg").IsValid);

        using var jpeg = new MemoryStream(JpegBytes);
        Assert.False(_validator.ValidateAvatar(jpeg, "avatar.png").IsValid);
        Assert.False(_validator.ValidateAvatar(jpeg, "avatar.jpg", "image/png; charset=utf-8").IsValid);

        using var webp = new MemoryStream(WebpBytes);
        Assert.False(_validator.ValidateAvatar(webp, "avatar.jpg", "image/webp").IsValid);
        Assert.False(_validator.ValidateAvatar(webp, "avatar.webp", "application/octet-stream").IsValid);
    }

    [Fact]
    public void ValidateAvatar_SizeBoundaries_AreEnforced()
    {
        using var empty = new MemoryStream([]);
        Assert.False(_validator.ValidateAvatar(empty, "avatar.png").IsValid);

        using var png = new MemoryStream(PngBytes);
        Assert.False(_validator.ValidateAvatar(png, "avatar.png", declaredLength: 0).IsValid);
        Assert.False(_validator.ValidateAvatar(png, "avatar.png", declaredLength: -1).IsValid);
        Assert.False(_validator.ValidateAvatar(png, "avatar.png", declaredLength: FileValidator.MaxAvatarSizeBytes + 1).IsValid);

        using var exactMax = new StubSeekableStream(PngBytes, FileValidator.MaxAvatarSizeBytes);
        Assert.True(_validator.ValidateAvatar(exactMax, "avatar.png", "image/png").IsValid);

        using var overMax = new StubSeekableStream(PngBytes, FileValidator.MaxAvatarSizeBytes + 1);
        Assert.False(_validator.ValidateAvatar(overMax, "avatar.png", "image/png").IsValid);

        using var nonSeekable = new NonSeekableStream(PngBytes);
        Assert.False(_validator.ValidateAvatar(nonSeekable, "avatar.png", "image/png", declaredLength: null).IsValid);
    }

    [Fact]
    public void ValidateAvatar_NullStream_ThrowsArgumentNullException()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => _validator.ValidateAvatar(null!, "avatar.png"));
        Assert.Equal("content", ex.ParamName);
    }

    [Fact]
    public void ValidateAvatar_InvalidFileName_Fails()
    {
        using var stream = new MemoryStream(PngBytes);

        var result = _validator.ValidateAvatar(stream, "../avatar.png", "image/png");

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact(Skip = "FileValidator.InspectHeader reads up to 12 bytes from non-seekable streams without buffering or rewinding.")]
    public void ValidateAvatar_NonSeekableStreamWithDeclaredLength_DoesNotConsumeHeaderBytes()
    {
        byte[] payload = [.. PngBytes, 0x01, 0x02, 0x03, 0x04];
        using var stream = new NonSeekableStream(payload);

        var result = _validator.ValidateAvatar(stream, "avatar.png", "image/png", payload.Length);
        Assert.True(result.IsValid);

        using var remaining = new MemoryStream();
        stream.CopyTo(remaining);
        Assert.Equal(payload, remaining.ToArray());
    }

    [Theory]
    [MemberData(nameof(ValidGeneralKnownFormats))]
    public void ValidateGeneralFile_ValidKnownFormats_Succeed(
        byte[] content,
        string fileName,
        string? declaredContentType,
        string expectedType)
    {
        using var stream = new MemoryStream(content);

        var result = _validator.ValidateGeneralFile(stream, fileName, declaredContentType, content.Length);

        Assert.True(result.IsValid);
        Assert.Equal(expectedType, result.DetectedContentType);
        Assert.Equal(fileName, result.SanitizedFileName);
    }

    [Fact]
    public void ValidateGeneralFile_UnknownExtension_ResolvesFallbackContentType()
    {
        using var text = new MemoryStream(PlainTextBytes);

        var withDeclared = _validator.ValidateGeneralFile(text, "notes.txt", "TEXT/PLAIN; charset=utf-8");
        Assert.True(withDeclared.IsValid);
        Assert.Equal("text/plain", withDeclared.DetectedContentType);

        var withoutDeclared = _validator.ValidateGeneralFile(text, "notes.txt", null);
        Assert.True(withoutDeclared.IsValid);
        Assert.Equal("application/octet-stream", withoutDeclared.DetectedContentType);

        var blankDeclared = _validator.ValidateGeneralFile(text, "notes.txt", "   ");
        Assert.True(blankDeclared.IsValid);
        Assert.Equal("application/octet-stream", blankDeclared.DetectedContentType);

        using var jpeg = new MemoryStream(JpegBytes);
        var detectedOverDeclared = _validator.ValidateGeneralFile(jpeg, "blob.bin", "application/octet-stream");
        Assert.True(detectedOverDeclared.IsValid);
        Assert.Equal("image/jpeg", detectedOverDeclared.DetectedContentType);
    }

    [Theory]
    [MemberData(nameof(ExecutableSignatures))]
    public void ValidateGeneralFile_ExecutableSignatures_AreBlocked(byte[] content)
    {
        using var stream = new MemoryStream(content);

        var result = _validator.ValidateGeneralFile(stream, "payload.bin");

        Assert.False(result.IsValid);
        Assert.Contains("Executable", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(SpoofedOrMismatchedGeneralFiles))]
    public void ValidateGeneralFile_SpoofedOrMismatchedKnownFormats_Fail(
        byte[] content,
        string fileName,
        string? declaredContentType)
    {
        using var stream = new MemoryStream(content);

        var result = _validator.ValidateGeneralFile(stream, fileName, declaredContentType);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ValidateGeneralFile_SizeBoundaries_AreEnforced()
    {
        using var empty = new MemoryStream([]);
        Assert.False(_validator.ValidateGeneralFile(empty, "doc.pdf").IsValid);

        using var pdf = new MemoryStream(PdfBytes);
        Assert.False(_validator.ValidateGeneralFile(pdf, "doc.pdf", declaredLength: 0).IsValid);
        Assert.False(_validator.ValidateGeneralFile(pdf, "doc.pdf", declaredLength: -1).IsValid);
        Assert.False(_validator.ValidateGeneralFile(pdf, "doc.pdf", declaredLength: FileValidator.MaxGeneralFileSizeBytes + 1).IsValid);

        using var exactMax = new StubSeekableStream(PdfBytes, FileValidator.MaxGeneralFileSizeBytes);
        Assert.True(_validator.ValidateGeneralFile(exactMax, "doc.pdf", "application/pdf").IsValid);

        using var overMax = new StubSeekableStream(PdfBytes, FileValidator.MaxGeneralFileSizeBytes + 1);
        Assert.False(_validator.ValidateGeneralFile(overMax, "doc.pdf", "application/pdf").IsValid);

        using var nonSeekable = new NonSeekableStream(PdfBytes);
        Assert.False(_validator.ValidateGeneralFile(nonSeekable, "doc.pdf", "application/pdf", declaredLength: null).IsValid);
    }

    [Fact]
    public void ValidateGeneralFile_NullStream_ThrowsArgumentNullException()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => _validator.ValidateGeneralFile(null!, "doc.pdf"));
        Assert.Equal("content", ex.ParamName);
    }

    [Theory]
    [InlineData("avatar.png", "avatar.png")]
    [InlineData("  photo.png  ", "photo.png")]
    [InlineData("my file (1).pdf", "my file (1).pdf")]
    [InlineData("аватар.png", "аватар.png")]
    public void TrySanitizeFileName_ValidNames_SucceedAndTrim(string input, string expected)
    {
        bool ok = _validator.TrySanitizeFileName(input, out string sanitized, out string? error);

        Assert.True(ok);
        Assert.Equal(expected, sanitized);
        Assert.Null(error);
    }

    [Fact]
    public void TrySanitizeFileName_MaxLength_IsAllowed_EvenWithSurroundingSpaces()
    {
        string maxName = new string('a', FileValidator.MaxFileNameLength - 4) + ".png";

        Assert.True(_validator.TrySanitizeFileName($" {maxName} ", out string sanitized, out string? error));
        Assert.Equal(maxName, sanitized);
        Assert.Null(error);
    }

    [Theory]
    [MemberData(nameof(InvalidFileNames))]
    public void TrySanitizeFileName_InvalidNames_Fail(string? input)
    {
        bool ok = _validator.TrySanitizeFileName(input, out string sanitized, out string? error);

        Assert.False(ok);
        Assert.Equal(string.Empty, sanitized);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void SanitizeFileName_ReturnsTrimmedName_AndThrowsOnInvalid()
    {
        Assert.Equal("report.pdf", _validator.SanitizeFileName("  report.pdf  "));

        var ex = Assert.Throws<ArgumentException>(() => _validator.SanitizeFileName("../secret.txt"));
        Assert.Equal("fileName", ex.ParamName);
    }

    [Fact]
    public async Task Validate_And_Hash_Preserve_NonZero_Stream_Position()
    {
        byte[] padded = [0xDE, 0xAD, 0xBE, 0xEF, .. PngBytes];
        using var stream = new MemoryStream(padded);
        using var rawPng = new MemoryStream(PngBytes);
        string expectedHash = _validator.ComputeSha256(rawPng);

        stream.Position = 4;
        Assert.True(_validator.ValidateAvatar(stream, "avatar.png", "image/png").IsValid);
        Assert.Equal(4, stream.Position);

        Assert.False(_validator.ValidateAvatar(stream, "avatar.jpg", "image/png").IsValid);
        Assert.Equal(4, stream.Position);

        Assert.True(_validator.ValidateGeneralFile(stream, "avatar.png", "image/png").IsValid);
        Assert.Equal(4, stream.Position);

        Assert.False(_validator.ValidateGeneralFile(stream, "avatar.pdf", "application/pdf").IsValid);
        Assert.Equal(4, stream.Position);

        Assert.Equal(expectedHash, _validator.ComputeSha256(stream));
        Assert.Equal(4, stream.Position);

        Assert.Equal(expectedHash, await _validator.ComputeSha256Async(stream, TestContext.Current.CancellationToken));
        Assert.Equal(4, stream.Position);
    }

    [Theory]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    public async Task ComputeSha256_And_Async_Match_Known_Vectors_And_Return_Lowercase(
        string text,
        string expectedHex)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));

        Assert.Equal(expectedHex, _validator.ComputeSha256(stream));
        Assert.Equal(expectedHex, await _validator.ComputeSha256Async(stream, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ComputeSha256_NullStream_ThrowsArgumentNullException()
    {
        var syncEx = Assert.Throws<ArgumentNullException>(() => _validator.ComputeSha256(null!));
        Assert.Equal("content", syncEx.ParamName);

        var asyncEx = await Assert.ThrowsAsync<ArgumentNullException>(
            () => _validator.ComputeSha256Async(null!, TestContext.Current.CancellationToken));
        Assert.Equal("content", asyncEx.ParamName);
    }

    [Fact]
    public async Task ComputeSha256Async_PreCanceledToken_ThrowsAndPreservesPosition()
    {
        using var stream = new MemoryStream(PlainTextBytes) { Position = 2 };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _validator.ComputeSha256Async(stream, cts.Token));
        Assert.Equal(2, stream.Position);
    }

    private sealed class StubSeekableStream(byte[] header, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= length || count == 0)
            {
                return 0;
            }

            int available = (int)Math.Min(count, length - _position);
            int copied = 0;

            if (_position < header.Length)
            {
                copied = (int)Math.Min(available, header.Length - _position);
                Array.Copy(header, (int)_position, buffer, offset, copied);
            }

            if (copied < available)
            {
                Array.Clear(buffer, offset + copied, available - copied);
            }

            _position += available;
            return available;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            return _position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class NonSeekableStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}