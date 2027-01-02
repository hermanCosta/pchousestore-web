using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PcHouseStore.Application.Refurbished.Images;
using PcHouseStore.Application.Refurbished.Listing;
using PcHouseStore.Application.Refurbished.Details;
using PcHouseStore.Application.Refurbished.Registration;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class RefurbishedUnitEndpoints
{
    public static IEndpointRouteBuilder MapRefurbishedUnitEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/v1/refurbished-units").RequireAuthorization("ShopApi");
        group.MapGet("", ListAsync);
        group.MapGet("/export.csv", ExportCsvAsync);
        group.MapGet("/{refurbishedUnitId:long}", GetDetailsAsync);
        group.MapPost("", RegisterAsync);
        group.MapPost("/{refurbishedUnitId:long}/images", UploadImageAsync)
            .RequireRateLimiting("refurbished-image-upload-concurrency");
        group.MapGet("/{refurbishedUnitId:long}/images/{imageId:long}", GetImageAsync);
        return routes;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        [FromServices] IRefurbishedUnitListQueryHandler handler,
        [FromServices] IShopSessionContext shopSession,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var query = context.Request.Query;
        var errors = new List<RefurbishedUnitListValidationError>();

        string? search = ReadSingleString(query, "search", errors);
        string? gradeCode = ReadSingleString(query, "gradeCode", errors);
        var statusValue = ReadSingleString(query, "status", errors);
        var statuses = statusValue?.Split(',', StringSplitOptions.TrimEntries);
        var sortBy = ReadSingleString(query, "sortBy", errors) ?? "createdAt";
        var sortDirection = ReadSingleString(query, "sortDirection", errors) ?? "desc";

        var page = ReadInt(query, "page", 1, errors);
        var pageSize = ReadInt(query, "pageSize", 25, errors);
        var categoryId = ReadOptionalLong(query, "productCategoryId", errors);
        var productCatalogItemId = ReadOptionalLong(query, "productCatalogItemId", errors);
        var currentShopId = ReadOptionalLong(query, "currentShopId", errors);
        var dateFrom = ReadOptionalDate(query, "acquisitionDateFrom", errors);
        var dateTo = ReadOptionalDate(query, "acquisitionDateTo", errors);
        var excludeLinkedToNonCancelledSale = ReadOptionalBoolean(
            query, "excludeLinkedToNonCancelledSale", errors);

        if (errors.Count > 0)
            return ListProblem(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        try
        {
            currentShopId ??= shopSession.ShopId;
            var result = await handler.HandleAsync(new RefurbishedUnitListQuery(
                search, statuses, categoryId, gradeCode, currentShopId,
                dateFrom, dateTo, page, pageSize, sortBy, sortDirection, productCatalogItemId,
                excludeLinkedToNonCancelledSale), cancellationToken);
            return Results.Ok(result);
        }
        catch (RefurbishedUnitListValidationException exception)
        {
            return ListProblem(context, 400, "validation_failed", exception.Message, exception.Errors);
        }
        catch (UnauthorizedAccessException)
        {
            return Problem(context, 401, "shop_session_required", "A valid authenticated ShopSession is required.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("RefurbishedUnit").LogError(exception,
                "RefurbishedUnit listing failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Problem(context, 500, "internal_error", "The RefurbishedUnit inventory could not be loaded.");
        }
    }

    private static async Task<IResult> ExportCsvAsync(
        HttpContext context,
        [FromServices] IRefurbishedUnitListQueryHandler handler,
        [FromServices] IShopSessionContext shopSession,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var query = context.Request.Query;
        var errors = new List<RefurbishedUnitListValidationError>();
        var search = ReadSingleString(query, "search", errors);
        var gradeCode = ReadSingleString(query, "gradeCode", errors);
        var statusValue = ReadSingleString(query, "status", errors);
        var statuses = statusValue?.Split(',', StringSplitOptions.TrimEntries);
        var sortBy = ReadSingleString(query, "sortBy", errors) ?? "createdAt";
        var sortDirection = ReadSingleString(query, "sortDirection", errors) ?? "desc";
        var categoryId = ReadOptionalLong(query, "productCategoryId", errors);
        var productCatalogItemId = ReadOptionalLong(query, "productCatalogItemId", errors);
        var currentShopId = ReadOptionalLong(query, "currentShopId", errors);
        var dateFrom = ReadOptionalDate(query, "acquisitionDateFrom", errors);
        var dateTo = ReadOptionalDate(query, "acquisitionDateTo", errors);
        var excludeLinked = ReadOptionalBoolean(query, "excludeLinkedToNonCancelledSale", errors);
        if (errors.Count > 0)
            return ListProblem(context, 400, "validation_failed", "One or more query parameters are invalid.", errors);

        try
        {
            currentShopId ??= shopSession.ShopId;
            const int pageSize = 100;
            var rows = new List<RefurbishedUnitListItemDto>();
            var page = 1;
            long totalItems = 0;
            do
            {
                var result = await handler.HandleAsync(new RefurbishedUnitListQuery(
                    search, statuses, categoryId, gradeCode, currentShopId, dateFrom, dateTo,
                    page, pageSize, sortBy, sortDirection, productCatalogItemId, excludeLinked),
                    cancellationToken);
                if (page == 1) totalItems = result.TotalItems;
                rows.AddRange(result.Items);
                page++;
            }
            while (rows.Count < totalItems);

            var csv = new StringBuilder();
            csv.AppendLine("Asset code,Category,Brand,Model,Manufacturer,Serial number,Grade,Grade name,Status,Functional test,Shop,Acquisition date,Acquisition cost,Sale price,Created at (UTC)");
            foreach (var item in rows)
            {
                AppendCsvRow(csv,
                    item.AssetCode, item.ProductCategory, item.Brand, item.Model,
                    item.ManufacturerName, item.SerialNumber, item.GradeCode, item.GradeName,
                    item.Status, item.FunctionalTestStatus, item.CurrentShopName,
                    item.AcquisitionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    item.AcquisitionCost.ToString("0.00", CultureInfo.InvariantCulture),
                    item.SalePrice.ToString("0.00", CultureInfo.InvariantCulture),
                    item.CreatedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            }

            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(csv.ToString());
            var filename = $"refurbished-inventory-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
            return Results.File(bytes, "text/csv; charset=utf-8", filename);
        }
        catch (RefurbishedUnitListValidationException exception)
        {
            return ListProblem(context, 400, "validation_failed", exception.Message, exception.Errors);
        }
        catch (UnauthorizedAccessException)
        {
            return Problem(context, 401, "shop_session_required", "A valid authenticated ShopSession is required.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("RefurbishedUnit").LogError(exception,
                "RefurbishedUnit CSV export failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Problem(context, 500, "internal_error", "The RefurbishedUnit inventory export could not be generated.");
        }
    }

    private static void AppendCsvRow(StringBuilder csv, params string?[] values)
    {
        csv.AppendLine(string.Join(",", values.Select(EscapeCsvField)));
    }

    private static string EscapeCsvField(string? value)
    {
        var safe = value ?? string.Empty;
        if (safe.Length > 0 && safe[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            safe = "'" + safe;
        return "\"" + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static string? ReadSingleString(
        IQueryCollection query,
        string key,
        ICollection<RefurbishedUnitListValidationError> errors)
    {
        if (query[key].Count > 1)
        {
            errors.Add(new(key, "single_value_required", $"{key} must be supplied once."));
            return null;
        }
        return query[key].Count == 1 ? query[key][0] : null;
    }

    private static int ReadInt(
        IQueryCollection query,
        string key,
        int defaultValue,
        ICollection<RefurbishedUnitListValidationError> errors)
    {
        var value = ReadSingleString(query, key, errors);
        if (value is null) return defaultValue;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        errors.Add(new(key, "invalid_integer", $"{key} must be a positive integer."));
        return defaultValue;
    }

    private static long? ReadOptionalLong(
        IQueryCollection query,
        string key,
        ICollection<RefurbishedUnitListValidationError> errors)
    {
        var value = ReadSingleString(query, key, errors);
        if (value is null) return null;
        if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        errors.Add(new(key, "invalid_integer", $"{key} must be a positive integer."));
        return null;
    }

    private static bool ReadOptionalBoolean(
        IQueryCollection query,
        string key,
        ICollection<RefurbishedUnitListValidationError> errors)
    {
        var value = ReadSingleString(query, key, errors);
        if (value is null) return false;
        if (bool.TryParse(value, out var parsed)) return parsed;
        errors.Add(new(key, "invalid_boolean", $"{key} must be true or false."));
        return false;
    }

    private static DateOnly? ReadOptionalDate(
        IQueryCollection query,
        string key,
        ICollection<RefurbishedUnitListValidationError> errors)
    {
        var value = ReadSingleString(query, key, errors);
        if (value is null) return null;
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return parsed;
        errors.Add(new(key, "invalid_date", $"{key} must use yyyy-MM-dd format."));
        return null;
    }

    private static IResult ListProblem(
        HttpContext context,
        int status,
        string code,
        string detail,
        IEnumerable<RefurbishedUnitListValidationError> errors) =>
        Results.Json(new
        {
            code,
            message = detail,
            errors = errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message }),
            traceId = context.TraceIdentifier
        }, statusCode: status);

    private static async Task<IResult> GetDetailsAsync(
        long refurbishedUnitId,
        [FromServices] IRefurbishedUnitDetailsQueryHandler handler,
        HttpContext context,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (refurbishedUnitId <= 0)
            return Problem(context, 400, "invalid_refurbished_unit_id", "A positive RefurbishedUnit identifier is required.");
        try
        {
            var result = await handler.HandleAsync(refurbishedUnitId, cancellationToken);
            return result is null
                ? Problem(context, 404, "refurbished_unit_not_found", "The RefurbishedUnit was not found in the active Company.")
                : Results.Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Problem(context, 401, "shop_session_required", "A valid authenticated ShopSession is required.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("RefurbishedUnit").LogError(exception,
                "RefurbishedUnit details query failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Problem(context, 500, "internal_error", "The RefurbishedUnit details could not be loaded.");
        }
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRefurbishedUnitHttpRequest? request,
        [FromServices] IRefurbishedUnitRegistrationCommandHandler handler,
        HttpContext context,
        [FromServices] ILoggerFactory loggerFactory,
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
                request.ProductCatalogItemId, request.ConditionGradeId, request.Brand ?? string.Empty,
                request.Model ?? string.Empty, request.ManufacturerName, request.SerialNumber,
                request.AcquisitionDate, request.AcquisitionCost, request.SalePrice,
                request.AcquisitionSource, request.AcquisitionReference, request.AcquisitionNotes,
                request.Description, request.KnownCosmeticDefects, attributes?.Select(x => x!).ToArray(), accessories?.Select(x => x!).ToArray(), credentials), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (RefurbishedUnitRegistrationException exception)
        {
            return Results.Json(new
            {
                code = exception.Code,
                message = exception.Message,
                errors = exception.Errors.Select(error => new { field = error.Field, code = error.Code, message = error.Message })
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

    private static async Task<IResult> UploadImageAsync(
        long refurbishedUnitId, HttpContext context,
        [FromServices] IRefurbishedUnitImageUploadCommandHandler handler, [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var maximumRequestBytes = RefurbishedUnitImageUploadLimits.MaximumRequestBytes;
        if (context.Request.ContentLength is long contentLength && contentLength > maximumRequestBytes)
            return Problem(context, 413, "file_too_large", "The image upload must not exceed 5 MB.");
        try
        {
            if (!context.Request.HasFormContentType)
                return Problem(context, 400, "multipart_required", "A multipart/form-data request is required.");

            RefurbishedUnitImageUploadLimits.ConfigureMultipartRequest(context);

            var form = await context.Request.ReadFormAsync(cancellationToken);
            if (form.Files.Count != 1)
                return Problem(context, 400, "single_image_required", "Upload exactly one image file.");
            var file = form.Files[0];
            if (file.Length <= 0 || file.Length > RefurbishedUnitImageUploadValidator.MaximumUploadBytes)
                return Problem(context, file.Length > RefurbishedUnitImageUploadValidator.MaximumUploadBytes ? 413 : 400,
                    file.Length > RefurbishedUnitImageUploadValidator.MaximumUploadBytes ? "file_too_large" : "empty_file",
                    "The image file must contain between 1 byte and 5 MB.");
            var content = GC.AllocateUninitializedArray<byte>((int)file.Length);
            await using (var stream = file.OpenReadStream())
            {
                try
                {
                    await stream.ReadExactlyAsync(content.AsMemory(), cancellationToken);
                }
                catch (EndOfStreamException)
                {
                    return Problem(context, 400, "invalid_upload", "The uploaded image could not be read completely.");
                }

                var extraByte = new byte[1];
                if (await stream.ReadAsync(extraByte.AsMemory(), cancellationToken) != 0)
                    return Problem(context, 400, "invalid_upload", "The uploaded image length does not match its multipart declaration.");
            }

            var employeeCode = form["employeeCode"].ToString();
            var employeePassword = form["employeePassword"].ToString();
            var result = await handler.HandleAsync(new UploadRefurbishedUnitImageCommand(
                refurbishedUnitId, content,
                string.IsNullOrWhiteSpace(employeeCode) || string.IsNullOrWhiteSpace(employeePassword)
                    ? null : new EmployeeCredentialChallenge(employeeCode, employeePassword)), cancellationToken);
            return Results.Json(result, statusCode: 201);
        }
        catch (RefurbishedUnitImageUploadException exception)
        {
            return Results.Json(new { code = exception.Code, message = exception.Message }, statusCode: exception.StatusCode);
        }
        catch (InvalidDataException)
        {
            return Problem(context, 413, "multipart_limits_exceeded",
                "The multipart image request exceeds the permitted upload limits.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("RefurbishedUnitImages").LogError(exception,
                "RefurbishedUnit image upload failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Problem(context, 500, "internal_error", "The RefurbishedUnit image could not be uploaded.");
        }
    }
    private static async Task<IResult> GetImageAsync(
        long refurbishedUnitId, long imageId, HttpContext context,
        [FromServices] IRefurbishedUnitImageQueryHandler handler, [FromServices] ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (refurbishedUnitId <= 0 || imageId <= 0)
            return Problem(context, 400, "invalid_image_reference", "Valid unit and image identifiers are required.");
        var representation = context.Request.Query["representation"].ToString();
        if (string.IsNullOrWhiteSpace(representation)) representation = "processed";
        if (!string.Equals(representation, "processed", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(representation, "original", StringComparison.OrdinalIgnoreCase))
            return Problem(context, 400, "invalid_image_representation", "Representation must be processed or original.");
        var employeeCode = context.Request.Headers["X-Employee-Code"].ToString();
        var employeePassword = context.Request.Headers["X-Employee-Password"].ToString();
        try
        {
            var image = await handler.HandleAsync(new GetRefurbishedUnitImageQuery(
                refurbishedUnitId, imageId, string.Equals(representation, "original", StringComparison.OrdinalIgnoreCase),
                new EmployeeCredentialChallenge(employeeCode, employeePassword)), cancellationToken);
            if (image is null) return Problem(context, 404, "image_not_found", "The image was not found in the active Shop.");
            context.Response.Headers.CacheControl = "private, no-store, max-age=0";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers.Expires = "0";
            context.Response.Headers.ETag = $"\"{Convert.ToHexString(image.Sha256).ToLowerInvariant()}\"";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(image.Content, image.ContentType, enableRangeProcessing: false);
        }
        catch (RefurbishedUnitImageQueryException exception)
        {
            return Problem(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("RefurbishedUnitImages").LogError(exception,
                "RefurbishedUnit image retrieval failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Problem(context, 500, "internal_error", "The RefurbishedUnit image could not be retrieved.");
        }
    }
    private static IResult Problem(HttpContext context, int status, string code, string detail) =>
        Results.Problem(statusCode: status, title: code, detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code, ["traceId"] = context.TraceIdentifier });
}

public sealed record RegisterRefurbishedUnitHttpRequest(
    long ProductCatalogItemId, long ConditionGradeId, string? Brand, string? Model,
    string? ManufacturerName, string? SerialNumber, DateOnly AcquisitionDate,
    decimal AcquisitionCost, decimal SalePrice, string? AcquisitionSource,
    string? AcquisitionReference, string? AcquisitionNotes, string? Description,
    string? KnownCosmeticDefects, IReadOnlyList<RefurbishedUnitAttributeHttpRequest?>? Attributes,
    IReadOnlyList<RefurbishedUnitAccessoryHttpRequest?>? Accessories, string? EmployeeCode, string? EmployeePassword);

public sealed record RefurbishedUnitAttributeHttpRequest(
    long DefinitionId, string? TextValue, decimal? NumberValue, bool? BooleanValue, DateOnly? DateValue, string? OptionValue);

public sealed record RefurbishedUnitAccessoryHttpRequest(string? Name, string? Status, string? Notes);
