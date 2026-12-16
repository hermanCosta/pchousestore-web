namespace PcHouseStore.Application.PartsToBuy;

public sealed record PartsToBuyQuery(string? Search = null);

public sealed record PartsToBuyServiceOrderContributionDto(
    string ServiceOrderId,
    long DisplayNumber,
    DateTime CreatedAtUtc,
    string CustomerName,
    string DeviceBrand,
    string DeviceModel,
    int UncoveredQuantity);

public sealed record PartsToBuyProductGroupDto(
    string ProductId,
    string ProductName,
    int TotalUncoveredQuantity,
    int AvailableStockQuantity,
    int QuantityToBuy,
    DateTime LatestServiceOrderCreatedAtUtc,
    IReadOnlyList<PartsToBuyServiceOrderContributionDto> ServiceOrders);

public sealed record PartsToBuyResponseDto(
    IReadOnlyList<PartsToBuyProductGroupDto> ServiceOrderDemand,
    IReadOnlyList<ManualPartsToBuyEntryDto> ManualEntries);

public interface IPartsToBuyRepository
{
    Task<PartsToBuyResponseDto> ListAsync(
        long companyId,
        long shopId,
        PartsToBuyQuery query,
        CancellationToken cancellationToken = default);
}

public interface IPartsToBuyQueryHandler
{
    Task<PartsToBuyResponseDto> HandleAsync(
        PartsToBuyQuery query,
        CancellationToken cancellationToken = default);
}

public sealed class PartsToBuyQueryHandler(
    IPartsToBuyRepository repository,
    PcHouseStore.Application.Security.IShopSessionContext shopSession) : IPartsToBuyQueryHandler
{
    public Task<PartsToBuyResponseDto> HandleAsync(
        PartsToBuyQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        var normalized = query with
        {
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim()
        };

        return repository.ListAsync(shopSession.CompanyId, shopSession.ShopId, normalized, cancellationToken);
    }
}
