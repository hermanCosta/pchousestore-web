namespace PcHouseStore.Application.Refurbished.Images;

public sealed record RefurbishedUnitImageUploadValidationResult(
    bool IsValid,
    string? DetectedContentType,
    string? ErrorCode,
    string? ErrorMessage);

public interface IRefurbishedUnitImageUploadValidator
{
    RefurbishedUnitImageUploadValidationResult Validate(ReadOnlyMemory<byte> content);
}

public sealed class RefurbishedUnitImageUploadValidator : IRefurbishedUnitImageUploadValidator
{
    public const int MaximumUploadBytes = 5 * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public RefurbishedUnitImageUploadValidationResult Validate(ReadOnlyMemory<byte> content)
    {
        if (content.IsEmpty)
            return Invalid("empty_file", "The image file cannot be empty.");

        if (content.Length > MaximumUploadBytes)
            return Invalid("file_too_large", "The image file must not exceed 5 MB.");

        var bytes = content.Span;
        if (HasPngSignature(bytes))
            return Valid("image/png");

        if (HasJpegSignature(bytes))
            return Valid("image/jpeg");

        if (HasWebpSignature(bytes))
            return Valid("image/webp");

        return Invalid("unsupported_or_invalid_image", "Only valid JPEG, PNG and WebP image signatures are accepted.");
    }

    private static bool HasPngSignature(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= PngSignature.Length && bytes[..PngSignature.Length].SequenceEqual(PngSignature);

    private static bool HasJpegSignature(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool HasWebpSignature(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 12 &&
        bytes[..4].SequenceEqual("RIFF"u8) &&
        bytes[8..12].SequenceEqual("WEBP"u8);

    private static RefurbishedUnitImageUploadValidationResult Valid(string contentType) =>
        new(true, contentType, null, null);

    private static RefurbishedUnitImageUploadValidationResult Invalid(string code, string message) =>
        new(false, null, code, message);
}
