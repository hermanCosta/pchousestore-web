namespace PcHouseStore.Application.Stock.Settlement;

public interface ISaleCancellationStockConsumer
{
    Task<int> ReleaseActiveSaleReservationsAsync(
        long saleId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default);
}
