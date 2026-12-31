namespace PcHouseStore.Application.Stock.Reporting;

public sealed record StockMovementHistoryQuery(
    long? ProductId = null,
    string? MovementKind = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50);

public sealed record StockMovementHistoryItemDto(
    string MovementId,
    DateTime OccurredAtUtc,
    string ProductId,
    string ProductName,
    string? Sku,
    string MovementKind,
    int QuantityDelta,
    string EmployeeCode,
    string Reason,
    string? ReservationLineId,
    string? SaleId,
    string? SaleItemId,
    string? StockReturnLineId);

public sealed record StockMovementHistoryPageDto(
    IReadOnlyList<StockMovementHistoryItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasMore);

public interface IStockMovementHistoryRepository
{
    Task<StockMovementHistoryPageDto> ListAsync(
        long companyId,
        long shopId,
        StockMovementHistoryQuery query,
        CancellationToken cancellationToken = default);
}

public interface IStockMovementHistoryQueryHandler
{
    Task<StockMovementHistoryPageDto> HandleAsync(
        StockMovementHistoryQuery query,
        CancellationToken cancellationToken = default);
}

public sealed class StockMovementHistoryQueryValidator
{
    public void Validate(StockMovementHistoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.ProductId is <= 0)
            throw new ArgumentException("ProductId must be positive.", nameof(query));
        if (query.MovementKind is { Length: > 32 })
            throw new ArgumentException("MovementKind cannot exceed 32 characters.", nameof(query));
        if (query.MovementKind is not null && string.IsNullOrWhiteSpace(query.MovementKind))
            throw new ArgumentException("MovementKind cannot be blank.", nameof(query));
        if (query.FromDate.HasValue && query.ToDate.HasValue && query.FromDate > query.ToDate)
            throw new ArgumentException("FromDate cannot be after ToDate.", nameof(query));
        if (query.Page is < 1 or > 10000)
            throw new ArgumentException("Page must be between 1 and 10000.", nameof(query));
        if (query.PageSize is < 1 or > 100)
            throw new ArgumentException("PageSize must be between 1 and 100.", nameof(query));
    }
}

public sealed class StockMovementHistoryQueryHandler(
    IStockMovementHistoryRepository repository,
    PcHouseStore.Application.Security.IShopSessionContext shopSession,
    StockMovementHistoryQueryValidator validator) : IStockMovementHistoryQueryHandler
{
    public Task<StockMovementHistoryPageDto> HandleAsync(
        StockMovementHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        validator.Validate(query);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        var normalized = query with
        {
            MovementKind = string.IsNullOrWhiteSpace(query.MovementKind)
                ? null
                : query.MovementKind.Trim().ToUpperInvariant()
        };
        return repository.ListAsync(shopSession.CompanyId, shopSession.ShopId, normalized, cancellationToken);
    }
}
