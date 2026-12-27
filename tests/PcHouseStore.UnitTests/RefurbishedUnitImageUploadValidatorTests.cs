using PcHouseStore.Application.Refurbished.Images;

namespace PcHouseStore.UnitTests;

public sealed class RefurbishedUnitImageUploadValidatorTests
{
    private readonly RefurbishedUnitImageUploadValidator _validator = new();

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/webp")]
    public void Validate_RecognizesSupportedImageSignatures(string contentType)
    {
        var content = contentType switch
        {
            "image/jpeg" => new byte[] { 0xFF, 0xD8, 0xFF, 0x00 },
            "image/png" => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
            "image/webp" => new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 },
            _ => throw new ArgumentOutOfRangeException(nameof(contentType))
        };

        var result = _validator.Validate(content);

        Assert.True(result.IsValid);
        Assert.Equal(contentType, result.DetectedContentType);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public void Validate_RejectsEmptyContent()
    {
        var result = _validator.Validate(ReadOnlyMemory<byte>.Empty);

        Assert.False(result.IsValid);
        Assert.Equal("empty_file", result.ErrorCode);
    }

    [Fact]
    public void Validate_RejectsContentAboveFiveMegabytes()
    {
        var content = new byte[RefurbishedUnitImageUploadValidator.MaximumUploadBytes + 1];

        var result = _validator.Validate(content);

        Assert.False(result.IsValid);
        Assert.Equal("file_too_large", result.ErrorCode);
    }

    [Fact]
    public void Validate_RejectsUnsupportedOrSpoofedContent()
    {
        var content = System.Text.Encoding.UTF8.GetBytes("this is not an image");

        var result = _validator.Validate(content);

        Assert.False(result.IsValid);
        Assert.Equal("unsupported_or_invalid_image", result.ErrorCode);
    }

    [Fact]
    public void Validate_DoesNotTrustDeclaredMimeTypeBecauseItIsNotAnInput()
    {
        var content = new byte[] { 0xFF, 0xD8, 0xFF, 0x00 };

        var result = _validator.Validate(content);

        Assert.Equal("image/jpeg", result.DetectedContentType);
    }
}
