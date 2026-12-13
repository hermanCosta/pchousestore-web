using PcHouseStore.Application.PartsToBuy;

namespace PcHouseStore.Api;

public static class PartsToBuyEndpoints
{
    public static IEndpointRouteBuilder MapPartsToBuyEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/parts-to-buy", ListAsync)
            .RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        IPartsToBuyQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var searchValues = context.Request.Query["search"];
        if (searchValues.Count > 1)
            return Results.Json(new
            {
                code = "validation_failed",
                message = "search must be supplied once."
            }, statusCode: 400);

        try
        {
            var result = await handler.HandleAsync(
                new PartsToBuyQuery(searchValues.Count == 0 ? null : searchValues[0]),
                cancellationToken);
            return Results.Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Json(new
            {
                code = "shop_session_required",
                message = "An authenticated ShopSession is required."
            }, statusCode: 401);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("PartsToBuyQuery").LogError(exception,
                "Parts to Buy query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "Parts to Buy could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: 500);
        }
    }
}
