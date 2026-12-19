using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.Api;

public static class StockTransferDetailsEndpoints
{
    public static IEndpointRouteBuilder MapStockTransferDetailsEndpoints(this IEndpointRouteBuilder routes)
    {
        var transfers = routes.MapGroup("/api/v1/stock-transfers").RequireAuthorization("ShopApi");
        transfers.MapGet("/{stockTransferId:long}", GetAsync);
        return routes;
    }

    private static async Task<IResult> GetAsync(
        long stockTransferId,
        IStockTransferDetailsQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (stockTransferId <= 0)
            return Results.Json(new
            {
                code = "invalid_request",
                message = "A positive StockTransfer identifier is required."
            }, statusCode: StatusCodes.Status400BadRequest);

        try
        {
            var result = await handler.HandleAsync(stockTransferId, cancellationToken);
            return result is null
                ? Results.NotFound(new
                {
                    code = "stock_transfer_not_found",
                    message = "The StockTransfer was not found in the active Shop."
                })
                : Results.Ok(result);
        }
        catch (UnauthorizedAccessException exception)
        {
            return Results.Json(new
            {
                code = "shop_session_required",
                message = exception.Message
            }, statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferDetails")
                .LogError(exception, "StockTransfer details failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "The StockTransfer details could not be loaded.",
                traceId = context.TraceIdentifier
            }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}
