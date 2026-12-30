using System.Security.Cryptography;
using PcHouseStore.Application.Refurbished.Images;
using SkiaSharp;

namespace PcHouseStore.Infrastructure.Media;

public sealed class RefurbishedUnitImageProcessor(
    IRefurbishedUnitImageUploadValidator uploadValidator) : IRefurbishedUnitImageProcessor
{
    public const int MaximumPixels = 20_000_000;
    public const int MaximumDimension = 8_000;
    public const int MaximumDisplayDimension = 2_560;
    private const int MaximumProcessedBytes = RefurbishedUnitImageUploadValidator.MaximumUploadBytes;

    private static readonly int[] WebpQualities = [82, 75, 68, 60];

    public RefurbishedUnitImageProcessingResult Process(ReadOnlyMemory<byte> originalContent)
    {
        var validation = uploadValidator.Validate(originalContent);
        if (!validation.IsValid || validation.DetectedContentType is null)
            return Invalid(validation.ErrorCode ?? "invalid_image", validation.ErrorMessage ?? "The image is invalid.");

        try
        {
            using var encodedData = SKData.CreateCopy(originalContent.Span);
            using var codec = SKCodec.Create(encodedData);
            if (codec is null)
                return Invalid("image_decode_failed", "The uploaded file is not a decodable image.");

            var width = codec.Info.Width;
            var height = codec.Info.Height;
            if (width <= 0 || height <= 0 ||
                width > MaximumDimension || height > MaximumDimension ||
                (long)width * height > MaximumPixels)
            {
                return Invalid(
                    "image_dimensions_exceeded",
                    "Images must not exceed 8,000 pixels on either side or 20 megapixels.");
            }

            using var bitmap = SKBitmap.Decode(encodedData);
            if (bitmap is null || bitmap.Width != width || bitmap.Height != height)
                return Invalid("image_decode_failed", "The uploaded file could not be decoded safely.");

            var scale = Math.Min(1d, (double)MaximumDisplayDimension / Math.Max(width, height));
            var processedWidth = Math.Max(1, (int)Math.Round(width * scale));
            var processedHeight = Math.Max(1, (int)Math.Round(height * scale));

            using var surface = SKSurface.Create(new SKImageInfo(
                processedWidth, processedHeight, bitmap.ColorType, bitmap.AlphaType));
            if (surface is null)
                return Invalid("image_processing_failed", "The display image could not be allocated.");

            surface.Canvas.Clear(SKColors.Transparent);
            using var sourceImage = SKImage.FromBitmap(bitmap);
            surface.Canvas.DrawImage(
                sourceImage,
                new SKRect(0, 0, processedWidth, processedHeight),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            surface.Canvas.Flush();

            using var image = surface.Snapshot();
            foreach (var quality in WebpQualities)
            {
                using var processedData = image.Encode(SKEncodedImageFormat.Webp, quality);
                if (processedData is null || processedData.Size <= 0)
                    continue;

                if (processedData.Size > MaximumProcessedBytes)
                    continue;

                var originalBytes = originalContent.ToArray();
                var processedBytes = processedData.ToArray();

                return new RefurbishedUnitImageProcessingResult(
                    true,
                    originalBytes,
                    validation.DetectedContentType,
                    processedBytes,
                    "image/webp",
                    processedWidth,
                    processedHeight,
                    SHA256.HashData(originalBytes),
                    SHA256.HashData(processedBytes),
                    null,
                    null);
            }

            return Invalid(
                "processed_image_too_large",
                "The processed image exceeds the 5 MB storage limit.");
        }
        catch (Exception exception) when (
            exception is not OutOfMemoryException &&
            exception is not StackOverflowException &&
            exception is not AccessViolationException)
        {
            return Invalid("image_decode_failed", "The uploaded file is not a supported, decodable image.");
        }
    }

    private static RefurbishedUnitImageProcessingResult Invalid(string code, string message) =>
        new(false, null, null, null, null, null, null, null, null, code, message);
}
