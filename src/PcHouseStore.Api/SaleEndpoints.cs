using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Sales.Cancellation;

namespace PcHouseStore.Api;

public static class SaleEndpoints
{
    public static IEndpointRouteBuilder MapSaleEndpoints(this IEndpointRouteBuilder routes)
    {
        var sales = routes.MapGroup("/api/v1/sales").RequireAuthorization("ShopApi");
        sales.MapGet("", ListAsync);
        sales.MapGet("/{saleId:long}", GetDetailsAsync);
        sales.MapPost("", CreateAsync);
        sales.MapPost("/{saleId:long}/payments", RecordPaymentAsync);
        sales.MapPost("/{saleId:long}/deliveries", DeliverAsync);
        sales.MapPost("/{saleId:long}/cancellations", CancelAsync);
        return routes;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        ISaleListQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var query = context.Request.Query;
        var errors = new List<SaleListValidationError>();
        string? search = null;
        if (query["search"].Count > 1)
            errors.Add(new("search", "single_value_required", "search must be supplied once."));
        else if (query["search"].Count == 1)
            search = query["search"][0];

        IReadOnlyList<string>? statuses = null;
        if (query["status"].Count > 1)
            errors.Add(new("status", "single_value_required", "status must be supplied once as a comma-separated list."));
        else if (query["status"].Count == 1)
            statuses = query["status"][0]!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(status => status.ToUpperInvariant()).ToArray();

        if (!TryParseOptionalPositiveInt(query["page"], "page", 1, errors, out var page) ||
            !TryParseOptionalPositiveInt(query["pageSize"], "pageSize", 20, errors, out var pageSize))
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        if (!TryParseOptionalDateTimeOffset(query["createdFrom"], "createdFrom", errors, out var createdFrom) ||
            !TryParseOptionalDateTimeOffset(query["createdTo"], "createdTo", errors, out var createdTo))
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        var sortDirection = query["sortDirection"].Count == 0 ? "desc" : query["sortDirection"].ToString().ToLowerInvariant();
        if (query["sortDirection"].Count > 1)
            errors.Add(new("sortDirection", "single_value_required", "sortDirection must be supplied once."));
        if (errors.Count > 0)
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        try
        {
            var result = await handler.HandleAsync(new SaleListQuery(
                search, statuses, createdFrom, createdTo, page, pageSize, "createdAt", sortDirection), cancellationToken);
            return Results.Ok(result);
        }
        catch (SaleListValidationException exception)
        {
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", exception.Errors);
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
            loggerFactory.CreateLogger("SaleListQuery").LogError(exception,
                "Sale list query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "Sales could not be retrieved.");
        }
    }

    private static bool TryParseOptionalPositiveInt(
        Microsoft.Extensions.Primitives.StringValues value,
        string field,
        int defaultValue,
        ICollection<SaleListValidationError> errors,
        out int result)
    {
        result = defaultValue;
        if (value.Count == 0) return true;
        if (value.Count == 1 && int.TryParse(value[0], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
        {
            result = parsed;
            return true;
        }
        errors.Add(new(field, "invalid_format", $"{field} must be a single positive integer."));
        return false;
    }

    private static bool TryParseOptionalDateTimeOffset(
        Microsoft.Extensions.Primitives.StringValues value,
        string field,
        ICollection<SaleListValidationError> errors,
        out DateTimeOffset? result)
    {
        result = null;
        if (value.Count == 0) return true;
        if (value.Count == 1 &&
            HasExplicitOffset(value[0]!) &&
            DateTimeOffset.TryParse(value[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            result = parsed;
            return true;
        }
        errors.Add(new(field, "invalid_format", $"{field} must be an ISO 8601 timestamp with an explicit offset."));
        return false;
    }

    private static bool HasExplicitOffset(string value) =>
        value.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
        (value.Length >= 6 &&
         (value[^6] == '+' || value[^6] == '-') &&
         char.IsDigit(value[^5]) && char.IsDigit(value[^4]) &&
         value[^3] == ':' && char.IsDigit(value[^2]) && char.IsDigit(value[^1]));


    private static async Task<IResult> GetDetailsAsync(
        long saleId,
        ISaleDetailsQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await handler.HandleAsync(new SaleDetailsQuery(saleId), cancellationToken);
            return Results.Ok(result);
        }
        catch (SaleListValidationException exception)
        {
            return Error(context, 400, "validation_failed",
                "The Sale identifier is invalid.", exception.Errors);
        }
        catch (SaleDetailsNotFoundException exception)
        {
            return Error(context, 404, "sale_not_found", exception.Message);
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
            loggerFactory.CreateLogger("SaleDetailsQuery").LogError(exception,
                "Sale details query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "Sale details could not be retrieved.");
        }
    }

    private static async Task<IResult> RecordPaymentAsync(
        long saleId,
        RecordSalePaymentHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IPaymentReceiptCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        var allocations = request.Allocations?.Select(x => x is null
            ? null
            : new PaymentReceiptAllocation(x.PaymentMethodCode ?? string.Empty, x.AmountApplied,
                x.AmountTendered, x.ChangeAmount, x.ProviderReference)).ToArray();
        if (allocations is not null && allocations.Any(x => x is null))
            return Error(context, 400, "invalid_request", "Payment allocations cannot contain null entries.");

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleSaleAsync(
                new RecordSalePaymentCommand(saleId, allocations!, credentials, key), cancellationToken);
            return Results.Ok(result);
        }
        catch (PaymentReceiptException exception)
        {
            return Results.Json(new
            {
                code = exception.Code,
                message = exception.Message,
                errors = exception.Errors.Select(error => new
                {
                    field = error.Field,
                    code = error.Code,
                    message = error.Message
                })
            }, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("SalePaymentReceipt").LogError(exception,
                "Sale payment receipt failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The Sale payment receipt could not be recorded.");
        }
    }

    private static async Task<IResult> CancelAsync(
        long saleId,
        CancelSaleHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ISaleCancellationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new CancelSaleCommand(saleId, request.Reason, credentials, key), cancellationToken);
            return Results.Ok(result);
        }
        catch (SaleCancellationException exception)
        {
            return Results.Json(new
            {
                code = exception.Code,
                message = exception.Message,
                errors = exception.Errors.Select(error => new
                {
                    field = error.Field,
                    code = error.Code,
                    message = error.Message
                })
            }, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("SaleCancellation").LogError(exception,
                "Sale cancellation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The Sale could not be cancelled.");
        }
    }

    private static async Task<IResult> DeliverAsync(
        long saleId,
        RecordSaleDeliveryHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ISaleDeliveryCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new RecordSaleDeliveryCommand(saleId, credentials, key), cancellationToken);
            return Results.Ok(result);
        }
        catch (SaleDeliveryException exception)
        {
            return Results.Json(new
            {
                code = exception.Code,
                message = exception.Message,
                errors = exception.Errors.Select(error => new
                {
                    field = error.Field,
                    code = error.Code,
                    message = error.Message
                })
            }, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("SaleDelivery").LogError(exception,
                "Sale delivery failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The Sale could not be delivered.");
        }
    }

    private static async Task<IResult> CreateAsync(
        CreateSaleHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        ISaleCreationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        var errors = new List<SaleCreationValidationError>();
        if (!TryParseId(request.CustomerId, out var customerId))
            errors.Add(new("customerId", "invalid_format", "CustomerId must be a positive decimal identifier."));

        var lines = new List<SaleCreationLine>();
        if (request.Lines is not null)
        {
            for (var index = 0; index < request.Lines.Count; index++)
            {
                var line = request.Lines[index];
                if (line is null)
                {
                    errors.Add(new($"lines[{index}]", "required", "Line item cannot be null."));
                    continue;
                }

                if (!TryParseId(line.CatalogueItemId, out var catalogueItemId))
                {
                    errors.Add(new($"lines[{index}].catalogueItemId", "invalid_format", "Catalogue item identifier must be a positive decimal identifier."));
                    continue;
                }

                long? refurbishedUnitId = null;
                if (line.RefurbishedUnitId is not null)
                {
                    if (!TryParseId(line.RefurbishedUnitId, out var parsedUnitId))
                        errors.Add(new($"lines[{index}].refurbishedUnitId", "invalid_format", "Refurbished unit identifier must be a positive decimal identifier."));
                    else
                        refurbishedUnitId = parsedUnitId;
                }

                lines.Add(new SaleCreationLine(catalogueItemId, line.Quantity, refurbishedUnitId));
            }
        }

        if (errors.Count > 0)
            return Error(context, 400, "validation_failed", "One or more identifiers have an invalid format.", errors);

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        var command = new CreateSaleCommand(customerId, lines, credentials, key);

        try
        {
            var result = await handler.HandleAsync(command, cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (SaleCreationException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("SaleCreation").LogError(exception,
                "Sale creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The Sale could not be created.");
        }
    }

    private static bool TryParseId(string? value, out long result) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) && result > 0;

    private static IResult Error(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        IReadOnlyList<SaleListValidationError> errors)
    {
        var body = new Dictionary<string, object?> { ["code"] = code, ["message"] = message };
        if (errors.Count > 0)
            body["errors"] = errors.Select(error => new
            {
                field = error.Field,
                code = error.Code,
                message = error.Message
            }).ToArray();
        if (statusCode == 500)
            body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }

    private static IResult Error(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        IReadOnlyList<SaleCreationValidationError>? errors = null)
    {
        var body = new Dictionary<string, object?> { ["code"] = code, ["message"] = message };
        if (errors is { Count: > 0 })
            body["errors"] = errors.Select(error => new
            {
                field = error.Field,
                code = error.Code,
                message = error.Message
            }).ToArray();
        if (statusCode == 500)
            body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }
}

public sealed record CreateSaleHttpRequest(
    string CustomerId,
    IReadOnlyList<CreateSaleLineHttpRequest?>? Lines,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record CreateSaleLineHttpRequest(string CatalogueItemId, int Quantity, string? RefurbishedUnitId = null);

public sealed record RecordSalePaymentHttpRequest(
    IReadOnlyList<RecordSalePaymentAllocationHttpRequest?>? Allocations,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record RecordSalePaymentAllocationHttpRequest(
    string? PaymentMethodCode,
    decimal AmountApplied,
    decimal? AmountTendered,
    decimal? ChangeAmount,
    string? ProviderReference);

public sealed record RecordSaleDeliveryHttpRequest(
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record CancelSaleHttpRequest(
    string? Reason,
    string? EmployeeCode,
    string? EmployeePassword);
