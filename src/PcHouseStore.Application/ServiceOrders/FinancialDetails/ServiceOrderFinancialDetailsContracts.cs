namespace PcHouseStore.Application.ServiceOrders.FinancialDetails;

public sealed record ServiceOrderFinancialAllocationDto(
    string Id,
    string PaymentMethodCode,
    decimal AmountApplied,
    decimal? AmountTendered,
    decimal? ChangeAmount,
    decimal? CashPaidOut,
    decimal? CardRefundedAmount,
    string? OriginalPaymentAllocationId,
    string? ProviderReference);

public sealed record ServiceOrderFinancialTransactionDto(
    string Id,
    string TargetKind,
    string Kind,
    string Status,
    decimal AmountApplied,
    string CurrencyCode,
    DateTime CreatedAtUtc,
    DateTime? SettledAtUtc,
    string? OriginalTransactionId,
    string? Reason,
    IReadOnlyList<ServiceOrderFinancialAllocationDto> Allocations);

public sealed record ServiceOrderDepositFinancialDto(
    string Id,
    string Purpose,
    string Status,
    decimal TargetAmount,
    decimal AvailableHeld,
    decimal ReceiptsSettled,
    decimal ApplicationsTotal,
    decimal RefundsSettled,
    decimal ForfeituresTotal,
    string CurrencyCode);

public sealed record ServiceOrderFinancialDetailsDto(
    string ServiceOrderId,
    string CurrencyCode,
    decimal Total,
    decimal BalanceDue,
    decimal SettledPaymentsTotal,
    decimal AppliedDepositsTotal,
    decimal SettledRefundsTotal,
    IReadOnlyList<ServiceOrderFinancialTransactionDto> Transactions,
    IReadOnlyList<ServiceOrderDepositFinancialDto> Deposits);

public interface IServiceOrderFinancialDetailsRepository
{
    Task<ServiceOrderFinancialDetailsDto?> GetAsync(
        long companyId,
        long shopId,
        long serviceOrderId,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderFinancialDetailsQueryHandler
{
    Task<ServiceOrderFinancialDetailsDto?> HandleAsync(
        long serviceOrderId,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderFinancialDetailsQueryHandler(
    IServiceOrderFinancialDetailsRepository repository,
    PcHouseStore.Application.Security.IShopSessionContext shopSession)
    : IServiceOrderFinancialDetailsQueryHandler
{
    public Task<ServiceOrderFinancialDetailsDto?> HandleAsync(
        long serviceOrderId,
        CancellationToken cancellationToken = default)
    {
        if (serviceOrderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(serviceOrderId));
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        return repository.GetAsync(
            shopSession.CompanyId,
            shopSession.ShopId,
            serviceOrderId,
            cancellationToken);
    }
}
