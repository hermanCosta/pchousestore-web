using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Api;

public static class DeviceEndpoints
{
    public static IEndpointRouteBuilder MapDeviceEndpoints(
        this IEndpointRouteBuilder routes)
    {
        routes.MapGroup("/api/v1/devices")
            .RequireAuthorization("ShopApi")
            .MapPost("/queries", SearchAsync);
        return routes;
    }

    private static async Task<IResult> SearchAsync(
        DirectoryQuery request,
        ClaimsPrincipal user,
        PcHouseStoreDbContext db,
        CancellationToken cancellationToken)
    {
        if (request.Page < 1 || request.PageSize is < 1 or > 100 ||
            (request.Search?.Length ?? 0) > 200)
            return Results.Json(new
            {
                code = "invalid_request",
                message = "Search text must be 200 characters or fewer, page must be positive, " +
                    "and pageSize must be between 1 and 100."
            }, statusCode: StatusCodes.Status400BadRequest);

        if (!long.TryParse(
            user.FindFirstValue("company_id"),
            out var companyId))
            return Results.Json(
                new { code = "shop_session_required", message = "An authenticated ShopSession is required." },
                statusCode: StatusCodes.Status401Unauthorized);

        var query = db.Devices.AsNoTracking()
            .Where(device => device.CompanyId == companyId &&
                (request.IncludeInactive || device.IsActive));

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLowerInvariant();
            query = query.Where(device =>
                device.Brand.ToLower().Contains(term) ||
                device.Model.ToLower().Contains(term) ||
                device.SerialNumber.ToLower().Contains(term));
        }

        var total = await query.CountAsync(cancellationToken);
        var devices = await query
            .OrderBy(device => device.Brand)
            .ThenBy(device => device.Model)
            .ThenBy(device => device.SerialNumber)
            .ThenBy(device => device.Id)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(device => new DeviceDirectoryItem(
                device.Id.ToString(),
                device.Brand,
                device.Model,
                device.SerialNumber,
                device.IsActive))
            .ToListAsync(cancellationToken);

        return Results.Ok(new PageResponse<DeviceDirectoryItem>(
            devices, total, request.Page, request.PageSize));
    }
}

public sealed record DeviceDirectoryItem(
    string Id,
    string Brand,
    string Model,
    string SerialNumber,
    bool IsActive);
