using PcHouseStore.Application.Refurbished.Images;
using SkiaSharp;
using PcHouseStore.Infrastructure.Media;

namespace PcHouseStore.UnitTests;

public sealed class RefurbishedUnitImageProcessorTests
{
    private readonly RefurbishedUnitImageProcessor _processor =
        new(new RefurbishedUnitImageUploadValidator());

    [Fact]
    public void Process_WhenImageIsDecodable_PreservesOriginalAndCreatesWebpDerivative()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1, 1));
        bitmap.SetPixel(0, 0, SKColors.Red);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        var original = encoded.ToArray();

        var result = _processor.Process(original);

        Assert.True(result.IsValid);
        Assert.Equal(original, result.OriginalContent);
        Assert.Equal("image/png", result.OriginalContentType);
        Assert.Equal("image/webp", result.ProcessedContentType);
        Assert.NotNull(result.ProcessedContent);
        Assert.NotEmpty(result.ProcessedContent);
        Assert.Equal(1, result.Width);
        Assert.Equal(1, result.Height);
        Assert.Equal(32, result.OriginalSha256?.Length);
        Assert.Equal(32, result.ProcessedSha256?.Length);
    }

    [Fact]
    public void Process_WhenSignatureIsValidButPayloadIsCorrupt_ReturnsDecodeFailure()
    {
        var corruptPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

        var result = _processor.Process(corruptPng);

        Assert.False(result.IsValid);
        Assert.Equal("image_decode_failed", result.ErrorCode);
        Assert.Null(result.OriginalContent);
        Assert.Null(result.ProcessedContent);
    }

    [Fact]
    public void Process_WhenSignatureIsUnsupported_ReturnsValidationFailure()
    {
        var result = _processor.Process(new byte[] { 1, 2, 3 });

        Assert.False(result.IsValid);
        Assert.Equal("unsupported_or_invalid_image", result.ErrorCode);
    }
}
