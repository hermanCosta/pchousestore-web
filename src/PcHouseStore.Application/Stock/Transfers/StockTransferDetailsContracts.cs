using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Stock.Transfers;

public sealed record StockTransferDetailsLineDto(
    long Id,
    long ProductCatalogItemId,
    string ProductName,
    string? Sku,
    int QuantityRequested,
    int QuantityDispatched,
    int QuantityReceived,
    int QuantityOutstanding,
    IReadOnlyList<StockTransferMovementDetailsDto> Movements);

public sealed record StockTransferMovementDetailsDto(
    long Id,
    long ShopId,
    string MovementKind,
    int QuantityDelta,
    DateTime OccurredAtUtc,
    long EmployeeId);

public sealed record StockTransferDetailsDto(
    long Id,
    string Status,
    DateTime CreatedAtUtc,
    long SourceShopId,
    string SourceShopName,
    long DestinationShopId,
    string DestinationShopName,
    long CreatedByEmployeeId,
    long? DispatchedByEmployeeId,
    DateTime? DispatchedAtUtc,
    long? ReceivedByEmployeeId,
    DateTime? ReceivedAtUtc,
    long? CancelledByEmployeeId,
    DateTime? CancelledAtUtc,
    long Version,
    IReadOnlyList<StockTransferDetailsLineDto> Lines);

public interface IStockTransferDetailsRepository
{
    Task<StockTransferDetailsDto?> GetAsync(
        long companyId,
        long shopId,
        long stockTransferId,
        CancellationToken cancellationToken = default);
}

public interface IStockTransferDetailsQueryHandler
{
    Task<StockTransferDetailsDto?> HandleAsync(
        long stockTransferId,
        CancellationToken cancellationToken = default);
}

public sealed class StockTransferDetailsQueryHandler(
    IStockTransferDetailsRepository repository,
    IShopSessionContext shopSession) : IStockTransferDetailsQueryHandler
{
    public Task<StockTransferDetailsDto?> HandleAsync(
        long stockTransferId,
        CancellationToken cancellationToken = default)
    {
        if (stockTransferId <= 0)
            throw new ArgumentOutOfRangeException(nameof(stockTransferId));
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("An active ShopSession is required.");

        return repository.GetAsync(
            shopSession.CompanyId, shopSession.ShopId, stockTransferId, cancellationToken);
    }
}
