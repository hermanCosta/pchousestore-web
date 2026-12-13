using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class PartsToBuyRepository(PcHouseStoreDbContext dbContext) : IPartsToBuyRepository
{
    public async Task<PartsToBuyResponseDto> ListAsync(
        long companyId,
        long shopId,
        PartsToBuyQuery query,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));

        var requirements =
            from requirement in dbContext.ServicePartRequirements.AsNoTracking()
            join order in dbContext.ServiceOrders.AsNoTracking()
                on new { requirement.ServiceOrderId, requirement.CompanyId } equals new { ServiceOrderId = order.Id, order.CompanyId }
            join product in dbContext.CatalogItems.AsNoTracking()
                on new { requirement.ProductCatalogItemId, requirement.CompanyId } equals new { ProductCatalogItemId = product.Id, product.CompanyId }
            where requirement.CompanyId == companyId &&
                  requirement.ShopId == shopId &&
                  requirement.Status != "CANCELLED"
            select new
            {
                Requirement = requirement,
                Order = order,
                Product = product,
                ReservedQuantity = dbContext.InventoryReservationLines
                    .Where(line => line.ServiceOrderItemId == requirement.ServiceOrderItemId &&
                                   line.ServiceOrderId == requirement.ServiceOrderId &&
                                   line.CompanyId == requirement.CompanyId &&
                                   line.ShopId == requirement.ShopId)
                    .Select(line => line.QuantityReserved - line.QuantityConsumed - line.QuantityReleased)
                    .Sum(),
                Inventory = dbContext.ShopInventories
                    .Where(inventory => inventory.ShopId == requirement.ShopId &&
                                        inventory.CompanyId == requirement.CompanyId &&
                                        inventory.ProductCatalogItemId == requirement.ProductCatalogItemId)
                    .Select(inventory => new
                    {
                        inventory.QuantityOnHand,
                        inventory.QuantityReserved
                    })
                    .FirstOrDefault()
            };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLikePattern(query.Search.Trim())}%";
            requirements = requirements.Where(row => EF.Functions.ILike(row.Product.Name, pattern, "\\"));
        }

        var rows = await requirements
            .Select(row => new PartsToBuyRequirementProjection(
                row.Product.Id,
                row.Product.Name,
                row.Order.Id,
                row.Order.DisplayNumber,
                row.Order.CreatedAt,
                row.Requirement.RequiredQuantity,
                row.ReservedQuantity,
                row.Inventory == null
                    ? 0
                    : Math.Max(row.Inventory.QuantityOnHand - row.Inventory.QuantityReserved, 0)))
            .ToListAsync(cancellationToken);

        var groups = rows
            .Select(row => row with
            {
                UncoveredQuantity = Math.Max(row.RequiredQuantity - row.ReservedQuantity, 0)
            })
            .Where(row => row.UncoveredQuantity > 0)
            .GroupBy(row => new { row.ProductId, row.ProductName })
            .Select(group =>
            {
                var contributions = group
                    .GroupBy(row => new { row.ServiceOrderId, row.DisplayNumber, row.ServiceOrderCreatedAtUtc })
                    .Select(orderGroup => new PartsToBuyServiceOrderContributionDto(
                        orderGroup.Key.ServiceOrderId.ToString(),
                        orderGroup.Key.DisplayNumber,
                        orderGroup.Key.ServiceOrderCreatedAtUtc,
                        orderGroup.Sum(row => row.UncoveredQuantity)))
                    .OrderByDescending(order => order.CreatedAtUtc)
                    .ThenByDescending(order => order.DisplayNumber)
                    .ToArray();
                var totalUncovered = contributions.Sum(item => item.UncoveredQuantity);
                var available = group.Max(row => row.AvailableStockQuantity);
                return new PartsToBuyProductGroupDto(
                    group.Key.ProductId.ToString(),
                    group.Key.ProductName,
                    totalUncovered,
                    available,
                    Math.Max(totalUncovered - available, 0),
                    contributions[0].CreatedAtUtc,
                    contributions);
            })
            .Where(group => group.QuantityToBuy > 0)
            .OrderByDescending(group => group.LatestServiceOrderCreatedAtUtc)
            .ThenBy(group => group.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new PartsToBuyResponseDto(groups);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private sealed record PartsToBuyRequirementProjection(
        long ProductId,
        string ProductName,
        long ServiceOrderId,
        long DisplayNumber,
        DateTime ServiceOrderCreatedAtUtc,
        int RequiredQuantity,
        int ReservedQuantity,
        int AvailableStockQuantity)
    {
        public int UncoveredQuantity { get; init; }
    }
}
