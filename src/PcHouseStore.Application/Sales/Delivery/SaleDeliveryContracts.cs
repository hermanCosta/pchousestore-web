using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Sales.Delivery;

public sealed record RecordSaleDeliveryCommand(
    long SaleId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record SaleDeliveryDto(
    string SaleId,
    string Status,
    DateTime DeliveredAtUtc,
    long DeliveredByEmployeeId,
    string EmployeeNameSnapshot);

public sealed record SaleDeliveryValidationError(string Field, string Code, string Message);

public sealed class SaleDeliveryException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<SaleDeliveryValidationError>? errors = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<SaleDeliveryValidationError> Errors { get; } =
        errors ?? Array.Empty<SaleDeliveryValidationError>();
}

public interface ISaleDeliveryRepository
{
    Task<SaleDeliveryDto> DeliverAsync(
        RecordSaleDeliveryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface ISaleDeliveryCommandHandler
{
    Task<SaleDeliveryDto> HandleAsync(
        RecordSaleDeliveryCommand command,
        CancellationToken cancellationToken = default);
}
