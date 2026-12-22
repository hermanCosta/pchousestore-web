using PcHouseStore.Application.ServiceOrders.Parts;

namespace PcHouseStore.Api;

public static class ServicePartRequirementDetailsEndpoints
{
    public static IEndpointRouteBuilder MapServicePartRequirementDetailsEndpoints(
        this IEndpointRouteBuilder routes)
    {
        routes.MapGet(
                "/api/v1/service-orders/{serviceOrderId:long}/parts",
                GetAsync)
            .RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> GetAsync(
        long serviceOrderId,
        IServicePartRequirementDetailsQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (serviceOrderId <= 0)
        {
            return Results.Json(new
            {
                code = "invalid_request",
                message = "ServiceOrderId must be positive."
            }, statusCode: 400);
        }

        try
        {
            var result = await handler.HandleAsync(serviceOrderId, cancellationToken);
            return result is null
                ? Results.NotFound(new
                {
                    code = "service_order_not_found",
                    message = "The ServiceOrder was not found in the active Shop."
                })
                : Results.Ok(result);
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
            loggerFactory.CreateLogger("ServicePartRequirementDetails")
                .LogError(exception,
                    "ServiceOrder part requirements query failed. TraceId: {TraceId}",
                    context.TraceIdentifier);

            return Results.Json(new
            {
                code = "internal_error",
                message = "ServiceOrder part requirements could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: 500);
        }
    }
}
