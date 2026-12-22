using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Edit;
using PcHouseStore.Application.ServiceOrders.Diagnosis;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Listing;
using PcHouseStore.Application.ServiceOrders.MarkNotFixed;
using PcHouseStore.Application.ServiceOrders.MarkFixed;
using PcHouseStore.Application.ServiceOrders.Cancellation;
using PcHouseStore.Application.ServiceOrders.PartsLifecycle;
using PcHouseStore.Application.ServiceOrders.Pickup;
using PcHouseStore.Application.ServiceOrders.StartWork;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Security;
using System.Globalization;

namespace PcHouseStore.Api;

public static class ServiceOrderEndpoints
{
    public static IEndpointRouteBuilder MapServiceOrderEndpoints(this IEndpointRouteBuilder routes)
    {
        var serviceOrders = routes.MapGroup("/api/v1/service-orders").RequireAuthorization("ShopApi");
        serviceOrders.MapGet("", ListAsync);
        serviceOrders.MapPost("", CreateAsync);
        serviceOrders.MapPut("/{serviceOrderId:long}", EditAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/payments", RecordPaymentAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/deposits", CreateDepositAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/deposits/{serviceDepositId:long}/receipts", RecordDepositReceiptAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/deposits/{serviceDepositId:long}/applications", ApplyDepositAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/deposits/{serviceDepositId:long}/forfeitures", ForfeitDepositAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/start-work", StartWorkAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/mark-not-fixed", MarkNotFixedAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/mark-fixed", MarkFixedAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/cancel", CancelAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/pickup", PickUpAsync);
        serviceOrders.MapGet("/{serviceOrderId:long}/pickup-preview", GetPickupPreviewAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/awaiting-parts", AwaitingPartsAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/resume", ResumeAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/diagnosis", RecordDiagnosisAsync);
        serviceOrders.MapPost("/{serviceOrderId:long}/notes", AddHistoryNoteAsync);
        serviceOrders.MapGet("/{serviceOrderId:long}/history", GetHistoryAsync);
        return routes;
    }

    private static async Task<IResult> CreateDepositAsync(
        long serviceOrderId,
        CreateServiceDepositHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceDepositCommandHandler handler,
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
            var result = await handler.CreateAsync(
                new CreateServiceDepositCommand(
                    serviceOrderId,
                    request.Purpose ?? string.Empty,
                    request.TargetAmount,
                    request.TermsSnapshot ?? string.Empty,
                    request.Notes,
                    request.ValidUntil,
                    credentials,
                    key),
                cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (ServiceDepositException exception)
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
            loggerFactory.CreateLogger("ServiceDeposit").LogError(exception,
                "ServiceDeposit creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The ServiceDeposit could not be created.");
        }
    }

    private static async Task<IResult> RecordDepositReceiptAsync(
        long serviceOrderId,
        long serviceDepositId,
        RecordServiceOrderPaymentHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceDepositCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        var allocations = request.Allocations?.Select(allocation => allocation is null
            ? null
            : new PaymentReceiptAllocation(
                allocation.PaymentMethodCode ?? string.Empty,
                allocation.AmountApplied,
                allocation.AmountTendered,
                allocation.ChangeAmount,
                allocation.ProviderReference)).ToArray();
        if (allocations is not null && allocations.Any(allocation => allocation is null))
            return Error(context, 400, "invalid_request", "Payment allocations cannot contain null entries.");

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.RecordReceiptAsync(
                new RecordServiceDepositReceiptCommand(
                    serviceOrderId,
                    serviceDepositId,
                    allocations!,
                    credentials,
                    key),
                cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (ServiceDepositException exception)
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
            loggerFactory.CreateLogger("ServiceDeposit").LogError(exception,
                "ServiceDeposit receipt failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The ServiceDeposit receipt could not be recorded.");
        }
    }

    private static async Task<IResult> ApplyDepositAsync(
        long serviceOrderId,
        long serviceDepositId,
        ApplyServiceDepositHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceDepositCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        long? serviceOrderItemId = null;
        if (!string.IsNullOrWhiteSpace(request.ServiceOrderItemId))
        {
            if (!TryParseId(request.ServiceOrderItemId, out var parsedItemId))
                return Error(context, 400, "invalid_request", "ServiceOrderItemId must be a positive integer when supplied.");
            serviceOrderItemId = parsedItemId;
        }

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.ApplyAsync(
                new ApplyServiceDepositCommand(
                    serviceOrderId,
                    serviceDepositId,
                    serviceOrderItemId,
                    request.AmountApplied,
                    credentials,
                    key),
                cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (ServiceDepositException exception)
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
            loggerFactory.CreateLogger("ServiceDeposit").LogError(exception,
                "ServiceDeposit application failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The ServiceDeposit could not be applied.");
        }
    }

    private static async Task<IResult> ForfeitDepositAsync(
        long serviceOrderId,
        long serviceDepositId,
        ForfeitServiceDepositHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceDepositCommandHandler handler,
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
            var result = await handler.ForfeitAsync(
                new ForfeitServiceDepositCommand(
                    serviceOrderId,
                    serviceDepositId,
                    request.Amount,
                    request.Reason ?? string.Empty,
                    request.EvidenceReference ?? string.Empty,
                    credentials,
                    key),
                cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (ServiceDepositException exception)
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
            loggerFactory.CreateLogger("ServiceDeposit").LogError(exception,
                "ServiceDeposit forfeiture failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The ServiceDeposit could not be forfeited.");
        }
    }

    private static async Task<IResult> RecordPaymentAsync(
        long serviceOrderId,
        RecordServiceOrderPaymentHttpRequest? request,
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
            var result = await handler.HandleAsync(new RecordServiceOrderPaymentCommand(
                serviceOrderId, allocations!, credentials, key), cancellationToken);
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
            loggerFactory.CreateLogger("PaymentReceipt").LogError(exception,
                "ServiceOrder payment receipt failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The payment receipt could not be recorded.");
        }
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        IServiceOrderListQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var query = context.Request.Query;
        var errors = new List<ServiceOrderListValidationError>();

        string? search = null;
        if (query["search"].Count > 1)
            errors.Add(new("search", "single_value_required", "search must be supplied once."));
        else if (query["search"].Count == 1)
            search = query["search"][0];

        IReadOnlyList<string>? statuses = null;
        if (query["status"].Count > 1)
            errors.Add(new("status", "single_value_required", "status must be supplied once as a comma-separated list."));
        else if (query["status"].Count == 1)
            statuses = query["status"][0]!.Split(',', StringSplitOptions.TrimEntries);

        if (!TryParseOptionalPositiveInt(query["page"], "page", 1, errors, out var page) ||
            !TryParseOptionalPositiveInt(query["pageSize"], "pageSize", 20, errors, out var pageSize))
            return ListError(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        if (!TryParseOptionalOffsetDate(query["createdFrom"], "createdFrom", errors, out var createdFrom) ||
            !TryParseOptionalOffsetDate(query["createdTo"], "createdTo", errors, out var createdTo))
            return ListError(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        var sortBy = query["sortBy"].Count == 0 ? "createdAt" : query["sortBy"].ToString();
        var sortDirection = query["sortDirection"].Count == 0 ? "desc" : query["sortDirection"].ToString();
        if (query["sortBy"].Count > 1)
            errors.Add(new("sortBy", "single_value_required", "sortBy must be supplied once."));
        if (query["sortDirection"].Count > 1)
            errors.Add(new("sortDirection", "single_value_required", "sortDirection must be supplied once."));
        if (errors.Count > 0)
            return ListError(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        try
        {
            var result = await handler.HandleAsync(new ServiceOrderListQuery(
                search, statuses, createdFrom, createdTo, page, pageSize, sortBy, sortDirection), cancellationToken);
            return Results.Ok(result);
        }
        catch (ServiceOrderListValidationException exception)
        {
            return ListError(context, 400, "validation_failed", "One or more query parameters are invalid.", exception.Errors);
        }
        catch (UnauthorizedAccessException)
        {
            return ListError(context, 401, "shop_session_required", "An authenticated ShopSession is required.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderListQuery").LogError(exception,
                "ServiceOrder list query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return ListError(context, 500, "internal_error", "ServiceOrders could not be retrieved.");
        }
    }

    private static bool TryParseOptionalPositiveInt(
        Microsoft.Extensions.Primitives.StringValues value,
        string field,
        int defaultValue,
        ICollection<ServiceOrderListValidationError> errors,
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

    private static bool TryParseOptionalOffsetDate(
        Microsoft.Extensions.Primitives.StringValues value,
        string field,
        ICollection<ServiceOrderListValidationError> errors,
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

    private static IResult ListError(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        IReadOnlyList<ServiceOrderListValidationError>? errors = null)
    {
        var body = new Dictionary<string, object?> { ["code"] = code, ["message"] = message };
        if (errors is { Count: > 0 })
            body["errors"] = errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }).ToArray();
        if (statusCode == 500) body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }

    private static async Task<IResult> GetHistoryAsync(
        long serviceOrderId,
        HttpContext context,
        IServiceOrderHistoryQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var query = context.Request.Query;
        var errors = new List<ServiceOrderHistoryValidationError>();
        if (!TryParseOptionalPositiveId(query["employeeId"], "employeeId", errors, out var employeeId) ||
            !TryParseOptionalPositiveId(query["shopId"], "shopId", errors, out var shopId))
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        if (!TryParseDate(query["fromDate"], "fromDate", errors, out var fromDate) ||
            !TryParseDate(query["toDate"], "toDate", errors, out var toDate))
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        var cursorValues = query["historyCursor"];
        if (cursorValues.Count > 1)
            errors.Add(new("historyCursor", "single_value_required", "historyCursor must be supplied once."));
        var cursor = cursorValues.Count == 1 ? cursorValues[0] : null;
        if (errors.Count > 0)
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        var filters = new ServiceOrderHistoryFilter(
            query["entryType"].Where(value => value is not null).Select(value => value!).ToArray(),
            employeeId,
            shopId,
            fromDate,
            toDate);
        try
        {
            var result = await handler.HandleAsync(new ServiceOrderHistoryQuery(serviceOrderId, filters, cursor), cancellationToken);
            return Results.Ok(result);
        }
        catch (ServiceOrderHistoryValidationException exception)
        {
            return Error(context, 400, "validation_failed", "One or more query parameters are invalid.", exception.Errors);
        }
        catch (InvalidServiceOrderHistoryCursorException)
        {
            return Error(context, 400, "invalid_cursor", "The historyCursor is invalid or incompatible with these filters.",
                new[] { new ServiceOrderHistoryValidationError("historyCursor", "invalid_cursor", "The cursor is invalid or incompatible with these filters.") });
        }
        catch (ServiceOrderHistoryNotFoundException)
        {
            return Error(context, 404, "service_order_history_not_found", "The ServiceOrder History was not found.");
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
            loggerFactory.CreateLogger("ServiceOrderHistoryQuery").LogError(exception,
                "ServiceOrder History query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The ServiceOrder History could not be retrieved.");
        }
    }

    private static bool TryParseOptionalPositiveId(
        Microsoft.Extensions.Primitives.StringValues value,
        string field,
        ICollection<ServiceOrderHistoryValidationError> errors,
        out long? result)
    {
        result = null;
        if (value.Count == 0) return true;
        if (value.Count == 1 && TryParseId(value[0], out var parsed))
        {
            result = parsed;
            return true;
        }
        errors.Add(new(field, "invalid_format", $"{field} must be a single positive decimal identifier."));
        return false;
    }

    private static bool TryParseDate(
        Microsoft.Extensions.Primitives.StringValues value,
        string field,
        ICollection<ServiceOrderHistoryValidationError> errors,
        out DateOnly? result)
    {
        result = null;
        if (value.Count == 0) return true;
        if (value.Count == 1 && DateOnly.TryParseExact(value[0], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
        {
            result = parsed;
            return true;
        }
        errors.Add(new(field, "invalid_format", $"{field} must use yyyy-MM-dd format."));
        return false;
    }

    private static async Task<IResult> EditAsync(
        long serviceOrderId, EditServiceOrderHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderEditCommandHandler handler, HttpContext context, ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null) return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty) return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);
        if (serviceOrderId <= 0) return Results.Json(new { code = "invalid_request", message = "ServiceOrderId must be positive." }, statusCode: 400);
        long? deviceId = null;
        if (request.DeviceId is not null)
        {
            if (!TryParseId(request.DeviceId, out var parsed)) return Results.Json(new { code = "invalid_request", message = "DeviceId must be a positive decimal identifier." }, statusCode: 400);
            deviceId = parsed;
        }
        var errors = new List<ServiceOrderEditValidationError>();
        var faultIds = new List<long>();
        if (request.FaultIds is not null)
        {
            for (var i = 0; i < request.FaultIds.Count; i++)
                if (TryParseId(request.FaultIds[i], out var faultId)) faultIds.Add(faultId);
                else errors.Add(new($"faultIds[{i}]", "invalid_format", "Fault identifier must be a positive decimal identifier."));
        }
        var lines = new List<EditServiceOrderLine>();
        if (request.Lines is not null)
        {
            for (var i = 0; i < request.Lines.Count; i++)
            {
                var line = request.Lines[i];
                if (line is null) { errors.Add(new($"lines[{i}]", "required", "Line item cannot be null.")); continue; }
                long? lineId = null;
                if (line.Id is not null)
                {
                    if (TryParseId(line.Id, out var parsedLineId)) lineId = parsedLineId;
                    else errors.Add(new($"lines[{i}].id", "invalid_format", "Line identifier must be a positive decimal identifier."));
                }
                if (TryParseId(line.CatalogItemId, out var itemId)) lines.Add(new EditServiceOrderLine(lineId, itemId, line.Quantity, line.UnitPrice, line.Discount));
                else errors.Add(new($"lines[{i}].catalogItemId", "invalid_format", "Catalogue item identifier must be a positive decimal identifier."));
            }
        }
        if (errors.Count > 0) return Results.Json(new { code = "validation_failed", message = "One or more identifiers have an invalid format.", errors = errors.Select(x => new { field = x.Field, code = x.Code, message = x.Message }) }, statusCode: 400);
        var command = new EditServiceOrderCommand(serviceOrderId, deviceId, request.NewDevice?.Brand, request.NewDevice?.Model,
            request.NewDevice?.SerialNumber, faultIds, lines, request.BadSector, request.Note,
            request.EmployeeCode is null || request.EmployeePassword is null ? null : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword), key);
        try
        {
            var result = await handler.HandleAsync(command, cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (ServiceOrderEditException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.Errors.Count > 0) body["errors"] = exception.Errors.Select(x => new { field = x.Field, code = x.Code, message = x.Message }).ToArray();
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderEdit").LogError(exception, "ServiceOrder edit failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The ServiceOrder could not be updated.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> CreateAsync(
        CreateServiceOrderHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderCreationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Error(context, 400, "invalid_request", "A valid UUID Idempotency-Key header is required.");

        var errors = new List<ServiceOrderCreationValidationError>();
        if (!TryParseId(request.CustomerId, out var customerId))
            errors.Add(new("customerId", "invalid_format", "CustomerId must be a positive decimal identifier."));
        long? deviceId = null;
        if (request.DeviceId is not null)
        {
            if (!TryParseId(request.DeviceId, out var parsedDeviceId))
                errors.Add(new("deviceId", "invalid_format", "DeviceId must be a positive decimal identifier."));
            else deviceId = parsedDeviceId;
        }
        var faultIds = new List<long>();
        if (request.FaultIds is not null)
        {
            for (var index = 0; index < request.FaultIds.Count; index++)
            {
                if (TryParseId(request.FaultIds[index], out var faultId)) faultIds.Add(faultId);
                else errors.Add(new($"faultIds[{index}]", "invalid_format", "Fault identifier must be a positive decimal identifier."));
            }
        }
        var lines = new List<ServiceOrderCreationLine>();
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
                if (TryParseId(line.CatalogueItemId, out var itemId))
                    lines.Add(new ServiceOrderCreationLine(itemId, line.Quantity, line.Discount));
                else errors.Add(new($"lines[{index}].catalogueItemId", "invalid_format", "Catalogue item identifier must be a positive decimal identifier."));
            }
        }
        if (errors.Count > 0)
            return Error(context, 400, "validation_failed", "One or more identifiers have an invalid format.", errors);

        var command = new CreateServiceOrderCommand(
            customerId,
            deviceId,
            request.NewDevice is null ? null : new NewServiceOrderDevice(
                request.NewDevice.Brand,
                request.NewDevice.Model,
                request.NewDevice.SerialNumber),
            faultIds,
            lines,
            request.BadSector,
            request.InitialNote,
            request.EmployeeCode is null || request.EmployeePassword is null
                ? null
                : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword),
            key);

        try
        {
            var result = await handler.HandleAsync(command, cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (ServiceOrderCreationException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message, exception.Errors);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderCreation").LogError(exception,
                "ServiceOrder creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The ServiceOrder could not be created.");
        }
    }


    private static async Task<IResult> AddHistoryNoteAsync(
        long serviceOrderId,
        AddServiceOrderHistoryNoteHttpRequest? request,
        IServiceOrderHistoryNoteCommandHandler handler,
        IServiceOrderHistoryCommitter committer,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (serviceOrderId <= 0)
            return Error(context, 400, "invalid_request", "ServiceOrderId must be a positive identifier.");

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            await handler.HandleAsync(
                new AddServiceOrderHistoryNoteCommand(serviceOrderId, request.Description ?? string.Empty, credentials!),
                cancellationToken);
            await committer.CommitAsync(cancellationToken);
            return Results.NoContent();
        }
        catch (ServiceOrderHistoryNoteException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.Errors.Count > 0)
                body["errors"] = exception.Errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }).ToArray();
            if (exception.StatusCode == 500) body["traceId"] = context.TraceIdentifier;
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (ServiceOrderHistoryValidationException exception)
        {
            return Error(context, 422, "validation_failed", "The History note request is invalid.", exception.Errors);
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
            loggerFactory.CreateLogger("ServiceOrderHistoryNote").LogError(exception,
                "ServiceOrder History note failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The History note could not be added.");
        }
    }

    private static async Task<IResult> StartWorkAsync(
        long serviceOrderId,
        StartServiceOrderWorkHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderStartWorkCommandHandler handler,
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
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(new StartServiceOrderWorkCommand(serviceOrderId, credentials, key), cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (ServiceOrderStartWorkException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.Errors.Count > 0)
                body["errors"] = exception.Errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }).ToArray();
            if (exception.StatusCode == 500) body["traceId"] = context.TraceIdentifier;
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderStartWork").LogError(exception,
                "ServiceOrder Start Work failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The ServiceOrder could not start work.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> GetPickupPreviewAsync(
        long serviceOrderId,
        IServiceOrderPickupPreviewQueryHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await handler.HandleAsync(serviceOrderId, cancellationToken));
        }
        catch (ServiceOrderPickupException exception)
        {
            return Results.Json(new { code = exception.Code, message = exception.Message }, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderPickupPreview").LogError(exception,
                "ServiceOrder Pickup preview failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The ServiceOrder Pickup preview could not be retrieved.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> PickUpAsync(
        long serviceOrderId,
        PickUpServiceOrderHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderPickupCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);
        if (!Guid.TryParse(idempotencyKey, out var key) || key == Guid.Empty)
            return Results.Json(new { code = "invalid_request", message = "A valid UUID Idempotency-Key header is required." }, statusCode: 400);

        var usage = new List<ServiceOrderPickupPartUsage>();
        foreach (var item in request.PartUsage ?? [])
        {
            if (!long.TryParse(item.ReservationLineId, NumberStyles.None, CultureInfo.InvariantCulture, out var lineId) ||
                lineId <= 0 || item.UsedQuantity < 0)
                return Results.Json(new { code = "validation_failed", message = "Each PartUsage item requires a positive ReservationLineId and a non-negative UsedQuantity." }, statusCode: 422);
            usage.Add(new ServiceOrderPickupPartUsage(lineId, item.UsedQuantity));
        }

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new PickUpServiceOrderCommand(serviceOrderId, usage, credentials, key),
                cancellationToken);
            return Results.Ok(result);
        }
        catch (ServiceOrderPickupException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.StatusCode == 500) body["traceId"] = context.TraceIdentifier;
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderPickup").LogError(exception,
                "ServiceOrder Pickup failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The ServiceOrder could not be picked up.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> MarkFixedAsync(
        long serviceOrderId,
        MarkServiceOrderFixedHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderMarkFixedCommandHandler handler,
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
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new MarkServiceOrderFixedCommand(serviceOrderId, credentials, key),
                cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (ServiceOrderMarkFixedException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.StatusCode == 500) body["traceId"] = context.TraceIdentifier;
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderMarkFixed").LogError(exception,
                "ServiceOrder Mark Fixed failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The ServiceOrder could not be marked fixed.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> MarkNotFixedAsync(
        long serviceOrderId,
        MarkServiceOrderNotFixedHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderMarkNotFixedCommandHandler handler,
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
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new MarkServiceOrderNotFixedCommand(serviceOrderId, credentials, key),
                cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (ServiceOrderMarkNotFixedException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.Errors.Count > 0)
                body["errors"] = exception.Errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }).ToArray();
            if (exception.StatusCode == 500) body["traceId"] = context.TraceIdentifier;
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderMarkNotFixed").LogError(exception,
                "ServiceOrder Mark Not Fixed failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The ServiceOrder could not be marked not fixed.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }


    private static Task<IResult> AwaitingPartsAsync(
        long serviceOrderId,
        ServiceOrderLifecycleHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderPartsLifecycleCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken) =>
        ChangePartsLifecycleAsync(serviceOrderId, "AWAITING_PARTS", request, idempotencyKey,
            handler, context, loggerFactory, cancellationToken);

    private static Task<IResult> ResumeAsync(
        long serviceOrderId,
        ServiceOrderLifecycleHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderPartsLifecycleCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken) =>
        ChangePartsLifecycleAsync(serviceOrderId, "IN_PROGRESS", request, idempotencyKey,
            handler, context, loggerFactory, cancellationToken);

    private static async Task<IResult> ChangePartsLifecycleAsync(
        long serviceOrderId,
        string targetStatus,
        ServiceOrderLifecycleHttpRequest? request,
        string? idempotencyKey,
        IServiceOrderPartsLifecycleCommandHandler handler,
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
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new ChangeServiceOrderPartsLifecycleCommand(serviceOrderId, targetStatus, credentials, key),
                cancellationToken);
            return Results.Json(result, statusCode: 200);
        }
        catch (ServiceOrderPartsLifecycleException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.StatusCode == 500) body["traceId"] = context.TraceIdentifier;
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderPartsLifecycle").LogError(exception,
                "ServiceOrder parts lifecycle transition failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The ServiceOrder status could not be changed.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }

    private static async Task<IResult> RecordDiagnosisAsync(
        long serviceOrderId,
        RecordServiceOrderDiagnosisHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderDiagnosisCommandHandler handler,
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
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new RecordServiceOrderDiagnosisCommand(serviceOrderId, credentials, request.Description, key),
                cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (ServiceOrderDiagnosisException exception)
        {
            var body = new Dictionary<string, object?> { ["code"] = exception.Code, ["message"] = exception.Message };
            if (exception.Errors.Count > 0)
                body["errors"] = exception.Errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }).ToArray();
            if (exception.StatusCode == 500) body["traceId"] = context.TraceIdentifier;
            return Results.Json(body, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderDiagnosis").LogError(exception,
                "ServiceOrder diagnosis failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new { code = "internal_error", message = "The diagnosis could not be recorded.", traceId = context.TraceIdentifier }, statusCode: 500);
        }
    }


    private static async Task<IResult> CancelAsync(
        long serviceOrderId,
        CancelServiceOrderHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IServiceOrderCancellationCommandHandler handler,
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
            : new PcHouseStore.Application.Security.EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(
                new CancelServiceOrderCommand(serviceOrderId, credentials, key), cancellationToken);
            return Results.Json(result.Resource, statusCode: result.StatusCode);
        }
        catch (ServiceOrderCancellationException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ServiceOrderCancellation").LogError(exception,
                "ServiceOrder cancellation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The ServiceOrder could not be cancelled.");
        }
    }

    private static bool TryParseId(string? value, out long id) =>
        long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out id) && id > 0;

    private static IResult Error(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        IReadOnlyList<ServiceOrderCreationValidationError>? errors = null)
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

    private static IResult Error(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        IReadOnlyList<ServiceOrderHistoryValidationError> errors)
    {
        var body = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["message"] = message
        };
        if (errors.Count > 0)
            body["errors"] = errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }).ToArray();
        if (statusCode == 500) body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }
}

public sealed record EditServiceOrderHttpRequest(
    string? DeviceId, NewServiceOrderDeviceHttpRequest? NewDevice, IReadOnlyList<string>? FaultIds,
    IReadOnlyList<EditServiceOrderLineHttpRequest?>? Lines, int? BadSector, string? Note,
    string? EmployeeCode, string? EmployeePassword);

public sealed record EditServiceOrderLineHttpRequest(
    string? Id, string? CatalogItemId, int Quantity, decimal UnitPrice, decimal Discount = 0m);

public sealed record CreateServiceOrderHttpRequest(
    string? CustomerId,
    string? DeviceId,
    NewServiceOrderDeviceHttpRequest? NewDevice,
    IReadOnlyList<string>? FaultIds,
    IReadOnlyList<CreateServiceOrderLineHttpRequest>? Lines,
    int? BadSector,
    string? InitialNote,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record NewServiceOrderDeviceHttpRequest(string? Brand, string? Model, string? SerialNumber);
public sealed record CreateServiceOrderLineHttpRequest(string? CatalogueItemId, int Quantity, decimal Discount = 0m);

public sealed record AddServiceOrderHistoryNoteHttpRequest(string? EmployeeCode, string? EmployeePassword, string? Description);

public sealed record StartServiceOrderWorkHttpRequest(string? EmployeeCode, string? EmployeePassword);

public sealed record RecordServiceOrderDiagnosisHttpRequest(string? EmployeeCode, string? EmployeePassword, string? Description);

public sealed record PickUpServiceOrderHttpRequest(
    string? EmployeeCode,
    string? EmployeePassword,
    IReadOnlyList<ServiceOrderPickupPartUsageHttpRequest>? PartUsage);

public sealed record ServiceOrderPickupPartUsageHttpRequest(string? ReservationLineId, int UsedQuantity);

public sealed record MarkServiceOrderNotFixedHttpRequest(string? EmployeeCode, string? EmployeePassword);

public sealed record MarkServiceOrderFixedHttpRequest(string? EmployeeCode, string? EmployeePassword);

public sealed record CancelServiceOrderHttpRequest(string? EmployeeCode, string? EmployeePassword);


public sealed record ServiceOrderLifecycleHttpRequest(string? EmployeeCode, string? EmployeePassword);

public sealed record RecordServiceOrderPaymentHttpRequest(
    IReadOnlyList<RecordServiceOrderPaymentAllocationHttpRequest?>? Allocations,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record RecordServiceOrderPaymentAllocationHttpRequest(
    string? PaymentMethodCode,
    decimal AmountApplied,
    decimal? AmountTendered,
    decimal? ChangeAmount,
    string? ProviderReference);

public sealed record CreateServiceDepositHttpRequest(
    string? Purpose,
    decimal TargetAmount,
    string? TermsSnapshot,
    string? Notes,
    DateTime? ValidUntil,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ApplyServiceDepositHttpRequest(
    string? ServiceOrderItemId,
    decimal AmountApplied,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ForfeitServiceDepositHttpRequest(
    decimal Amount,
    string? Reason,
    string? EvidenceReference,
    string? EmployeeCode,
    string? EmployeePassword);
