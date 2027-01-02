namespace PcHouseStore.Application.Stock.Reporting;

public sealed record StockReservationsQuery;

public sealed record StockReservationLineDto(
    string ReservationLineId,
    string ProductId,
    string ProductName,
    string? Sku,
    string SourceType,
    string SourceReference,
    string ReservationStatus,
    DateTime CreatedAtUtc,
    int QuantityRequested,
    int QuantityReserved,
    int QuantityConsumed,
    int QuantityReversed,
    int QuantityReleased,
    int RemainingReserved,
    string? RefurbishedUnitId = null,
    string? RefurbishedAssetCode = null);

public sealed record StockReservationsResponseDto(
    IReadOnlyList<StockReservationLineDto> Items);

public interface IStockReservationsRepository
{
    Task<StockReservationsResponseDto> ListAsync(
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default);
}

public interface IStockReservationsQueryHandler
{
    Task<StockReservationsResponseDto> HandleAsync(
        CancellationToken cancellationToken = default);
}

public sealed class StockReservationsQueryHandler(
    IStockReservationsRepository repository,
    PcHouseStore.Application.Security.IShopSessionContext shopSession) : IStockReservationsQueryHandler
{
    public Task<StockReservationsResponseDto> HandleAsync(CancellationToken cancellationToken = default)
    {
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        return repository.ListAsync(shopSession.CompanyId, shopSession.ShopId, cancellationToken);
    }
}
