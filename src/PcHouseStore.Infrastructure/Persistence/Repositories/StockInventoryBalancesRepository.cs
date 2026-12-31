using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Stock.Reporting;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockInventoryBalancesRepository(PcHouseStoreDbContext dbContext)
    : IStockInventoryBalancesRepository
{
    public async Task<StockInventoryBalancesResponseDto> ListAsync(
        long companyId,
        long shopId,
        StockInventoryBalancesQuery query,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));

        var inventoryRows =
            from product in dbContext.CatalogItems.AsNoTracking()
            where product.CompanyId == companyId &&
                  product.IsActive &&
                  product.IsQuantityTrackedProduct
            join inventory in dbContext.ShopInventories.AsNoTracking().Where(item =>
                    item.CompanyId == companyId &&
                    item.ShopId == shopId &&
                    item.IsQuantityTrackedProduct)
                on new { ProductId = product.Id, product.CompanyId }
                equals new { ProductId = inventory.ProductCatalogItemId, inventory.CompanyId }
                into inventoryGroup
            from inventory in inventoryGroup.DefaultIfEmpty()
            select new
            {
                product.Id,
                product.Name,
                product.Sku,
                QuantityOnHand = inventory == null ? 0 : inventory.QuantityOnHand,
                QuantityReserved = inventory == null ? 0 : inventory.QuantityReserved
            };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLikePattern(query.Search.Trim())}%";
            inventoryRows = inventoryRows.Where(row =>
                EF.Functions.ILike(row.Name, pattern, "\\") ||
                (row.Sku != null && EF.Functions.ILike(row.Sku, pattern, "\\")));
        }

        var rows = await inventoryRows
            .OrderBy(row => row.Name)
            .ThenBy(row => row.Id)
            .Select(row => new StockInventoryBalanceDto(
                row.Id.ToString(),
                row.Name,
                row.Sku,
                row.QuantityOnHand,
                row.QuantityReserved,
                row.QuantityOnHand - row.QuantityReserved,
                row.QuantityReserved > Math.Max(row.QuantityOnHand, 0)
                    ? row.QuantityReserved - Math.Max(row.QuantityOnHand, 0)
                    : 0))
            .ToListAsync(cancellationToken);

        return new StockInventoryBalancesResponseDto(rows);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
