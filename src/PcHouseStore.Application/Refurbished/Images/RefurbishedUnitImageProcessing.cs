namespace PcHouseStore.Application.Refurbished.Images;

public sealed record RefurbishedUnitImageProcessingResult(
    bool IsValid,
    byte[]? OriginalContent,
    string? OriginalContentType,
    byte[]? ProcessedContent,
    string? ProcessedContentType,
    int? Width,
    int? Height,
    byte[]? OriginalSha256,
    byte[]? ProcessedSha256,
    string? ErrorCode,
    string? ErrorMessage);

public interface IRefurbishedUnitImageProcessor
{
    RefurbishedUnitImageProcessingResult Process(ReadOnlyMemory<byte> originalContent);
}
