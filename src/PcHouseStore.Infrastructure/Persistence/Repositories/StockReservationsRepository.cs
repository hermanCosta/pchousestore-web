using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Stock.Reporting;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockReservationsRepository(PcHouseStoreDbContext dbContext)
    : IStockReservationsRepository
{
    public async Task<StockReservationsResponseDto> ListAsync(
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));

        var query =
            from line in dbContext.InventoryReservationLines.AsNoTracking()
            join reservation in dbContext.InventoryReservations.AsNoTracking()
                on new { Id = line.ReservationId, line.CompanyId, line.ShopId }
                equals new { Id = reservation.Id, reservation.CompanyId, reservation.ShopId }
            join product in dbContext.CatalogItems.AsNoTracking()
                on new { Id = line.ProductCatalogItemId, line.CompanyId }
                equals new { Id = product.Id, product.CompanyId }
            join serviceOrder in dbContext.ServiceOrders.AsNoTracking()
                on new { Id = line.ServiceOrderId, line.CompanyId, line.ShopId }
                equals new { Id = (long?)serviceOrder.Id, serviceOrder.CompanyId, serviceOrder.ShopId }
                into serviceOrders
            from serviceOrder in serviceOrders.DefaultIfEmpty()
            join sale in dbContext.Sales.AsNoTracking()
                on new { Id = line.SaleId, line.CompanyId, line.ShopId }
                equals new { Id = (long?)sale.Id, sale.CompanyId, sale.ShopId }
                into sales
            from sale in sales.DefaultIfEmpty()
            join refurbishedUnit in dbContext.RefurbishedUnits.AsNoTracking()
                on new { Id = line.RefurbishedUnitId, line.CompanyId }
                equals new { Id = (long?)refurbishedUnit.Id, refurbishedUnit.CompanyId }
                into refurbishedUnits
            from refurbishedUnit in refurbishedUnits.DefaultIfEmpty()
            where line.CompanyId == companyId && line.ShopId == shopId
            orderby reservation.CreatedAt descending, line.Id descending
            select new StockReservationLineDto(
                line.Id.ToString(),
                product.Id.ToString(),
                product.Name,
                product.Sku,
                line.ServiceOrderId.HasValue ? "SERVICE_ORDER" : "SALE",
                line.ServiceOrderId.HasValue
                    ? "SO-" + serviceOrder!.DisplayNumber.ToString()
                    : "SALE-" + line.SaleId!.Value.ToString(),
                reservation.Status,
                reservation.CreatedAt,
                line.QuantityRequested,
                line.QuantityReserved,
                line.QuantityConsumed,
                line.QuantityReversed,
                line.QuantityReleased,
                line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased,
                refurbishedUnit == null ? null : refurbishedUnit.Id.ToString(),
                refurbishedUnit == null ? null : refurbishedUnit.AssetCode);

        var rows = await query.ToListAsync(cancellationToken);
        return new StockReservationsResponseDto(rows);
    }
}
