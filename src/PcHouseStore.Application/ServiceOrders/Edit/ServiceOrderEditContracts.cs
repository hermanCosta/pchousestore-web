using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.ServiceOrders.Edit;

public sealed record EditServiceOrderLine(long? Id, long CatalogItemId, int Quantity, decimal UnitPrice, decimal Discount);

public sealed record EditServiceOrderCommand(
    long ServiceOrderId,
    long? DeviceId,
    string? NewDeviceBrand,
    string? NewDeviceModel,
    string? NewDeviceSerialNumber,
    IReadOnlyList<long>? FaultIds,
    IReadOnlyList<EditServiceOrderLine>? Lines,
    int? BadSector,
    string? Note,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderEditedDto(string Id, long DisplayNumber, string Status, DateTime UpdatedAtUtc,
    string EmployeeName, decimal TotalAmount, decimal BalanceDue);
public sealed record ServiceOrderEditResult(int StatusCode, ServiceOrderEditedDto Resource);
public sealed record ServiceOrderEditValidationError(string Field, string Code, string Message);

public sealed class ServiceOrderEditException(string code, string message, int statusCode,
    IReadOnlyList<ServiceOrderEditValidationError>? errors = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceOrderEditValidationError> Errors { get; } = errors ?? [];
}

public sealed class RetryableServiceOrderEditException(Exception innerException)
    : Exception("A transient ServiceOrder edit conflict occurred.", innerException);

public interface IServiceOrderEditRepository
{
    Task<ServiceOrderEditResult> EditAsync(EditServiceOrderCommand command, ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderEditCommandHandler
{
    Task<ServiceOrderEditResult> HandleAsync(EditServiceOrderCommand command,
        CancellationToken cancellationToken = default);
}
