using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Serialization;
using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class PaymentRefundEndpoints
{
    public static IEndpointRouteBuilder MapPaymentRefundEndpoints(this IEndpointRouteBuilder routes)
    {
        var refunds = routes.MapGroup("/api/v1/finance/refunds").RequireAuthorization("ShopApi");
        refunds.MapPost("/", CreatePendingAsync);
        refunds.MapPost("/{refundTransactionId:long}/settlement", SettleAsync);
        refunds.MapPost("/{refundTransactionId:long}/void", VoidPendingAsync);
        return routes;
    }

    private static async Task<IResult> CreatePendingAsync(
        CreatePaymentRefundHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IPaymentRefundCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);
        if (request.Allocations is null || request.Allocations.Any(item => item is null))
            return Results.Json(new { code = "invalid_request", message = "Refund allocations cannot be null." }, statusCode: 400);

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.CreatePendingAsync(new CreatePaymentRefundCommand(
                request.TargetKind ?? string.Empty,
                request.TargetId,
                request.OriginalPaymentTransactionId,
                request.Allocations!.Select(item => new PaymentRefundAllocationRequest(
                    item!.OriginalPaymentAllocationId,
                    item.AmountApplied)).ToArray(),
                request.Reason ?? string.Empty,
                credentials,
                key), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (PaymentRefundException exception)
        {
            return Error(exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("PaymentRefund").LogError(exception,
                "Pending payment refund creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The refund request could not be created.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> SettleAsync(
        long refundTransactionId,
        SettlePaymentRefundHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IPaymentRefundCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);
        if (request.Allocations is null || request.Allocations.Any(item => item is null))
            return Results.Json(new { code = "invalid_request", message = "Settlement allocations cannot be null." }, statusCode: 400);

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.SettleAsync(new SettlePaymentRefundCommand(
                refundTransactionId,
                request.Allocations!.Select(item => new SettlePaymentRefundAllocationRequest(
                    item!.RefundAllocationId,
                    item.CashPaidOut,
                    item.CardRefundedAmount,
                    item.ProviderReference)).ToArray(),
                credentials,
                key), cancellationToken);
            return Results.Ok(result);
        }
        catch (PaymentRefundException exception)
        {
            return Error(exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("PaymentRefund").LogError(exception,
                "Payment refund settlement failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The refund could not be settled.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> VoidPendingAsync(
        long refundTransactionId,
        VoidPaymentRefundHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IPaymentRefundCommandHandler handler,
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
            var result = await handler.VoidPendingAsync(new VoidPaymentRefundCommand(
                refundTransactionId,
                request.Reason ?? string.Empty,
                credentials,
                key), cancellationToken);
            return Results.Ok(result);
        }
        catch (PaymentRefundException exception)
        {
            return Error(exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("PaymentRefund").LogError(exception,
                "Pending payment refund void failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The pending refund could not be voided.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static IResult Error(PaymentRefundException exception)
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

public sealed record CreatePaymentRefundHttpRequest(
    string? TargetKind,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long TargetId,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long OriginalPaymentTransactionId,
    IReadOnlyList<CreatePaymentRefundAllocationHttpRequest?>? Allocations,
    string? Reason,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record CreatePaymentRefundAllocationHttpRequest(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long OriginalPaymentAllocationId,
    decimal AmountApplied);

public sealed record SettlePaymentRefundHttpRequest(
    IReadOnlyList<SettlePaymentRefundAllocationHttpRequest?>? Allocations,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record SettlePaymentRefundAllocationHttpRequest(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long RefundAllocationId,
    decimal? CashPaidOut,
    decimal? CardRefundedAmount,
    string? ProviderReference);

public sealed record VoidPaymentRefundHttpRequest(
    string? Reason,
    string? EmployeeCode,
    string? EmployeePassword);
