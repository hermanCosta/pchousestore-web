using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Refurbished.Registration;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class RefurbishedUnitEndpoints
{
    public static IEndpointRouteBuilder MapRefurbishedUnitEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/v1/refurbished-units", RegisterAsync).RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRefurbishedUnitHttpRequest? request,
        IRefurbishedUnitRegistrationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Problem(context, 400, "invalid_request", "A request body is required.");

        var attributes = request.Attributes?.Select(x => x is null ? null :
            new RefurbishedUnitAttributeInput(x.DefinitionId, x.TextValue, x.NumberValue, x.BooleanValue, x.DateValue, x.OptionValue)).ToArray();
        if (attributes is not null && attributes.Any(x => x is null))
            return Problem(context, 400, "invalid_request", "Attribute entries cannot be null.");

        var accessories = request.Accessories?.Select(x => x is null ? null :
            new RefurbishedUnitAccessoryInput(x.Name ?? string.Empty, x.Status ?? string.Empty, x.Notes)).ToArray();
        if (accessories is not null && accessories.Any(x => x is null))
            return Problem(context, 400, "invalid_request", "Accessory entries cannot be null.");

        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null
            : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);

        try
        {
            var result = await handler.HandleAsync(new RegisterRefurbishedUnitCommand(
                request.ProductCatalogItemId,
                request.ConditionGradeId,
                request.Brand ?? string.Empty,
                request.Model ?? string.Empty,
                request.ManufacturerName,
                request.SerialNumber,
                request.AcquisitionDate,
                request.AcquisitionCost,
                request.SalePrice,
                request.AcquisitionSource,
                request.AcquisitionReference,
                request.AcquisitionNotes,
                request.Description,
                request.KnownCosmeticDefects,
                attributes!,
                accessories!,
                credentials), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (RefurbishedUnitRegistrationException exception)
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
            loggerFactory.CreateLogger("RefurbishedUnit").LogError(exception,
                "RefurbishedUnit registration failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Problem(context, 500, "internal_error", "The RefurbishedUnit could not be registered.");
        }
    }

    private static IResult Problem(HttpContext context, int status, string code, string detail) =>
        Results.Problem(statusCode: status, title: code, detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code, ["traceId"] = context.TraceIdentifier });
}

public sealed record RegisterRefurbishedUnitHttpRequest(
    long ProductCatalogItemId,
    long ConditionGradeId,
    string? Brand,
    string? Model,
    string? ManufacturerName,
    string? SerialNumber,
    DateOnly AcquisitionDate,
    decimal AcquisitionCost,
    decimal SalePrice,
    string? AcquisitionSource,
    string? AcquisitionReference,
    string? AcquisitionNotes,
    string? Description,
    string? KnownCosmeticDefects,
    IReadOnlyList<RefurbishedUnitAttributeHttpRequest?>? Attributes,
    IReadOnlyList<RefurbishedUnitAccessoryHttpRequest?>? Accessories,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record RefurbishedUnitAttributeHttpRequest(
    long DefinitionId,
    string? TextValue,
    decimal? NumberValue,
    bool? BooleanValue,
    DateOnly? DateValue,
    string? OptionValue);

public sealed record RefurbishedUnitAccessoryHttpRequest(string? Name, string? Status, string? Notes);
