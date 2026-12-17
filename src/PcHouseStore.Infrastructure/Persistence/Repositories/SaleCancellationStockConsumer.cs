using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class SaleCancellationStockConsumer(PcHouseStoreDbContext db)
    : ISaleCancellationStockConsumer
{
    public async Task<int> ReleaseActiveSaleReservationsAsync(
        long saleId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default)
    {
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

        var releasedTotal = 0;
        foreach (var line in lines)
        {
            var active = line.QuantityReserved - line.QuantityConsumed +
                         line.QuantityReversed - line.QuantityReleased;
            if (active < 0)
                throw new StockSettlementException(
                    "sale_reservation_balance_invalid",
                    "A Sale reservation has a negative active quantity. Reconciliation is required before cancellation.",
                    409);
            if (active == 0)
                continue;

            line.QuantityReleased = checked(line.QuantityReleased + active);
            releasedTotal = checked(releasedTotal + active);
        }

        return releasedTotal;
    }
}
