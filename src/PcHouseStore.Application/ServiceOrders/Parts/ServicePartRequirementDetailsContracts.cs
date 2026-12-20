namespace PcHouseStore.Application.ServiceOrders.Parts;

/// <summary>
/// Read-only projection of a Product requirement and its stock reservation lifecycle.
/// Quantity values are derived from reservation lines; this contract never performs stock writes.
/// </summary>
public sealed record ServicePartRequirementDetailDto(
    string RequirementId,
    string ServiceOrderItemId,
    string ProductCatalogItemId,
    string ProductName,
    int RequiredQuantity,
    bool BlocksWork,
    string Status,
    int ReservedQuantity,
    int CoveredQuantity,
    int UncoveredQuantity,
    int ActiveReservedQuantity,
    int ConsumedQuantity,
    int ReversedQuantity,
    int ReleasedQuantity);

public sealed record ServiceOrderPartRequirementsDto(
    string ServiceOrderId,
    IReadOnlyList<ServicePartRequirementDetailDto> Requirements);

public interface IServicePartRequirementDetailsRepository
{
    Task<ServiceOrderPartRequirementsDto?> GetAsync(
        long companyId,
        long shopId,
        long serviceOrderId,
        CancellationToken cancellationToken = default);
}

public interface IServicePartRequirementDetailsQueryHandler
{
    Task<ServiceOrderPartRequirementsDto?> HandleAsync(
        long serviceOrderId,
        CancellationToken cancellationToken = default);
}

public sealed class ServicePartRequirementDetailsQueryHandler(
    IServicePartRequirementDetailsRepository repository,
    PcHouseStore.Application.Security.IShopSessionContext shopSession)
    : IServicePartRequirementDetailsQueryHandler
{
    public Task<ServiceOrderPartRequirementsDto?> HandleAsync(
        long serviceOrderId,
        CancellationToken cancellationToken = default)
    {
        if (serviceOrderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(serviceOrderId));

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException(
                "A valid authenticated ShopSession is required.");

        return repository.GetAsync(
            shopSession.CompanyId,
            shopSession.ShopId,
            serviceOrderId,
            cancellationToken);
    }
}
