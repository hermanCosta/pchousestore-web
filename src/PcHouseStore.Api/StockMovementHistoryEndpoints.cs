using PcHouseStore.Application.Stock.Reporting;

namespace PcHouseStore.Api;

public static class StockMovementHistoryEndpoints
{
    public static IEndpointRouteBuilder MapStockMovementHistoryEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/stock/movements", ListAsync)
            .RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        IStockMovementHistoryQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var query = context.Request.Query;
        if (!TryReadLong(query["productId"], out var productId) ||
            !TryReadInt(query["page"], 1, out var page) ||
            !TryReadInt(query["pageSize"], 50, out var pageSize) ||
            !TryReadDate(query["fromDate"], out var fromDate) ||
            !TryReadDate(query["toDate"], out var toDate))
        {
            return Results.Json(new
            {
                code = "validation_failed",
                message = "One or more stock movement filters are invalid."
            }, statusCode: StatusCodes.Status400BadRequest);
        }

        var kindValues = query["kind"];
        if (kindValues.Count > 1 || (kindValues.Count == 1 && kindValues[0]!.Length > 32))
            return Results.Json(new
            {
                code = "validation_failed",
                message = "kind must be supplied once and contain at most 32 characters."
            }, statusCode: StatusCodes.Status400BadRequest);

        try
        {
            var result = await handler.HandleAsync(new StockMovementHistoryQuery(
                productId,
                kindValues.Count == 0 ? null : kindValues[0],
                fromDate,
                toDate,
                page,
                pageSize), cancellationToken);
            return Results.Ok(result);
        }
        catch (ArgumentException exception)
        {
            return Results.Json(new
            {
                code = "validation_failed",
                message = exception.Message
            }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Json(new
            {
                code = "shop_session_required",
                message = "An authenticated ShopSession is required."
            }, statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockMovementHistory").LogError(exception,
                "Stock movement history query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "Stock movement history could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static bool TryReadLong(Microsoft.Extensions.Primitives.StringValues values, out long? value)
    {
        value = null;
        if (values.Count == 0) return true;
        if (values.Count != 1 || !long.TryParse(values[0], out var parsed)) return false;
        value = parsed;
        return true;
    }

    private static bool TryReadInt(Microsoft.Extensions.Primitives.StringValues values, int defaultValue, out int value)
    {
        value = defaultValue;
        return values.Count == 0 || (values.Count == 1 && int.TryParse(values[0], out value));
    }

    private static bool TryReadDate(Microsoft.Extensions.Primitives.StringValues values, out DateOnly? value)
    {
        value = null;
        if (values.Count == 0) return true;
        if (values.Count != 1 || !DateOnly.TryParseExact(values[0], "yyyy-MM-dd", out var parsed))
            return false;
        value = parsed;
        return true;
    }
}
