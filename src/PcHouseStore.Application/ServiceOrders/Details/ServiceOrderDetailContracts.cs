using PcHouseStore.Application.ServiceOrders.FinancialDetails;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Parts;

namespace PcHouseStore.Application.ServiceOrders.Details;

public sealed record ServiceOrderDetailCustomerDto(string Id, string DisplayName, string Phone, string? Email);
public sealed record ServiceOrderDetailDeviceDto(string Id, string Brand, string Model, string SerialNumber);
public sealed record ServiceOrderDetailLineDto(
    string Id, string CatalogItemId, string ItemType, string NameSnapshot, string? DescriptionSnapshot,
    int Quantity, decimal UnitPrice, decimal Discount, decimal TaxableAmount, string? TaxCodeSnapshot,
    decimal? TaxRateSnapshot, decimal TaxAmount, decimal LineTotal);
public sealed record ServiceOrderDetailFaultDto(string Id, string FaultId, string DescriptionSnapshot);
public sealed record ServiceOrderDetailCoreDto(
    string Id, long DisplayNumber, string Status, string? TechnicalOutcome, DateTime CreatedAtUtc,
    DateTime? PickedAtUtc, string CurrencyCode, int? BadSector, ServiceOrderDetailCustomerDto Customer,
    ServiceOrderDetailDeviceDto Device, IReadOnlyList<ServiceOrderDetailLineDto> Items,
    IReadOnlyList<ServiceOrderDetailFaultDto> Faults, bool LineEditsLocked);
public sealed record ServiceOrderDetailDto(
    string Id, long DisplayNumber, string Status, string? TechnicalOutcome, DateTime CreatedAtUtc,
    DateTime? PickedAtUtc, string CurrencyCode, int? BadSector, ServiceOrderDetailCustomerDto Customer,
    ServiceOrderDetailDeviceDto Device, IReadOnlyList<ServiceOrderDetailLineDto> Items,
    IReadOnlyList<ServiceOrderDetailFaultDto> Faults, bool LineEditsLocked, ServiceOrderFinancialDetailsDto Financial,
    ServiceOrderPartRequirementsDto Parts, ServiceOrderHistoryPageDto History);

public interface IServiceOrderDetailRepository
{
    Task<ServiceOrderDetailCoreDto?> GetCoreAsync(long companyId, long shopId, long serviceOrderId,
        CancellationToken cancellationToken = default);
}
public interface IServiceOrderDetailQueryHandler
{
    Task<ServiceOrderDetailDto?> HandleAsync(long serviceOrderId, string? historyCursor = null,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderDetailQueryHandler(
    IServiceOrderDetailRepository repository,
    IServiceOrderFinancialDetailsQueryHandler financialDetails,
    IServicePartRequirementDetailsQueryHandler partRequirements,
    IServiceOrderHistoryQueryHandler history,
    PcHouseStore.Application.Security.IShopSessionContext shopSession) : IServiceOrderDetailQueryHandler
{
    public async Task<ServiceOrderDetailDto?> HandleAsync(long serviceOrderId, string? historyCursor = null,
        CancellationToken cancellationToken = default)
    {
        if (serviceOrderId <= 0) throw new ArgumentOutOfRangeException(nameof(serviceOrderId));
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        var core = await repository.GetCoreAsync(shopSession.CompanyId, shopSession.ShopId, serviceOrderId, cancellationToken);
        if (core is null) return null;

        var financial = await financialDetails.HandleAsync(serviceOrderId, cancellationToken)
            ?? throw new InvalidOperationException("FIN-01 did not return financial details for an in-scope ServiceOrder.");
        var parts = await partRequirements.HandleAsync(serviceOrderId, cancellationToken)
            ?? throw new InvalidOperationException("Stock did not return part requirements for an in-scope ServiceOrder.");
        var historyPage = await history.HandleAsync(
            new ServiceOrderHistoryQuery(serviceOrderId, Cursor: historyCursor), cancellationToken);

        return new ServiceOrderDetailDto(core.Id, core.DisplayNumber, core.Status, core.TechnicalOutcome,
            core.CreatedAtUtc, core.PickedAtUtc, core.CurrencyCode, core.BadSector, core.Customer, core.Device,
            core.Items, core.Faults, core.LineEditsLocked, financial, parts, historyPage);
    }
}
