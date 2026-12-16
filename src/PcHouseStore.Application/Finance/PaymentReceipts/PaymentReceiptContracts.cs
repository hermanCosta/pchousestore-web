using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Finance.PaymentReceipts;

public sealed record PaymentReceiptAllocation(
    string PaymentMethodCode,
    decimal AmountApplied,
    decimal? AmountTendered = null,
    decimal? ChangeAmount = null,
    string? ProviderReference = null);

public sealed record RecordSalePaymentCommand(
    long SaleId,
    IReadOnlyList<PaymentReceiptAllocation>? Allocations,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record RecordServiceOrderPaymentCommand(
    long ServiceOrderId,
    IReadOnlyList<PaymentReceiptAllocation>? Allocations,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record PaymentReceiptDto(
    string Id,
    string TargetType,
    string TargetId,
    string Kind,
    string Status,
    decimal AmountApplied,
    string CurrencyCode,
    DateTime CreatedAtUtc,
    DateTime SettledAtUtc,
    decimal BalanceDue,
    IReadOnlyList<PaymentReceiptAllocationDto> Allocations);

public sealed record PaymentReceiptAllocationDto(
    string PaymentMethodCode,
    decimal AmountApplied,
    decimal? AmountTendered,
    decimal? ChangeAmount,
    string? ProviderReference);

public sealed record PaymentReceiptValidationError(string Field, string Code, string Message);

public sealed class PaymentReceiptException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<PaymentReceiptValidationError>? errors = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<PaymentReceiptValidationError> Errors { get; } = errors ?? [];
}

public interface IPaymentReceiptRepository
{
    Task<PaymentReceiptDto> RecordSalePaymentAsync(
        RecordSalePaymentCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
    Task<PaymentReceiptDto> RecordServiceOrderPaymentAsync(
        RecordServiceOrderPaymentCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IPaymentReceiptCommandHandler
{
    Task<PaymentReceiptDto> HandleSaleAsync(
        RecordSalePaymentCommand command,
        CancellationToken cancellationToken = default);
    Task<PaymentReceiptDto> HandleAsync(
        RecordServiceOrderPaymentCommand command,
        CancellationToken cancellationToken = default);
}
