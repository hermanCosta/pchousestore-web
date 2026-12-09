using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Api;

public static class ServiceOrderEndpoints
{
    public static IEndpointRouteBuilder MapServiceOrderEndpoints(this IEndpointRouteBuilder routes)
    {
        var serviceOrders = routes.MapGroup("/api/v1/service-orders").RequireAuthorization("ShopApi");
        serviceOrders.MapPost("", CreateAsync);
        return routes;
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
}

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
