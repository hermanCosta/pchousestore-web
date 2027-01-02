using PcHouseStore.Application.Finance.Refunds;

namespace PcHouseStore.Application.Sales.Listing;

public sealed record SaleListQuery(
    string? Search = null,
    IReadOnlyList<string>? Statuses = null,
    DateTimeOffset? CreatedFrom = null,
    DateTimeOffset? CreatedTo = null,
    int Page = 1,
    int PageSize = 20,
    string SortBy = "createdAt",
    string SortDirection = "desc");

public sealed record SaleListItemDto(
    string Id,
    string Status,
    DateTime CreatedAtUtc,
    string CustomerId,
    string CustomerName,
    string CustomerPhone,
    decimal Total,
    string CurrencyCode,
    int LineCount);

public sealed record SaleListPageDto(
    IReadOnlyList<SaleListItemDto> Items,
    int Page,
    int PageSize,
    long TotalCount,
    int TotalPages);

public sealed record SaleDetailsQuery(long SaleId);

public sealed record SaleRefurbishedUnitAccessorySnapshotDto(
    string Name,
    string Status,
    string? Notes);

public sealed record SaleRefurbishedUnitSnapshotDto(
    string AssetCode,
    string Brand,
    string Model,
    string? ManufacturerSerial,
    string ConditionGradeCode,
    string? KnownCosmeticDefects,
    IReadOnlyList<SaleRefurbishedUnitAccessorySnapshotDto> Accessories);

public sealed record SaleDetailsLineDto(
    string Id,
    string CatalogueItemId,
    string ItemKind,
    string Description,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal,
    string? RefurbishedUnitId,
    SaleRefurbishedUnitSnapshotDto? RefurbishedUnitSnapshot,
    int ActiveReservedQuantity,
    int? AvailableStock,
    bool CanReserveStock);

public sealed record SalePaymentAllocationDto(
    string Id,
    string PaymentMethodCode,
    decimal AmountApplied,
    decimal RefundableAmountRemaining,
    string? ProviderReference);

public sealed record SalePaymentDto(
    string Id,
    decimal AmountApplied,
    DateTime CreatedAtUtc,
    DateTime SettledAtUtc,
    IReadOnlyList<SalePaymentAllocationDto> Allocations);

public sealed record SaleDetailsDto(
    string Id,
    string Status,
    DateTime CreatedAtUtc,
    string CustomerId,
    string CustomerName,
    string CustomerPhone,
    string CurrencyCode,
    decimal Total,
    decimal AmountPaid,
    decimal BalanceDue,
    DateTime? DeliveredAtUtc,
    string? DeliveredByEmployeeNameSnapshot,
    DateTime? CancelledAtUtc,
    string? CancelledByEmployeeNameSnapshot,
    string? CancellationReason,
    int? ReleasedReservationQuantity,
    IReadOnlyList<SaleDetailsLineDto> Lines,
    IReadOnlyList<SalePaymentDto> Payments,
    IReadOnlyList<PaymentRefundDto> Refunds);

public sealed class SaleDetailsNotFoundException()
    : Exception("The Sale was not found in the active Shop.");

public sealed record SaleListValidationError(string Field, string Code, string Message);

public sealed class SaleListValidationException(IReadOnlyList<SaleListValidationError> errors)
    : Exception("The Sale list query is invalid.")
{
    public IReadOnlyList<SaleListValidationError> Errors { get; } = errors;
}

public interface ISaleListQueryValidator
{
    IReadOnlyList<SaleListValidationError> Validate(SaleListQuery query);
}

public interface ISaleListRepository
{
    Task<SaleListPageDto> ListAsync(SaleListQuery query, CancellationToken cancellationToken = default);
    Task<SaleDetailsDto?> GetDetailsAsync(long saleId, CancellationToken cancellationToken = default);
}

public interface ISaleListQueryHandler
{
    Task<SaleListPageDto> HandleAsync(SaleListQuery query, CancellationToken cancellationToken = default);
}

public interface ISaleDetailsQueryHandler
{
    Task<SaleDetailsDto> HandleAsync(SaleDetailsQuery query, CancellationToken cancellationToken = default);
}
