using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Finance.CashClosing;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class CashClosingEndpoints
{
    public static IEndpointRouteBuilder MapCashClosingEndpoints(this IEndpointRouteBuilder routes)
    {
        var cash = routes.MapGroup("/api/v1/cash").RequireAuthorization("ShopApi");
        cash.MapGet("/daily-closing/current", GetCurrentAsync);
        cash.MapPost("/daily-closing/openings", OpenAsync);
        cash.MapPost("/daily-closing/movements", RecordMovementAsync);
        cash.MapPost("/daily-closing/close", CloseAsync);
        cash.MapPost("/daily-closing/{dailyClosingId:long}/corrections", CreateCorrectionAsync);
        return routes;
    }

    private static async Task<IResult> GetCurrentAsync(
        ICashClosingCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await handler.GetCurrentAsync(cancellationToken);
            return result is null ? Results.NoContent() : Results.Ok(result);
        }
        catch (CashClosingException exception)
        {
            return Error(exception);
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
            loggerFactory.CreateLogger("CashClosing").LogError(exception,
                "Current cash closing query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The current cash closing could not be retrieved.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> OpenAsync(
        OpenDailyClosingHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ICashClosingCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);
        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.OpenAsync(new OpenDailyClosingCommand(
                request.OpeningFloat, credentials, key), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (CashClosingException exception)
        {
            return Error(exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("CashClosing").LogError(exception,
                "Daily cash opening failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The cash drawer could not be opened.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> RecordMovementAsync(
        RecordCashMovementHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ICashClosingCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);
        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.RecordMovementAsync(new RecordCashMovementCommand(
                request.MovementType ?? string.Empty,
                request.Amount,
                request.Reason ?? string.Empty,
                credentials,
                key), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (CashClosingException exception)
        {
            return Error(exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("CashClosing").LogError(exception,
                "Cash movement failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The cash movement could not be recorded.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> CloseAsync(
        CloseDailyClosingHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ICashClosingCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);
        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        var denominations = request.Denominations?.Select(item => item is null
            ? null
            : new CashCountDenomination(item.Denomination, item.Quantity)).ToArray();
        if (denominations is not null && denominations.Any(item => item is null))
            return Results.Json(new { code = "invalid_request", message = "Cash count entries cannot contain null items." }, statusCode: 400);
        try
        {
            var result = await handler.CloseAsync(new CloseDailyClosingCommand(
                denominations!, request.VarianceReason, credentials, key), cancellationToken);
            return Results.Ok(result);
        }
        catch (CashClosingException exception)
        {
            return Error(exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("CashClosing").LogError(exception,
                "Daily cash closing failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The cash drawer could not be closed.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> CreateCorrectionAsync(
        long dailyClosingId,
        CreateDailyClosingCorrectionHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ICashClosingCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);
        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.CreateCorrectionAsync(new CreateDailyClosingCorrectionCommand(
                dailyClosingId,
                request.SignedAmount,
                request.Reason ?? string.Empty,
                credentials,
                key), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (CashClosingException exception)
        {
            return Error(exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("CashClosing").LogError(exception,
                "Daily cash correction failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The cash correction could not be recorded.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static IResult Error(CashClosingException exception)
    {
        var body = new Dictionary<string, object?>
        {
            ["code"] = exception.Code,
            ["message"] = exception.Message
        };
        if (exception.Errors.Count > 0)
            body["errors"] = exception.Errors.Select(error => new
            {
                field = error.Field,
                code = error.Code,
                message = error.Message
            }).ToArray();
        return Results.Json(body, statusCode: exception.StatusCode);
    }
}

public sealed record OpenDailyClosingHttpRequest(
    decimal OpeningFloat,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record RecordCashMovementHttpRequest(
    string? MovementType,
    decimal Amount,
    string? Reason,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record CloseDailyClosingHttpRequest(
    IReadOnlyList<CashCountDenominationHttpRequest?>? Denominations,
    string? VarianceReason,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record CashCountDenominationHttpRequest(decimal Denomination, int Quantity);

public sealed record CreateDailyClosingCorrectionHttpRequest(
    decimal SignedAmount,
    string? Reason,
    string? EmployeeCode,
    string? EmployeePassword);
