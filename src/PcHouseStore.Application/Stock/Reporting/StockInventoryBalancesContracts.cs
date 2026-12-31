namespace PcHouseStore.Application.Stock.Reporting;

public sealed record StockInventoryBalancesQuery(string? Search = null);

public sealed record StockInventoryBalanceDto(
    string ProductId,
    string ProductName,
    string? Sku,
    int QuantityOnHand,
    int QuantityReserved,
    int QuantityAvailable,
    int ReservationDeficit);

public sealed record StockInventoryBalancesResponseDto(
    IReadOnlyList<StockInventoryBalanceDto> Items);

public interface IStockInventoryBalancesRepository
{
    Task<StockInventoryBalancesResponseDto> ListAsync(
        long companyId,
        long shopId,
        StockInventoryBalancesQuery query,
        CancellationToken cancellationToken = default);
}

public interface IStockInventoryBalancesQueryHandler
{
    Task<StockInventoryBalancesResponseDto> HandleAsync(
        StockInventoryBalancesQuery query,
        CancellationToken cancellationToken = default);
}

public sealed class StockInventoryBalancesQueryValidator
{
    public void Validate(StockInventoryBalancesQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Search is { Length: > 100 })
            throw new ArgumentException("Search cannot exceed 100 characters.", nameof(query));
    }
}

public sealed class StockInventoryBalancesQueryHandler(
    IStockInventoryBalancesRepository repository,
    PcHouseStore.Application.Security.IShopSessionContext shopSession,
    StockInventoryBalancesQueryValidator validator) : IStockInventoryBalancesQueryHandler
{
    public Task<StockInventoryBalancesResponseDto> HandleAsync(
        StockInventoryBalancesQuery query,
        CancellationToken cancellationToken = default)
    {
        validator.Validate(query);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        var normalized = query with
        {
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim()
        };
        return repository.ListAsync(shopSession.CompanyId, shopSession.ShopId, normalized, cancellationToken);
    }
}
