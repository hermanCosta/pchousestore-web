using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Finance.Refunds;

public sealed record PaymentRefundAllocationRequest(
    long OriginalPaymentAllocationId,
    decimal AmountApplied);

public sealed record CreatePaymentRefundCommand(
    string TargetKind,
    long TargetId,
    long OriginalPaymentTransactionId,
    IReadOnlyList<PaymentRefundAllocationRequest>? Allocations,
    string Reason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record SettlePaymentRefundAllocationRequest(
    long RefundAllocationId,
    decimal? CashPaidOut,
    decimal? CardRefundedAmount,
    string? ProviderReference);

public sealed record SettlePaymentRefundCommand(
    long RefundTransactionId,
    IReadOnlyList<SettlePaymentRefundAllocationRequest>? Allocations,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record VoidPaymentRefundCommand(
    long RefundTransactionId,
    string Reason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record PaymentRefundAllocationDto(
    string Id,
    string OriginalPaymentAllocationId,
    string PaymentMethodCode,
    decimal AmountApplied,
    decimal? CashPaidOut,
    decimal? CardRefundedAmount,
    string? ProviderReference);

public sealed record PaymentRefundDto(
    string TransactionId,
    string TargetKind,
    string TargetId,
    string OriginalTransactionId,
    string Kind,
    string Status,
    decimal AmountApplied,
    string CurrencyCode,
    string Reason,
    DateTime CreatedAtUtc,
    DateTime? SettledAtUtc,
    IReadOnlyList<PaymentRefundAllocationDto> Allocations);

public sealed record PaymentRefundValidationError(string Field, string Code, string Message);

public sealed class PaymentRefundException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<PaymentRefundValidationError>? errors = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<PaymentRefundValidationError> Errors { get; } =
        errors ?? Array.Empty<PaymentRefundValidationError>();
}

public interface IPaymentRefundRepository
{
    Task<PaymentRefundDto> CreatePendingAsync(
        CreatePaymentRefundCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundDto> SettleAsync(
        SettlePaymentRefundCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundDto> VoidPendingAsync(
        VoidPaymentRefundCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IPaymentRefundCommandHandler
{
    Task<PaymentRefundDto> CreatePendingAsync(
        CreatePaymentRefundCommand command,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundDto> SettleAsync(
        SettlePaymentRefundCommand command,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundDto> VoidPendingAsync(
        VoidPaymentRefundCommand command,
        CancellationToken cancellationToken = default);
}
