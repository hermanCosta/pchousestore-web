using PcHouseStore.Application.Security;
using PcHouseStore.Application.Finance.PaymentReceipts;

namespace PcHouseStore.Application.Finance.ServiceDeposits;

public sealed record CreateServiceDepositCommand(
    long ServiceOrderId,
    string Purpose,
    decimal TargetAmount,
    string TermsSnapshot,
    string? Notes,
    DateTime? ValidUntil,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceDepositDto(
    string Id,
    string ServiceOrderId,
    string Purpose,
    decimal TargetAmount,
    decimal AvailableHeld,
    string CurrencyCode,
    string Status,
    string TermsSnapshot,
    string? Notes,
    DateTime? ValidUntil,
    long OriginShopId,
    long ShopId,
    DateTime CreatedAtUtc,
    long CreatedByEmployeeId,
    string CreatedByEmployeeNameSnapshot);

public sealed record RecordServiceDepositReceiptCommand(
    long ServiceOrderId,
    long ServiceDepositId,
    IReadOnlyList<PaymentReceiptAllocation>? Allocations,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ForfeitServiceDepositCommand(
    long ServiceOrderId,
    long ServiceDepositId,
    decimal Amount,
    string Reason,
    string TermsSnapshot,
    string EvidenceReference,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record DepositForfeitureDto(
    string EventId,
    string ServiceDepositId,
    decimal Amount,
    decimal AvailableHeld,
    string DepositStatus,
    string Reason,
    string TermsSnapshot,
    string EvidenceReference,
    DateTime OccurredAtUtc,
    long EmployeeId,
    string EmployeeNameSnapshot);

public sealed record ApplyServiceDepositCommand(
    long ServiceOrderId,
    long ServiceDepositId,
    long? ServiceOrderItemId,
    decimal AmountApplied,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record DepositApplicationDto(
    string Id,
    string ServiceDepositId,
    string ServiceOrderId,
    string? ServiceOrderItemId,
    decimal AmountApplied,
    decimal AvailableHeld,
    string DepositStatus,
    decimal BalanceDue,
    DateTime AppliedAtUtc,
    long EmployeeId,
    string EmployeeNameSnapshot);

public sealed record ServiceDepositReceiptDto(
    string PaymentTransactionId,
    string ServiceDepositId,
    string Kind,
    string Status,
    decimal AmountApplied,
    string CurrencyCode,
    DateTime CreatedAtUtc,
    DateTime SettledAtUtc,
    decimal AvailableHeld,
    string DepositStatus,
    IReadOnlyList<PaymentReceiptAllocationDto> Allocations);

public sealed record ServiceDepositValidationError(string Field, string Code, string Message);

public sealed class ServiceDepositException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServiceDepositValidationError>? errors = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceDepositValidationError> Errors { get; } =
        errors ?? Array.Empty<ServiceDepositValidationError>();
}

public interface IServiceDepositRepository
{
    Task<ServiceDepositDto> CreateAsync(
        CreateServiceDepositCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
    Task<ServiceDepositReceiptDto> RecordReceiptAsync(
        RecordServiceDepositReceiptCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
    Task<DepositApplicationDto> ApplyAsync(
        ApplyServiceDepositCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
    Task<DepositForfeitureDto> ForfeitAsync(
        ForfeitServiceDepositCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceDepositCommandHandler
{
    Task<ServiceDepositDto> CreateAsync(
        CreateServiceDepositCommand command,
        CancellationToken cancellationToken = default);
    Task<ServiceDepositReceiptDto> RecordReceiptAsync(
        RecordServiceDepositReceiptCommand command,
        CancellationToken cancellationToken = default);
    Task<DepositApplicationDto> ApplyAsync(
        ApplyServiceDepositCommand command,
        CancellationToken cancellationToken = default);
    Task<DepositForfeitureDto> ForfeitAsync(
        ForfeitServiceDepositCommand command,
        CancellationToken cancellationToken = default);
}
