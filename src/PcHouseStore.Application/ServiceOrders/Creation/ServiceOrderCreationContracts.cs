using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.ServiceOrders.Creation;

public sealed record NewServiceOrderDevice(string? Brand, string? Model, string? SerialNumber);

public sealed record ServiceOrderCreationLine(long CatalogItemId, int Quantity, decimal Discount = 0m);

public sealed record CreateServiceOrderCommand(
    long CustomerId,
    long? DeviceId,
    NewServiceOrderDevice? NewDevice,
    IReadOnlyList<long>? FaultIds,
    IReadOnlyList<ServiceOrderCreationLine>? Lines,
    int? BadSector,
    string? InitialNote,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderCreatedCustomer(string Id, string Name, string Phone);
public sealed record ServiceOrderCreatedDevice(string Id, string Brand, string Model, string SerialNumber);
public sealed record ServiceOrderCreatedLine(
    string Id,
    string ItemType,
    string CatalogueItemId,
    string Name,
    string? Description,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal);
public sealed record ServiceOrderCreatedFault(string Id, string Name);
public sealed record ServiceOrderCreatedHistoryEntry(
    string Id,
    string Content,
    string EmployeeName,
    DateTime CreatedAtUtc,
    string EntryType);

public sealed record ServiceOrderCreatedDto(
    string Id,
    long DisplayNumber,
    string Status,
    string? TechnicalOutcome,
    DateTime CreatedAtUtc,
    ServiceOrderCreatedCustomer Customer,
    ServiceOrderCreatedDevice Device,
    IReadOnlyList<ServiceOrderCreatedLine> Lines,
    IReadOnlyList<ServiceOrderCreatedFault> Faults,
    int? BadSector,
    decimal TotalAmount,
    decimal BalanceDue,
    IReadOnlyList<ServiceOrderCreatedHistoryEntry> History);

public sealed record ServiceOrderCreationResult(ServiceOrderCreatedDto Resource, string Location);

public sealed record ServiceOrderCreationValidationError(string Field, string Code, string Message);

public sealed class ServiceOrderCreationException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServiceOrderCreationValidationError>? errors = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceOrderCreationValidationError> Errors { get; } = errors ?? [];
}

public sealed class RetryableServiceOrderCreationException(Exception innerException)
    : Exception("A transient ServiceOrder creation conflict occurred.", innerException);

public interface IServiceOrderCreationValidator
{
    IReadOnlyList<ServiceOrderCreationValidationError> Validate(CreateServiceOrderCommand command);
}

public interface IServiceOrderCreationRepository
{
    Task<ServiceOrderCreationResult> CreateAsync(
        CreateServiceOrderCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderCreationCommandHandler
{
    Task<ServiceOrderCreationResult> HandleAsync(
        CreateServiceOrderCommand command,
        CancellationToken cancellationToken = default);
}
