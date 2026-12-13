using System.Globalization;
using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class PartsToBuyEndpoints
{
    public static IEndpointRouteBuilder MapPartsToBuyEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/v1/parts-to-buy").RequireAuthorization("ShopApi");
        group.MapGet("", ListAsync);
        group.MapPost("/manual-entries", CreateManualEntryAsync);
        group.MapPut("/manual-entries/{entryId:long}", UpdateManualEntryAsync);
        group.MapPost("/manual-entries/{entryId:long}/removals", DeleteManualEntryAsync);
        return routes;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        IPartsToBuyQueryHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var searchValues = context.Request.Query["search"];
        if (searchValues.Count > 1)
            return Results.Json(new
            {
                code = "validation_failed",
                message = "search must be supplied once."
            }, statusCode: 400);

        try
        {
            var result = await handler.HandleAsync(
                new PartsToBuyQuery(searchValues.Count == 0 ? null : searchValues[0]),
                cancellationToken);
            return Results.Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Json(new
            {
                code = "shop_session_required",
                message = "An authenticated ShopSession is required."
            }, statusCode: 401);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("PartsToBuyQuery").LogError(exception,
                "Parts to Buy query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "Parts to Buy could not be retrieved.",
                traceId = context.TraceIdentifier
            }, statusCode: 500);
        }
    }

    private static async Task<IResult> CreateManualEntryAsync(
        ManualPartsToBuyEntryHttpRequest? request,
        IManualPartsToBuyEntryCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!TryParseProductId(request.ProductCatalogItemId, out var productId))
            return Error(context, 400, "invalid_request", "ProductCatalogItemId must be a positive decimal identifier.");

        try
        {
            var result = await handler.CreateAsync(new CreateManualPartsToBuyEntryCommand(
                productId, request.Description, request.Quantity ?? 1,
                request.ReferenceUrls, Credentials(request.EmployeeCode, request.EmployeePassword)),
                cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (ManualPartsToBuyEntryException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ManualPartsToBuyEntry").LogError(exception,
                "Manual Parts to Buy entry creation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The manual Parts to Buy entry could not be created.");
        }
    }

    private static async Task<IResult> UpdateManualEntryAsync(
        long entryId,
        ManualPartsToBuyEntryHttpRequest? request,
        IManualPartsToBuyEntryCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");
        if (!TryParseProductId(request.ProductCatalogItemId, out var productId))
            return Error(context, 400, "invalid_request", "ProductCatalogItemId must be a positive decimal identifier.");

        try
        {
            var result = await handler.UpdateAsync(new UpdateManualPartsToBuyEntryCommand(
                entryId, productId, request.Description, request.Quantity ?? 0,
                request.ReferenceUrls, Credentials(request.EmployeeCode, request.EmployeePassword)),
                cancellationToken);
            return Results.Ok(result);
        }
        catch (ManualPartsToBuyEntryException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ManualPartsToBuyEntry").LogError(exception,
                "Manual Parts to Buy entry update failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The manual Parts to Buy entry could not be updated.");
        }
    }

    private static async Task<IResult> DeleteManualEntryAsync(
        long entryId,
        ManualPartsToBuyEntryDeleteHttpRequest? request,
        IManualPartsToBuyEntryCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Error(context, 400, "invalid_request", "A request body is required.");

        try
        {
            await handler.DeleteAsync(new DeleteManualPartsToBuyEntryCommand(
                entryId, Credentials(request.EmployeeCode, request.EmployeePassword)),
                cancellationToken);
            return Results.NoContent();
        }
        catch (ManualPartsToBuyEntryException exception)
        {
            return Error(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("ManualPartsToBuyEntry").LogError(exception,
                "Manual Parts to Buy entry deletion failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Error(context, 500, "internal_error", "The manual Parts to Buy entry could not be deleted.");
        }
    }

    private static bool TryParseProductId(string? value, out long? productId)
    {
        productId = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            return false;
        productId = parsed;
        return true;
    }

    private static EmployeeCredentialChallenge? Credentials(string? employeeCode, string? employeePassword) =>
        employeeCode is null || employeePassword is null
            ? null
            : new EmployeeCredentialChallenge(employeeCode, employeePassword);

    private static IResult Error(HttpContext context, int statusCode, string code, string message)
    {
        var body = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["message"] = message
        };
        if (statusCode == 500) body["traceId"] = context.TraceIdentifier;
        return Results.Json(body, statusCode: statusCode);
    }
}

public sealed record ManualPartsToBuyEntryHttpRequest(
    string? ProductCatalogItemId,
    string? Description,
    int? Quantity,
    string[]? ReferenceUrls,
    string? EmployeeCode,
    string? EmployeePassword);

public sealed record ManualPartsToBuyEntryDeleteHttpRequest(
    string? EmployeeCode,
    string? EmployeePassword);
