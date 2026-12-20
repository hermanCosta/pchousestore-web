using PcHouseStore.Application.ServiceOrders.Details;
using PcHouseStore.Application.ServiceOrders.History;

namespace PcHouseStore.Api;

public static class ServiceOrderDetailsEndpoints
{
    public static IEndpointRouteBuilder MapServiceOrderDetailsEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/service-orders/{serviceOrderId:long}", GetAsync)
            .RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> GetAsync(long serviceOrderId, string? historyCursor,
        IServiceOrderDetailQueryHandler handler, HttpContext context, ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (serviceOrderId <= 0)
            return Results.Json(new { code = "invalid_request", message = "ServiceOrderId must be positive." }, statusCode: 400);

        try
        {
            var result = await handler.HandleAsync(serviceOrderId, historyCursor, cancellationToken);
            return result is null
                ? Results.NotFound(new { code = "service_order_not_found", message = "The ServiceOrder was not found in the active Shop." })
                : Results.Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Json(new { code = "shop_session_required", message = "An authenticated ShopSession is required." }, statusCode: 401);
        }
        catch (InvalidServiceOrderHistoryCursorException)
        {
            return Results.Json(new { code = "invalid_history_cursor", message = "The History cursor is invalid or incompatible with this ServiceOrder." }, statusCode: 400);
        }
        catch (ServiceOrderHistoryValidationException exception)
        {
            return Results.Json(new
            {
                code = "validation_failed",
                message = "The ServiceOrder detail request is invalid.",
                errors = exception.Errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message })
            }, statusCode: 400);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderDetails").LogError(exception,
                "ServiceOrder detail query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "ServiceOrder details could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: 500);
        }
    }
}
