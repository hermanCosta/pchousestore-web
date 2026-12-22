using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Returns;

namespace PcHouseStore.Api;

public static class StockReturnEndpoints
{
    public static IEndpointRouteBuilder MapStockReturnEndpoints(this IEndpointRouteBuilder routes)
    {
        var returns = routes.MapGroup("/api/v1/stock-returns").RequireAuthorization("ShopApi");
        returns.MapGet("", ListForSourceAsync);
        returns.MapGet("/{stockReturnId:long}", GetDetailsAsync);
        returns.MapPost("", CreateAsync);
        returns.MapPost("/{stockReturnId:long}/lines/{lineId:long}/inspection", InspectLineAsync);
        return routes;
    }

    private static async Task<IResult> ListForSourceAsync(
        long? saleId,
        long? serviceOrderId,
        IStockReturnDetailsQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await handler.ListForSourceAsync(saleId, serviceOrderId, cancellationToken));
        }
        catch (StockReturnDetailsException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockReturnDetails").LogError(exception,
                "StockReturn list query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockReturn list could not be loaded.");
        }
    }

    private static async Task<IResult> GetDetailsAsync(
        long stockReturnId,
        IStockReturnDetailsQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await handler.HandleAsync(stockReturnId, cancellationToken));
        }
        catch (StockReturnDetailsException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockReturnDetails").LogError(exception,
                "StockReturn details query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockReturn details could not be loaded.");
        }
    }

    private static async Task<IResult> CreateAsync(
        CreateStockReturnHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockReturnCreationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null) return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        try
        {
            var result = await handler.HandleAsync(new CreateStockReturnCommand(
                request.SaleId, request.ServiceOrderId, request.RefundPaymentTransactionId,
                request.Lines?.Select(line => new StockReturnLineSelection(line.SourceItemId, line.Quantity)).ToArray(),
                request.Notes, Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Json(result, statusCode: StatusCodes.Status201Created);
        }
        catch (StockReturnCreationException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockReturnCreation").LogError(exception,
                "StockReturn creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockReturn could not be registered.");
        }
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

        try
        {
            var result = await handler.HandleAsync(new InspectStockReturnLineCommand(
                stockReturnId, lineId, request.Disposition, Credentials(request.EmployeeCode, request.EmployeePassword), key, request.RestockQuantity),
                cancellationToken);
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

public sealed record CreateStockReturnHttpRequest(
    long? SaleId,
    long? ServiceOrderId,
    long? RefundPaymentTransactionId,
    IReadOnlyList<CreateStockReturnLineHttpRequest>? Lines,
    string? Notes,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record CreateStockReturnLineHttpRequest(long SourceItemId, int Quantity);

public sealed record InspectStockReturnLineHttpRequest(
    string? Disposition, string? EmployeeCode, string? EmployeePassword, int? RestockQuantity = null);
