using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockReturnDetailsRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession) : IStockReturnDetailsRepository
{
    public async Task<IReadOnlyList<StockReturnDetailsDto>> ListForSourceAsync(
        long? saleId,
        long? serviceOrderId,
        CancellationToken cancellationToken = default)
    {
        var headers = await db.StockReturns.AsNoTracking()
            .Where(item => item.CompanyId == shopSession.CompanyId &&
                           item.ShopId == shopSession.ShopId &&
                           (saleId.HasValue ? item.SaleId == saleId : item.ServiceOrderId == serviceOrderId))
            .OrderByDescending(item => item.ReturnedAt)
            .ThenByDescending(item => item.Id)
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
            .ToListAsync(cancellationToken);

        if (headers.Count == 0) return [];

        var ids = headers.Select(item => item.Id).ToArray();
        var lines = await db.StockReturnLines.AsNoTracking()
            .Where(item => ids.Contains(item.StockReturnId) &&
                           item.CompanyId == shopSession.CompanyId &&
                           item.ShopId == shopSession.ShopId)
            .OrderBy(item => item.StockReturnId)
            .ThenBy(item => item.Id)
            .Select(item => new
            {
                item.StockReturnId,
                Line = new StockReturnDetailsLineDto(
                    item.Id.ToString(),
                    (item.SaleItemId ?? item.ServiceOrderItemId)!.Value.ToString(),
                    item.ProductCatalogItemId.ToString(),
                    item.QuantityReceived,
                    item.InspectionStatus,
                    item.Disposition,
                    item.InspectedByEmployeeId,
                    item.InspectedAt,
                    item.Notes)
            })
            .ToListAsync(cancellationToken);

        return headers.Select(header => new StockReturnDetailsDto(
            header.Id.ToString(),
            header.SaleId?.ToString(),
            header.ServiceOrderId?.ToString(),
            header.RefundPaymentTransactionId?.ToString(),
            header.Status,
            header.ReturnedAt,
            header.EmployeeId,
            header.Notes,
            lines.Where(item => item.StockReturnId == header.Id).Select(item => item.Line).ToArray()
        )).ToArray();
    }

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
