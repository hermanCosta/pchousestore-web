using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

/// <summary>Stock-owned reservation consumption. Uses the caller's DbContext transaction.</summary>
public sealed class ServiceOrderSettlementStockConsumer(PcHouseStoreDbContext db)
    : IServiceOrderSettlementStockConsumer
{
    public async Task<ServiceOrderSettlementStockConsumptionResult> ConsumeFixedServiceOrderReservationsAsync(
        long serviceOrderId,
        long companyId,
        long shopId,
        long employeeId,
        long displayNumber,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default)
    {
        var lines = await db.InventoryReservationLines
            .FromSqlInterpolated($"""
                SELECT * FROM inventory_reservation_line
                WHERE service_order_id = {serviceOrderId}
                  AND company_id = {companyId}
                  AND shop_id = {shopId}
                ORDER BY id
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);

        var activeLines = lines.Select(line => new
        {
            Line = line,
            Quantity = line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased
        }).Where(x => x.Quantity > 0).ToArray();
        var inventoryIds = activeLines
            .Select(x => x.Line.ShopInventoryId ?? throw new StockSettlementException(
                "reservation_inventory_target_missing",
                "A quantity-tracked ServiceOrder reservation has no ShopInventory target.", 409))
            .Distinct().OrderBy(id => id).ToArray();
        var inventories = await db.ShopInventories
            .FromSqlInterpolated($"""
                SELECT * FROM shop_inventory
                WHERE id = ANY({inventoryIds})
                  AND shop_id = {shopId}
                  AND company_id = {companyId}
                ORDER BY id
                FOR UPDATE
                """)
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var consumedLines = new List<ServiceOrderSettlementStockConsumptionLine>();
        foreach (var reservation in activeLines)
        {
            var line = reservation.Line;
            var quantity = reservation.Quantity;
            if (!inventories.TryGetValue(line.ShopInventoryId ?? 0, out var inventory) ||
                inventory.ProductCatalogItemId != line.ProductCatalogItemId ||
                inventory.QuantityOnHand < quantity)
                throw new StockSettlementException("stock_balance_insufficient",
                    "A reserved inventory balance is unavailable for final ServiceOrder settlement.", 409);

            line.QuantityConsumed = checked(line.QuantityConsumed + quantity);
            inventory.QuantityOnHand = checked(inventory.QuantityOnHand - quantity);
            db.InventoryMovements.Add(new InventoryMovementRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                ProductCatalogItemId = line.ProductCatalogItemId,
                ShopInventoryId = inventory.Id,
                QuantityDelta = -quantity,
                MovementKind = "SERVICE_CONSUMPTION",
                EmployeeId = employeeId,
                OccurredAt = occurredAtUtc,
                Reason = $"Service order {displayNumber} full financial settlement.",
                InventoryReservationLineId = line.Id
            });
            consumedLines.Add(new ServiceOrderSettlementStockConsumptionLine(
                line.Id, line.ProductCatalogItemId, quantity));
        }

        return new ServiceOrderSettlementStockConsumptionResult(consumedLines);
    }
}
