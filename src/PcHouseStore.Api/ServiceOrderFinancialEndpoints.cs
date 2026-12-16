using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.ServiceOrders.FinancialDetails;

namespace PcHouseStore.Api;

public static class ServiceOrderFinancialEndpoints
{
    public static IEndpointRouteBuilder MapServiceOrderFinancialEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet(
                "/api/v1/service-orders/{serviceOrderId:long}/financial-details",
                GetAsync)
            .RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> GetAsync(
        long serviceOrderId,
        IServiceOrderFinancialDetailsQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (serviceOrderId <= 0)
            return Results.Json(new { code = "invalid_request", message = "ServiceOrderId must be positive." }, statusCode: 400);

        try
        {
            var result = await handler.HandleAsync(serviceOrderId, cancellationToken);
            return result is null
                ? Results.NotFound(new { code = "service_order_not_found", message = "The ServiceOrder was not found in the active Shop." })
                : Results.Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Json(new { code = "shop_session_required", message = "An authenticated ShopSession is required." }, statusCode: 401);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderFinancialDetails").LogError(exception,
                "ServiceOrder financial details query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "ServiceOrder financial details could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: 500);
        }
    }
}
