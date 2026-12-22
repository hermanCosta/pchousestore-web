using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockReturnDetailsRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession) : IStockReturnDetailsRepository
{
    public async Task<StockReturnDetailsDto> GetAsync(
        long stockReturnId,
        CancellationToken cancellationToken = default)
    {
        var stockReturn = await db.StockReturns.AsNoTracking()
            .Where(item => item.Id == stockReturnId &&
                           item.CompanyId == shopSession.CompanyId &&
                           item.ShopId == shopSession.ShopId)
            .Select(item => new
            {
                item.Id,
                item.SaleId,
                item.ServiceOrderId,
                item.RefundPaymentTransactionId,
                item.Status,
                item.ReturnedAt,
                item.EmployeeId,
                item.Notes
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (stockReturn is null)
            throw new StockReturnDetailsException(
                "stock_return_not_found",
                "The StockReturn was not found in the active Shop.",
                404);

        var lines = await db.StockReturnLines.AsNoTracking()
            .Where(item => item.StockReturnId == stockReturnId &&
                           item.CompanyId == shopSession.CompanyId &&
                           item.ShopId == shopSession.ShopId)
            .OrderBy(item => item.Id)
            .Select(item => new StockReturnDetailsLineDto(
                item.Id.ToString(),
                (item.SaleItemId ?? item.ServiceOrderItemId)!.Value.ToString(),
                item.ProductCatalogItemId.ToString(),
                item.QuantityReceived,
                item.InspectionStatus,
                item.Disposition,
                item.InspectedByEmployeeId,
                item.InspectedAt,
                item.Notes))
            .ToListAsync(cancellationToken);

        return new StockReturnDetailsDto(
            stockReturn.Id.ToString(),
            stockReturn.SaleId?.ToString(),
            stockReturn.ServiceOrderId?.ToString(),
            stockReturn.RefundPaymentTransactionId?.ToString(),
            stockReturn.Status,
            stockReturn.ReturnedAt,
            stockReturn.EmployeeId,
            stockReturn.Notes,
            lines);
    }
}
