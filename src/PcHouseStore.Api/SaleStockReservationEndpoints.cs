using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Sales.Stock;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class SaleStockReservationEndpoints
{
    public static IEndpointRouteBuilder MapSaleStockReservationEndpoints(this IEndpointRouteBuilder routes)
    {
        var sales = routes.MapGroup("/api/v1/sales/{saleId:long}/items/{saleItemId:long}")
            .RequireAuthorization("ShopApi");
        sales.MapPost("/reservations", ReserveAsync);
        sales.MapPost("/reservation-releases", ReleaseAsync);
        return routes;
    }

    private static async Task<IResult> ReserveAsync(
        long saleId,
        long saleItemId,
        ReserveSaleStockHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ISaleStockReservationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        try
        {
            var result = await handler.ReserveAsync(new ReserveSaleStockCommand(
                saleId, saleItemId, request.RequestedQuantity,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Ok(result);
        }
        catch (SaleStockReservationException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("SaleStockReservation").LogError(exception,
                "Sale stock reservation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The Sale stock reservation could not be created.");
        }
    }

    private static async Task<IResult> ReleaseAsync(
        long saleId,
        long saleItemId,
        ReleaseSaleStockHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ISaleStockReservationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        try
        {
            var result = await handler.ReleaseAsync(new ReleaseSaleStockCommand(
                saleId, saleItemId, request.Quantity,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Ok(result);
        }
        catch (SaleStockReservationException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("SaleStockReservationRelease").LogError(exception,
                "Sale stock reservation release failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The Sale stock reservation could not be released.");
        }
    }

    private static EmployeeCredentialChallenge? Credentials(string? employeeCode, string? employeePassword) =>
        employeeCode is null || employeePassword is null
            ? null
            : new EmployeeCredentialChallenge(employeeCode, employeePassword);

    private static IResult Error(HttpContext context, int statusCode, string code, string message)
    {
        var body = new Dictionary<string, object?> { ["code"] = code, ["message"] = message };
        if (statusCode == 500) body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }
}

public sealed record ReserveSaleStockHttpRequest(
    int RequestedQuantity,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ReleaseSaleStockHttpRequest(
    int Quantity,
    string? EmployeeCode,
    string? EmployeePassword);
