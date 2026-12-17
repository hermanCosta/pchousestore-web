using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Finance.CashClosing;

public sealed record CashCountDenomination(decimal Denomination, int Quantity);

public sealed record OpenDailyClosingCommand(
    decimal OpeningFloat,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record RecordCashMovementCommand(
    string MovementType,
    decimal Amount,
    string Reason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record CloseDailyClosingCommand(
    IReadOnlyList<CashCountDenomination>? Denominations,
    string? VarianceReason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record CreateDailyClosingCorrectionCommand(
    long DailyClosingId,
    decimal SignedAmount,
    string Reason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record DailyClosingDto(
    string Id,
    string BusinessDate,
    string Status,
    decimal OpeningFloat,
    decimal? ExpectedCash,
    decimal? CountedCash,
    decimal? CashVariance,
    string? VarianceReason,
    DateTime OpenedAtUtc,
    long OpenedByEmployeeId,
    DateTime? ClosedAtUtc,
    long? ClosedByEmployeeId,
    IReadOnlyList<CashCountDenominationDto> CashCount,
    IReadOnlyList<DailyClosingCorrectionDto> Corrections)
{
    public IReadOnlyList<ElectronicTenderSummaryDto> ElectronicTenderSummary { get; init; } = [];
}

public sealed record CashCountDenominationDto(decimal Denomination, int Quantity, decimal Subtotal);

public sealed record DailyClosingCorrectionDto(
    string Id,
    string DailyClosingId,
    decimal SignedAmount,
    string Reason,
    DateTime CreatedAtUtc,
    long EmployeeId);

public sealed record ElectronicTenderSummaryDto(
    string PaymentMethodCode,
    string DisplayName,
    string Family,
    decimal AmountReceived,
    decimal AmountRefunded,
    decimal NetAmount,
    int ReceiptTransactionCount,
    int RefundTransactionCount);

public sealed record CashMovementDto(
    string Id,
    string DailyClosingId,
    string MovementType,
    decimal Amount,
    string Reason,
    DateTime OccurredAtUtc,
    long EmployeeId,
    string EmployeeNameSnapshot);

public sealed record CashClosingValidationError(string Field, string Code, string Message);

public sealed class CashClosingException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<CashClosingValidationError>? errors = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<CashClosingValidationError> Errors { get; } =
        errors ?? Array.Empty<CashClosingValidationError>();
}

public interface ICashClosingRepository
{
    Task<DailyClosingDto?> GetCurrentAsync(CancellationToken cancellationToken = default);
    Task<DailyClosingDto> OpenAsync(OpenDailyClosingCommand command, ValidatedEmployee actor, CancellationToken cancellationToken = default);
    Task<CashMovementDto> RecordMovementAsync(RecordCashMovementCommand command, ValidatedEmployee actor, CancellationToken cancellationToken = default);
    Task<DailyClosingDto> CloseAsync(CloseDailyClosingCommand command, ValidatedEmployee actor, CancellationToken cancellationToken = default);
    Task<DailyClosingCorrectionDto> CreateCorrectionAsync(CreateDailyClosingCorrectionCommand command, ValidatedEmployee actor, CancellationToken cancellationToken = default);
}

public interface ICashClosingCommandHandler
{
    Task<DailyClosingDto?> GetCurrentAsync(CancellationToken cancellationToken = default);
    Task<DailyClosingDto> OpenAsync(OpenDailyClosingCommand command, CancellationToken cancellationToken = default);
    Task<CashMovementDto> RecordMovementAsync(RecordCashMovementCommand command, CancellationToken cancellationToken = default);
    Task<DailyClosingDto> CloseAsync(CloseDailyClosingCommand command, CancellationToken cancellationToken = default);
    Task<DailyClosingCorrectionDto> CreateCorrectionAsync(CreateDailyClosingCorrectionCommand command, CancellationToken cancellationToken = default);
}
