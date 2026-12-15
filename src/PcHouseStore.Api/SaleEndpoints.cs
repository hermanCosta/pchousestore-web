using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class SaleEndpoints
{
    public static IEndpointRouteBuilder MapSaleEndpoints(this IEndpointRouteBuilder routes)
    {
        var sales = routes.MapGroup("/api/v1/sales").RequireAuthorization("ShopApi");
        sales.MapPost("", CreateAsync);
        return routes;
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

                if (TryParseId(line.CatalogueItemId, out var catalogueItemId))
                    lines.Add(new SaleCreationLine(catalogueItemId, line.Quantity));
                else
                    errors.Add(new($"lines[{index}].catalogueItemId", "invalid_format", "Catalogue item identifier must be a positive decimal identifier."));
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

public sealed record CreateSaleLineHttpRequest(string CatalogueItemId, int Quantity);
