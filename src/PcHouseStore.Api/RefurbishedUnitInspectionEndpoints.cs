using Microsoft.AspNetCore.Mvc;
using PcHouseStore.Application.Refurbished.Inspections;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class RefurbishedUnitInspectionEndpoints
{
    public static IEndpointRouteBuilder MapRefurbishedUnitInspectionEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/v1/refurbished-units/{refurbishedUnitId:long}/inspections", SubmitAsync)
            .RequireAuthorization("ShopApi");
        return routes;
    }

    private static async Task<IResult> SubmitAsync(
        long refurbishedUnitId,
        RefurbishedUnitInspectionHttpRequest? request,
        [FromServices] IRefurbishedUnitInspectionCommandHandler handler,
        HttpContext context,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Problem(statusCode: 400, title: "invalid_request", detail: "A request body is required.");
        if (request.Results?.Any(item => item is null) == true)
            return Results.Json(new
            {
                code = "invalid_request",
                message = "Checklist result entries cannot be null."
            }, statusCode: 400);
        var credentials = request.EmployeeCode is null || request.EmployeePassword is null
            ? null : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword);
        try
        {
            var result = await handler.HandleAsync(new SubmitRefurbishedUnitInspectionCommand(
                refurbishedUnitId, request.ConditionGradeId, request.KnownCosmeticDefects,
                request.Notes, request.Results?.Select(x => new RefurbishedInspectionItemResult(
                    x.ItemId ?? string.Empty, x.Result ?? string.Empty, x.Notes)).ToArray(), credentials), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (RefurbishedUnitInspectionException exception)
        {
            return Results.Json(new
            {
                code = exception.Code,
                message = exception.Message,
                errors = exception.Errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message })
            }, statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("RefurbishedUnit").LogError(exception,
                "RefurbishedUnit inspection submission failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Problem(statusCode: 500, title: "internal_error",
                detail: "The RefurbishedUnit inspection could not be submitted.",
                extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier });
        }
    }
}
public sealed record RefurbishedUnitInspectionHttpRequest(
    long ConditionGradeId, string? KnownCosmeticDefects, string? Notes,
    IReadOnlyList<RefurbishedUnitInspectionItemHttpRequest?>? Results,
    string? EmployeeCode, string? EmployeePassword);
public sealed record RefurbishedUnitInspectionItemHttpRequest(string? ItemId, string? Result, string? Notes);
