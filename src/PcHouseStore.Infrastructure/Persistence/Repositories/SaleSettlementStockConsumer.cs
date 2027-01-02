using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

/// <summary>Stock-owned Sale settlement consumption. Participates in the caller's financial transaction.</summary>
public sealed class SaleSettlementStockConsumer(PcHouseStoreDbContext db) : ISaleSettlementStockConsumer
{
    public async Task ConsumeSaleProductsAsync(
        long saleId,
        long companyId,
        long shopId,
        long employeeId,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default)
    {
        var saleItems = await db.SaleItems.AsNoTracking()
            .Where(item => item.SaleId == saleId && item.CompanyId == companyId)
            .OrderBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var productItems = saleItems.Where(item => item.ItemKindSnapshot == "PRODUCT").ToArray();
        if (productItems.Length == 0)
            return;

        var productIds = productItems.Select(item => item.CatalogItemId).Distinct().OrderBy(id => id).ToArray();
        var eligibleProducts = await db.CatalogItems.AsNoTracking()
            .Where(item => productIds.Contains(item.Id) && item.CompanyId == companyId)
            .Select(item => new { item.Id, item.Kind, item.InventoryTrackingMode })
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        if (eligibleProducts.Count != productIds.Length ||
            eligibleProducts.Values.Any(item => item.Kind != "PRODUCT" ||
                item.InventoryTrackingMode is not ("QUANTITY" or "SERIALIZED_UNIT")))
            throw new StockSettlementException(
                "sale_product_stock_not_supported",
                "Every Product on a common Sale must use a supported inventory tracking mode before settlement.", 409);

        if (productItems.Any(item =>
                eligibleProducts[item.CatalogItemId].InventoryTrackingMode == "SERIALIZED_UNIT" &&
                item.RefurbishedUnitId is null) ||
            productItems.Any(item =>
                eligibleProducts[item.CatalogItemId].InventoryTrackingMode == "QUANTITY" &&
                item.RefurbishedUnitId is not null))
            throw new StockSettlementException(
                "sale_product_stock_identity_mismatch",
                "Serialized and quantity-tracked SaleItems must reference the matching inventory model.", 409);

        var quantityTrackedItems = productItems
            .Where(item => eligibleProducts[item.CatalogItemId].InventoryTrackingMode == "QUANTITY")
            .ToArray();
        if (quantityTrackedItems.Length == 0)
            return;
        var quantityTrackedProductIds = quantityTrackedItems.Select(item => item.CatalogItemId)
            .Distinct().OrderBy(id => id).ToArray();

        var lines = await db.InventoryReservationLines
            .FromSqlInterpolated($"""
                SELECT * FROM inventory_reservation_line
                WHERE sale_id = {saleId}
                  AND company_id = {companyId}
                  AND shop_id = {shopId}
                ORDER BY id
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);

        var inventoryIds = lines.Where(line => line.ShopInventoryId.HasValue)
            .Select(line => line.ShopInventoryId!.Value)
            .Concat(await db.ShopInventories.AsNoTracking()
                .Where(inventory => inventory.ShopId == shopId &&
                                    inventory.CompanyId == companyId &&
                                    quantityTrackedProductIds.Contains(inventory.ProductCatalogItemId))
                .Select(inventory => inventory.Id)
                .ToListAsync(cancellationToken))
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        var inventories = await db.ShopInventories
            .FromSqlInterpolated($"""
                SELECT * FROM shop_inventory
                WHERE id = ANY({inventoryIds})
                  AND shop_id = {shopId}
                  AND company_id = {companyId}
                ORDER BY id
                FOR UPDATE
                """)
            .ToDictionaryAsync(inventory => inventory.ProductCatalogItemId, cancellationToken);

        var itemReservationTotals = quantityTrackedItems.ToDictionary(
            item => item.Id,
            item => lines.Where(line => line.SaleItemId == item.Id)
                .Sum(line => line.QuantityReserved - line.QuantityConsumed +
                             line.QuantityReversed - line.QuantityReleased));
        foreach (var item in quantityTrackedItems)
        {
            if (itemReservationTotals[item.Id] > item.Quantity)
                throw new StockSettlementException(
                    "sale_reservation_exceeds_item_quantity",
                    "Active reservations exceed the SaleItem quantity; reconciliation is required.", 409);
        }

        foreach (var productGroup in quantityTrackedItems.GroupBy(item => item.CatalogItemId))
        {
            if (!inventories.TryGetValue(productGroup.Key, out var inventory))
                throw new StockSettlementException(
                    "sale_stock_record_missing",
                    "A quantity-tracked Product has no inventory record in the active Shop.", 409);

            var requiredUnreservedQuantity = productGroup.Sum(item => item.Quantity - itemReservationTotals[item.Id]);
            var availableUnreservedQuantity = inventory.QuantityOnHand - inventory.QuantityReserved;
            if (availableUnreservedQuantity < requiredUnreservedQuantity)
                throw new StockSettlementException(
                    "sale_stock_unavailable",
                    "The unreserved quantity required by this Sale is no longer available in the Shop; reconcile stock reservations before settlement.",
                    409);
        }

        foreach (var item in quantityTrackedItems)
        {
            var inventory = inventories[item.CatalogItemId];
            var activeQuantities = lines.Where(line => line.SaleItemId == item.Id)
                .Select(line => new
                {
                    Line = line,
                    Quantity = line.QuantityReserved - line.QuantityConsumed +
                               line.QuantityReversed - line.QuantityReleased
                }).Where(entry => entry.Quantity > 0).ToArray();
            var reservedTotal = activeQuantities.Sum(entry => entry.Quantity);
            var unreservedQuantity = item.Quantity - reservedTotal;

            foreach (var reservation in activeQuantities)
            {
                reservation.Line.QuantityConsumed = checked(reservation.Line.QuantityConsumed + reservation.Quantity);
                inventory.QuantityOnHand = checked(inventory.QuantityOnHand - reservation.Quantity);
                db.InventoryMovements.Add(new InventoryMovementRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    ProductCatalogItemId = item.CatalogItemId,
                    ShopInventoryId = inventory.Id,
                    QuantityDelta = -reservation.Quantity,
                    MovementKind = "SALE_CONSUMPTION",
                    EmployeeId = employeeId,
                    OccurredAt = occurredAtUtc,
                    Reason = $"Sale {saleId} full settlement; reserved SaleItem {item.Id}.",
                    InventoryReservationLineId = reservation.Line.Id,
                    SaleId = saleId,
                    SaleItemId = item.Id
                });
            }

            var unreservedQuantity = item.Quantity - reservedTotal;
            if (unreservedQuantity > 0)
            {
                inventory.QuantityOnHand = checked(inventory.QuantityOnHand - unreservedQuantity);
                db.InventoryMovements.Add(new InventoryMovementRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    ProductCatalogItemId = item.CatalogItemId,
                    ShopInventoryId = inventory.Id,
                    QuantityDelta = -unreservedQuantity,
                    MovementKind = "SALE_CONSUMPTION",
                    EmployeeId = employeeId,
                    OccurredAt = occurredAtUtc,
                    Reason = $"Sale {saleId} full settlement; unreserved SaleItem {item.Id}.",
                    SaleId = saleId,
                    SaleItemId = item.Id
                });
            }
        }
    }
}
