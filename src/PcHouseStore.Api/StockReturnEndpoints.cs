using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Returns;

namespace PcHouseStore.Api;

public static class StockReturnEndpoints
{
    public static IEndpointRouteBuilder MapStockReturnEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGroup("/api/v1/stock-returns").RequireAuthorization("ShopApi")
            .MapPost("/{stockReturnId:long}/lines/{lineId:long}/inspection", InspectLineAsync);
        return routes;
    }

    private static async Task<IResult> InspectLineAsync(
        long stockReturnId, long lineId, InspectStockReturnLineHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockReturnInspectionCommandHandler handler, HttpContext context,
        ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        if (request is null) return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(new InspectStockReturnLineCommand(
                stockReturnId, lineId, request.Disposition, credentials, key), cancellationToken);
            return Results.Ok(result);
        }
        catch (StockReturnInspectionException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockReturnInspection").LogError(exception,
                "Stock return line inspection failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The returned stock line could not be inspected.");
        }
    }

    private static IResult Error(HttpContext context, int statusCode, string code, string message)
    {
        var body = new Dictionary<string, object?> { ["code"] = code, ["message"] = message };
        if (statusCode == 500) body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }
}

public sealed record InspectStockReturnLineHttpRequest(
    string? Disposition, string? EmployeeCode, string? EmployeePassword);
