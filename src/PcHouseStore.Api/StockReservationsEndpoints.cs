using PcHouseStore.Application.Stock.Reporting;

namespace PcHouseStore.Api;

public static class StockReservationsEndpoints
{
    public static IEndpointRouteBuilder MapStockReservationsEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/stock/reservations", ListAsync)
            .RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        IStockReservationsQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await handler.HandleAsync(cancellationToken));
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
            loggerFactory.CreateLogger("StockReservations").LogError(exception,
                "Stock reservations query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "Stock reservations could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}
