using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Sales.Cancellation;

public sealed record CancelSaleCommand(
    long SaleId,
    string? Reason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record SaleCancellationDto(
    string SaleId,
    string Status,
    DateTime CancelledAtUtc,
    long CancelledByEmployeeId,
    string EmployeeNameSnapshot,
    string Reason,
    int ReleasedReservationQuantity);

public sealed record SaleCancellationValidationError(string Field, string Code, string Message);

public sealed class SaleCancellationException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<SaleCancellationValidationError>? errors = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<SaleCancellationValidationError> Errors { get; } =
        errors ?? Array.Empty<SaleCancellationValidationError>();
}

public interface ISaleCancellationRepository
{
    Task<SaleCancellationDto> CancelAsync(
        CancelSaleCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface ISaleCancellationCommandHandler
{
    Task<SaleCancellationDto> HandleAsync(
        CancelSaleCommand command,
        CancellationToken cancellationToken = default);
}
