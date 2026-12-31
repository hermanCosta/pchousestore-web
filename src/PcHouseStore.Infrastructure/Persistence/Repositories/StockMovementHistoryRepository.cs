using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Stock.Reporting;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockMovementHistoryRepository(PcHouseStoreDbContext dbContext)
    : IStockMovementHistoryRepository
{
    public async Task<StockMovementHistoryPageDto> ListAsync(
        long companyId,
        long shopId,
        StockMovementHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));

        var shopTimeZoneId = await dbContext.Shops.AsNoTracking()
            .Where(shop => shop.Id == shopId && shop.CompanyId == companyId)
            .Select(shop => shop.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        if (shopTimeZoneId is null)
            throw new UnauthorizedAccessException("The active Shop is unavailable.");

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(shopTimeZoneId);
        DateTime? fromUtc = query.FromDate.HasValue
            ? ToUtc(query.FromDate.Value, timeZone)
            : null;
        DateTime? toUtcExclusive = query.ToDate.HasValue && query.ToDate.Value < DateOnly.MaxValue
            ? ToUtc(query.ToDate.Value.AddDays(1), timeZone)
            : null;

        var movements =
            from movement in dbContext.InventoryMovements.AsNoTracking()
            join product in dbContext.CatalogItems.AsNoTracking()
                on new { Id = movement.ProductCatalogItemId, movement.CompanyId }
                equals new { Id = product.Id, product.CompanyId }
            join employee in dbContext.Employees.AsNoTracking()
                on new { Id = movement.EmployeeId, movement.CompanyId }
                equals new { Id = employee.Id, employee.CompanyId }
            where movement.CompanyId == companyId && movement.ShopId == shopId &&
                  product.IsQuantityTrackedProduct
            select new { movement, product, employee };

        if (query.ProductId.HasValue)
            movements = movements.Where(row => row.movement.ProductCatalogItemId == query.ProductId.Value);
        if (query.MovementKind is not null)
            movements = movements.Where(row => row.movement.MovementKind == query.MovementKind);
        if (fromUtc.HasValue)
            movements = movements.Where(row => row.movement.OccurredAt >= fromUtc.Value);
        if (toUtcExclusive.HasValue)
            movements = movements.Where(row => row.movement.OccurredAt < toUtcExclusive.Value);

        var totalCount = await movements.CountAsync(cancellationToken);
        var rows = await movements
            .OrderByDescending(row => row.movement.OccurredAt)
            .ThenByDescending(row => row.movement.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(row => new StockMovementHistoryItemDto(
                row.movement.Id.ToString(),
                row.movement.OccurredAt,
                row.product.Id.ToString(),
                row.product.Name,
                row.product.Sku,
                row.movement.MovementKind,
                row.movement.QuantityDelta,
                row.employee.EmployeeCode,
                row.movement.Reason,
                row.movement.InventoryReservationLineId.HasValue
                    ? row.movement.InventoryReservationLineId.Value.ToString()
                    : null,
                row.movement.SaleId.HasValue ? row.movement.SaleId.Value.ToString() : null,
                row.movement.SaleItemId.HasValue ? row.movement.SaleItemId.Value.ToString() : null,
                row.movement.StockReturnLineId.HasValue
                    ? row.movement.StockReturnLineId.Value.ToString()
                    : null))
            .ToListAsync(cancellationToken);

        return new StockMovementHistoryPageDto(
            rows,
            query.Page,
            query.PageSize,
            totalCount,
            (long)query.Page * query.PageSize < totalCount);
    }

    private static DateTime ToUtc(DateOnly date, TimeZoneInfo timeZone)
    {
        var localMidnight = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localMidnight, timeZone);
    }
}
