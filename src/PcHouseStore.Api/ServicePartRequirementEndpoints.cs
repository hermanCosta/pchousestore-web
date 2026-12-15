using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Parts;
using System.Globalization;

namespace PcHouseStore.Api;

public static class ServicePartRequirementEndpoints
{
    public static IEndpointRouteBuilder MapServicePartRequirementEndpoints(this IEndpointRouteBuilder routes)
    {
        var requirements = routes.MapGroup("/api/v1/service-orders/{serviceOrderId:long}/part-requirements")
            .RequireAuthorization("ShopApi");
        requirements.MapPost("", CreateAsync);
        requirements.MapPut("/{requirementId:long}", UpdateAsync);
        requirements.MapPost("/{requirementId:long}/cancellations", CancelAsync);
        requirements.MapPost("/{requirementId:long}/reservations", ReserveAsync);
        requirements.MapPost("/{requirementId:long}/reservation-releases", ReleaseAsync);
        requirements.MapPost("/{requirementId:long}/consumptions", ConsumeAsync);
        requirements.MapPost("/{requirementId:long}/consumption-reversals", ReverseConsumptionAsync);
        return routes;
    }

    private static async Task<IResult> CreateAsync(
        long serviceOrderId,
        CreateServicePartRequirementHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServicePartRequirementCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");
        if (!long.TryParse(request.ServiceOrderItemId, NumberStyles.None, CultureInfo.InvariantCulture, out var itemId) || itemId <= 0)
            return Error(context, 400, "validation_failed", "ServiceOrderItemId must be a positive decimal identifier.");

        try
        {
            var result = await handler.CreateAsync(new CreateServicePartRequirementCommand(
                serviceOrderId, itemId, request.RequiredQuantity, request.BlocksWork ?? true,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (ServicePartRequirementException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServicePartRequirement").LogError(exception,
                "Part requirement creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The part requirement could not be created.");
        }
    }

    private static async Task<IResult> UpdateAsync(
        long serviceOrderId,
        long requirementId,
        UpdateServicePartRequirementHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServicePartRequirementCommandHandler handler,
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
            var result = await handler.UpdateAsync(new UpdateServicePartRequirementCommand(
                serviceOrderId, requirementId, request.RequiredQuantity, request.BlocksWork,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Ok(result);
        }
        catch (ServicePartRequirementException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServicePartRequirement").LogError(exception,
                "Part requirement update failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The part requirement could not be updated.");
        }
    }

    private static async Task<IResult> CancelAsync(
        long serviceOrderId,
        long requirementId,
        CancelServicePartRequirementHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServicePartRequirementCommandHandler handler,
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
            var result = await handler.CancelAsync(new CancelServicePartRequirementCommand(
                serviceOrderId, requirementId, Credentials(request.EmployeeCode, request.EmployeePassword), key),
                cancellationToken);
            return Results.Ok(result);
        }
        catch (ServicePartRequirementException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServicePartRequirement").LogError(exception,
                "Part requirement cancellation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The part requirement could not be cancelled.");
        }
    }

    private static async Task<IResult> ReserveAsync(
        long serviceOrderId,
        long requirementId,
        ReserveServicePartHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServicePartRequirementCommandHandler handler,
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
            var result = await handler.ReserveAsync(new ReserveServicePartCommand(
                serviceOrderId, requirementId, request.RequestedQuantity,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Ok(result);
        }
        catch (ServicePartRequirementException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServicePartReservation").LogError(exception,
                "Part reservation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The part reservation could not be created.");
        }
    }

    private static async Task<IResult> ReleaseAsync(
        long serviceOrderId,
        long requirementId,
        ReleaseServicePartReservationHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServicePartRequirementCommandHandler handler,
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
            var result = await handler.ReleaseAsync(new ReleaseServicePartReservationCommand(
                serviceOrderId, requirementId, request.Quantity,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Ok(result);
        }
        catch (ServicePartRequirementException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServicePartReservationRelease").LogError(exception,
                "Part reservation release failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The part reservation could not be released.");
        }
    }

    private static async Task<IResult> ConsumeAsync(
        long serviceOrderId,
        long requirementId,
        ConsumeServicePartHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServicePartRequirementCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");
        if (!long.TryParse(request.ReservationLineId, NumberStyles.None, CultureInfo.InvariantCulture, out var reservationLineId) ||
            reservationLineId <= 0)
            return Error(context, 400, "validation_failed", "ReservationLineId must be a positive decimal identifier.");

        try
        {
            var result = await handler.ConsumeAsync(new ConsumeServicePartCommand(
                serviceOrderId, requirementId, reservationLineId, request.Quantity,
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Ok(result);
        }
        catch (ServicePartRequirementException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServicePartConsumption").LogError(exception,
                "Part consumption failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The reserved part could not be consumed.");
        }
    }

    private static async Task<IResult> ReverseConsumptionAsync(
        long serviceOrderId,
        long requirementId,
        ReverseServicePartConsumptionHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServicePartRequirementCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");
        if (!long.TryParse(request.OriginalConsumptionMovementId, NumberStyles.None, CultureInfo.InvariantCulture, out var movementId) ||
            movementId <= 0)
            return Error(context, 400, "validation_failed", "OriginalConsumptionMovementId must be a positive decimal identifier.");
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500)
            return Error(context, 400, "validation_failed", "A non-empty reason of at most 500 characters is required.");

        try
        {
            var result = await handler.ReverseConsumptionAsync(new ReverseServicePartConsumptionCommand(
                serviceOrderId, requirementId, movementId, request.Quantity, request.Reason.Trim(),
                Credentials(request.EmployeeCode, request.EmployeePassword), key), cancellationToken);
            return Results.Ok(result);
        }
        catch (ServicePartRequirementException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServicePartConsumptionReversal").LogError(exception,
                "Part consumption reversal failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The reserved part consumption could not be reversed.");
        }
    }

    private static EmployeeCredentialChallenge? Credentials(string? employeeCode, string? employeePassword) =>
        employeeCode is null || employeePassword is null
            ? null
            : new EmployeeCredentialChallenge(employeeCode, employeePassword);

    private static IResult Error(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        IReadOnlyList<ServicePartRequirementValidationError>? errors = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["message"] = message
        };
        if (errors is { Count: > 0 })
            body["errors"] = errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }).ToArray();
        if (statusCode == 500) body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }
}

public sealed record CreateServicePartRequirementHttpRequest(
    string? ServiceOrderItemId,
    int RequiredQuantity,
    bool? BlocksWork,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ReserveServicePartHttpRequest(
    int RequestedQuantity,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ReleaseServicePartReservationHttpRequest(
    int Quantity,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ConsumeServicePartHttpRequest(
    string? ReservationLineId,
    int Quantity,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ReverseServicePartConsumptionHttpRequest(
    string? OriginalConsumptionMovementId,
    int Quantity,
    string? Reason,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record UpdateServicePartRequirementHttpRequest(
    int RequiredQuantity,
    bool BlocksWork,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record CancelServicePartRequirementHttpRequest(
    string? EmployeeCode,
    string? EmployeePassword);
