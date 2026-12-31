using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.Api;

public static class StockTransferEndpoints
{
    public static IEndpointRouteBuilder MapStockTransferEndpoints(this IEndpointRouteBuilder routes)
    {
        var transfers = routes.MapGroup("/api/v1/stock-transfers").RequireAuthorization("ShopApi");
        transfers.MapGet("", ListAsync);
        transfers.MapPost("", CreateAsync);
        transfers.MapPost("/{stockTransferId:long}/dispatch", DispatchAsync);
        transfers.MapPost("/{stockTransferId:long}/receive", ReceiveAsync);
        transfers.MapPost("/{stockTransferId:long}/discrepancies", RegisterDiscrepancyAsync);
        transfers.MapPost("/{stockTransferId:long}/serialized-discrepancies", RegisterSerializedDiscrepancyAsync);
        transfers.MapPost("/{stockTransferId:long}/discrepancies/{discrepancyId:long}/resolve", ResolveDiscrepancyAsync);
        return routes;
    }

    private static async Task<IResult> ListAsync(
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] string? direction,
        [FromQuery] DateTimeOffset? createdFrom,
        [FromQuery] DateTimeOffset? createdTo,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        IStockTransferListQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await handler.HandleAsync(new StockTransferListQuery(
                search, status, direction ?? "ALL", createdFrom, createdTo, page ?? 1, pageSize ?? 20),
                cancellationToken);
            return Results.Ok(result);
        }
        catch (StockTransferListValidationException exception)
        {
            return Results.Json(new
            {
                code = "validation_failed",
                message = "One or more query parameters are invalid.",
                errors = exception.Errors.Select(error => new
                {
                    field = error.Field,
                    code = error.Code,
                    message = error.Message
                })
            }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (UnauthorizedAccessException)
        {
            return Error(context, 401, "shop_session_required", "An authenticated ShopSession is required.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferListQuery").LogError(exception,
                "StockTransfer list query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockTransfers could not be listed.");
        }
    }

    private static async Task<IResult> CreateAsync(
        CreateStockTransferHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockTransferCreationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");
        if (request.Lines?.Any(line => line is null) == true ||
            request.SerializedUnits?.Any(unit => unit is null) == true)
            return Error(context, 400, "invalid_request", "Transfer line entries cannot be null.");

        try
        {
            var result = await handler.HandleAsync(new CreateStockTransferCommand(
                request.DestinationShopId,
                request.Lines?.Select(line =>
                    new StockTransferLineSelection(line.ProductCatalogItemId, line.Quantity)).ToArray(),
                Credentials(request.EmployeeCode, request.EmployeePassword),
                key,
                request.CorrectsDiscrepancyId,
                request.SerializedUnits?.Select(unit =>
                    new StockTransferSerializedUnitSelection(unit.RefurbishedUnitId)).ToArray()), cancellationToken);
            return Results.Json(result, statusCode: StatusCodes.Status201Created);
        }
        catch (StockTransferCreationException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferCreation").LogError(exception,
                "StockTransfer creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockTransfer could not be created.");
        }
    }

    private static async Task<IResult> DispatchAsync(
        long stockTransferId,
        DispatchStockTransferHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockTransferDispatchCommandHandler handler,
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
            var result = await handler.HandleAsync(new DispatchStockTransferCommand(
                stockTransferId,
                Credentials(request.EmployeeCode, request.EmployeePassword),
                key), cancellationToken);
            return Results.Ok(result);
        }
        catch (StockTransferDispatchException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferDispatch").LogError(exception,
                "StockTransfer dispatch failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockTransfer could not be dispatched.");
        }
    }


    private static async Task<IResult> ReceiveAsync(
        long stockTransferId,
        ReceiveStockTransferHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockTransferReceiptCommandHandler handler,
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
            var result = await handler.HandleAsync(new ReceiveStockTransferCommand(
                stockTransferId,
                request.Lines?.Select(line =>
                    new StockTransferReceiptLineSelection(line.StockTransferLineId, line.QuantityReceived)).ToArray(),
                Credentials(request.EmployeeCode, request.EmployeePassword),
                key,
                request.DiscrepancyIdsToResolve,
                request.SerializedLines?.Select(line => new StockTransferSerializedReceiptLineSelection(line.StockTransferUnitLineId, line.ObservedAssetCode, line.ReceivedCondition)).ToArray()), cancellationToken);
            return Results.Ok(result);
        }
        catch (StockTransferReceiptException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferReceipt").LogError(exception,
                "StockTransfer receipt failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockTransfer could not be received.");
        }
    }

    private static async Task<IResult> RegisterDiscrepancyAsync(
        long stockTransferId,
        RegisterStockTransferDiscrepancyHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockTransferDiscrepancyCommandHandler handler,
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
            var result = await handler.HandleAsync(new RegisterStockTransferDiscrepancyCommand(
                stockTransferId,
                request.StockTransferLineId,
                request.DiscrepancyType,
                request.ExpectedQuantity,
                request.ObservedQuantity,
                request.Reason,
                request.Notes,
                request.Evidence,
                Credentials(request.EmployeeCode, request.EmployeePassword),
                key), cancellationToken);
            return Results.Json(result, statusCode: StatusCodes.Status201Created);
        }
        catch (StockTransferDiscrepancyException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferDiscrepancy").LogError(exception,
                "StockTransfer discrepancy registration failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockTransfer discrepancy could not be registered.");
        }
    }

    private static async Task<IResult> RegisterSerializedDiscrepancyAsync(
        long stockTransferId,
        RegisterStockTransferUnitDiscrepancyHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockTransferUnitDiscrepancyCommandHandler handler,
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
            var result = await handler.HandleAsync(new RegisterStockTransferUnitDiscrepancyCommand(
                stockTransferId, request.StockTransferUnitLineId, request.DiscrepancyType,
                request.ObservedAssetCode, request.ObservedManufacturer, request.ObservedSerialNumber,
                request.ObservedBrand, request.ObservedModel, request.ObservedConditionGradeCode,
                request.ObservedFunctionalTestStatus, request.ObservedKnownCosmeticDefects,
                request.Reason, request.Notes, request.Evidence,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Json(result, statusCode: StatusCodes.Status201Created);
        }
        catch (StockTransferDiscrepancyException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferUnitDiscrepancy").LogError(exception,
                "Serialized StockTransfer discrepancy registration failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The serialized StockTransfer discrepancy could not be registered.");
        }
    }

    private static async Task<IResult> ResolveDiscrepancyAsync(
        long stockTransferId,
        long discrepancyId,
        ResolveStockTransferDiscrepancyHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IStockTransferDiscrepancyResolutionCommandHandler handler,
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
            var result = await handler.HandleAsync(new ResolveStockTransferDiscrepancyCommand(
                stockTransferId,
                discrepancyId,
                request.Reason,
                Credentials(request.EmployeeCode, request.EmployeePassword),
                key), cancellationToken);
            return Results.Ok(result);
        }
        catch (StockTransferDiscrepancyException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("StockTransferDiscrepancyResolution").LogError(exception,
                "StockTransfer discrepancy administrative resolution failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The StockTransfer discrepancy could not be resolved.");
        }
    }

    private static EmployeeCredentialChallenge? Credentials(string? employeeCode, string? employeePassword) =>
        employeeCode is null || employeePassword is null
            ? null
            : new EmployeeCredentialChallenge(employeeCode, employeePassword);

    private static IResult Error(HttpContext context, int statusCode, string code, string message)
    {
        var body = new Dictionary<string, object?> { ["code"] = code, ["message"] = message };
        if (statusCode == 500)
            body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }
}

public sealed record CreateStockTransferHttpRequest(
    long DestinationShopId,
    IReadOnlyList<CreateStockTransferLineHttpRequest>? Lines,
    string? EmployeeCode,
    string? EmployeePassword,
    long? CorrectsDiscrepancyId = null,
    IReadOnlyList<CreateStockTransferSerializedUnitHttpRequest>? SerializedUnits = null);

public sealed record CreateStockTransferLineHttpRequest(long ProductCatalogItemId, int Quantity);
public sealed record CreateStockTransferSerializedUnitHttpRequest(long RefurbishedUnitId);

public sealed record DispatchStockTransferHttpRequest(string? EmployeeCode, string? EmployeePassword);

public sealed record ReceiveStockTransferHttpRequest(
    IReadOnlyList<ReceiveStockTransferLineHttpRequest>? Lines,
    string? EmployeeCode,
    string? EmployeePassword,
    IReadOnlyList<long>? DiscrepancyIdsToResolve = null,
    IReadOnlyList<ReceiveStockTransferSerializedLineHttpRequest>? SerializedLines = null);

public sealed record ReceiveStockTransferLineHttpRequest(long StockTransferLineId, int QuantityReceived);
public sealed record ReceiveStockTransferSerializedLineHttpRequest(long StockTransferUnitLineId, string? ObservedAssetCode, string? ReceivedCondition);

public sealed record RegisterStockTransferDiscrepancyHttpRequest(
    long? StockTransferLineId,
    string? DiscrepancyType,
    int ExpectedQuantity,
    int ObservedQuantity,
    string? Reason,
    string? Notes,
    IReadOnlyList<string>? Evidence,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ResolveStockTransferDiscrepancyHttpRequest(
    string? Reason,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record RegisterStockTransferUnitDiscrepancyHttpRequest(
    long StockTransferUnitLineId,
    string? DiscrepancyType,
    string? ObservedAssetCode,
    string? ObservedManufacturer,
    string? ObservedSerialNumber,
    string? ObservedBrand,
    string? ObservedModel,
    string? ObservedConditionGradeCode,
    string? ObservedFunctionalTestStatus,
    string? ObservedKnownCosmeticDefects,
    string? Reason,
    string? Notes,
    IReadOnlyList<string>? Evidence,
    string? EmployeeCode,
    string? EmployeePassword);
