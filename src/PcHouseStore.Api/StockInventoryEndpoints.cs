using PcHouseStore.Application.Stock.Reporting;

namespace PcHouseStore.Api;

public static class StockInventoryEndpoints
{
    public static IEndpointRouteBuilder MapStockInventoryEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/v1/stock").RequireAuthorization("ShopApi");
        group.MapGet("/inventory-balances", ListInventoryBalancesAsync);
        return routes;
    }

    private static async Task<IResult> ListInventoryBalancesAsync(
        HttpContext context,
        IStockInventoryBalancesQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var searchValues = context.Request.Query["search"];
        if (searchValues.Count > 1)
            return Results.Json(new
            {
                code = "validation_failed",
                message = "search must be supplied once."
            }, statusCode: StatusCodes.Status400BadRequest);

        var search = searchValues.Count == 0 ? null : searchValues[0];
        if (search is { Length: > 100 })
            return Results.Json(new
            {
                code = "validation_failed",
                message = "search cannot exceed 100 characters."
            }, statusCode: StatusCodes.Status400BadRequest);

        try
        {
            return Results.Ok(await handler.HandleAsync(
                new StockInventoryBalancesQuery(search), cancellationToken));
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
            loggerFactory.CreateLogger("StockInventoryBalances").LogError(exception,
                "Stock inventory balances query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "Stock inventory balances could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}
