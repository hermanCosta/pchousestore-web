using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.ServiceOrders.Parts;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServicePartRequirementDetailsRepository(PcHouseStoreDbContext db)
    : IServicePartRequirementDetailsRepository
{
    public async Task<ServiceOrderPartRequirementsDto?> GetAsync(
        long companyId,
        long shopId,
        long serviceOrderId,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));
        if (serviceOrderId <= 0) throw new ArgumentOutOfRangeException(nameof(serviceOrderId));

        var orderExists = await db.ServiceOrders.AsNoTracking().AnyAsync(order =>
            order.Id == serviceOrderId &&
            order.CompanyId == companyId &&
            order.ShopId == shopId,
            cancellationToken);

        if (!orderExists)
            return null;

        var requirements = await (
            from requirement in db.ServicePartRequirements.AsNoTracking()
            join item in db.ServiceOrderItems.AsNoTracking()
                on new
                {
                    Id = requirement.ServiceOrderItemId,
                    requirement.ServiceOrderId,
                    requirement.CompanyId
                }
                equals new
                {
                    Id = item.Id,
                    item.ServiceOrderId,
                    item.CompanyId
                }
            where requirement.CompanyId == companyId &&
                  requirement.ShopId == shopId &&
                  requirement.ServiceOrderId == serviceOrderId &&
                  requirement.Status != "CANCELLED" &&
                  requirement.CancelledAt == null &&
                  item.ItemType == "PRODUCT" &&
                  item.RemovedAt == null
            orderby requirement.Id
            select new RequirementRow(
                requirement.Id,
                requirement.ServiceOrderItemId,
                requirement.ProductCatalogItemId,
                item.NameSnapshot,
                requirement.RequiredQuantity,
                requirement.BlocksWork,
                requirement.Status))
            .ToArrayAsync(cancellationToken);

        if (requirements.Length == 0)
        {
            return new ServiceOrderPartRequirementsDto(
                serviceOrderId.ToString(CultureInfo.InvariantCulture),
                Array.Empty<ServicePartRequirementDetailDto>());
        }

        var serviceOrderItemIds = requirements
            .Select(item => item.ServiceOrderItemId)
            .Distinct()
            .ToArray();

        var reservationTotals = await db.InventoryReservationLines.AsNoTracking()
            .Where(line =>
                line.CompanyId == companyId &&
                line.ShopId == shopId &&
                line.ServiceOrderId == serviceOrderId &&
                line.ServiceOrderItemId.HasValue &&
                serviceOrderItemIds.Contains(line.ServiceOrderItemId.Value))
            .GroupBy(line => line.ServiceOrderItemId!.Value)
            .Select(group => new ReservationTotals(
                group.Key,
                group.Sum(line => line.QuantityReserved),
                group.Sum(line => line.QuantityConsumed),
                group.Sum(line => line.QuantityReversed),
                group.Sum(line => line.QuantityReleased)))
            .ToDictionaryAsync(item => item.ServiceOrderItemId, cancellationToken);

        var details = requirements.Select(requirement =>
        {
            reservationTotals.TryGetValue(requirement.ServiceOrderItemId, out var totals);
            var reserved = totals?.ReservedQuantity ?? 0;
            var consumed = totals?.ConsumedQuantity ?? 0;
            var reversed = totals?.ReversedQuantity ?? 0;
            var released = totals?.ReleasedQuantity ?? 0;
            var covered = reserved - released;
            var netConsumed = consumed - reversed;
            var activeReserved = reserved - consumed + reversed - released;

            return new ServicePartRequirementDetailDto(
                requirement.Id.ToString(CultureInfo.InvariantCulture),
                requirement.ServiceOrderItemId.ToString(CultureInfo.InvariantCulture),
                requirement.ProductCatalogItemId.ToString(CultureInfo.InvariantCulture),
                requirement.ProductName,
                requirement.RequiredQuantity,
                requirement.BlocksWork,
                requirement.Status,
                reserved,
                covered,
                Math.Max(requirement.RequiredQuantity - covered, 0),
                activeReserved,
                netConsumed,
                reversed,
                released);
        }).ToArray();

        return new ServiceOrderPartRequirementsDto(
            serviceOrderId.ToString(CultureInfo.InvariantCulture),
            details);
    }

    private sealed record RequirementRow(
        long Id,
        long ServiceOrderItemId,
        long ProductCatalogItemId,
        string ProductName,
        int RequiredQuantity,
        bool BlocksWork,
        string Status);

    private sealed record ReservationTotals(
        long ServiceOrderItemId,
        int ReservedQuantity,
        int ConsumedQuantity,
        int ReversedQuantity,
        int ReleasedQuantity);
}
