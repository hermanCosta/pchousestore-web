using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using PcHouseStore.Application.Refurbished.Images;

namespace PcHouseStore.Api;

public static class RefurbishedUnitImageUploadLimits
{
    public static long MaximumRequestBytes =>
        RefurbishedUnitImageUploadValidator.MaximumUploadBytes + 64 * 1024;

    public static void ConfigureMultipartRequest(HttpContext context)
    {
        var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false })
            sizeFeature.MaxRequestBodySize = MaximumRequestBytes;

        context.Features.Set<IFormFeature>(new FormFeature(context.Request, new FormOptions
        {
            MultipartBodyLengthLimit = MaximumRequestBytes,
            MultipartBoundaryLengthLimit = 128,
            MultipartHeadersCountLimit = 8,
            MultipartHeadersLengthLimit = 16 * 1024,
            ValueCountLimit = 2,
            KeyLengthLimit = 64,
            ValueLengthLimit = 256,
            MemoryBufferThreshold = 64 * 1024
        }));
    }

    public static string GetConcurrencyPartitionKey(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    public static ConcurrencyLimiter CreateConcurrencyLimiter() =>
        new(new ConcurrencyLimiterOptions
        {
            PermitLimit = 2,
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });
}
