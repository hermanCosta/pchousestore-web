using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.ServiceOrders.History;

public sealed record ServiceOrderHistoryFilter(
    IReadOnlyCollection<string>? EntryTypes = null,
    long? EmployeeId = null,
    long? ShopId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null);

public sealed record ServiceOrderHistoryQuery(
    long ServiceOrderId,
    ServiceOrderHistoryFilter? Filters = null,
    string? Cursor = null);

public sealed record ServiceOrderHistoryEntryDto(
    long Id,
    string EntryType,
    string Description,
    string EmployeeName,
    string ShopName,
    DateTime CreatedAtUtc,
    bool IsContextOnly,
    IReadOnlyList<ServiceOrderHistoryEntryDto> Corrections);

public sealed record ServiceOrderHistoryPageDto(
    IReadOnlyList<ServiceOrderHistoryEntryDto> Items,
    string? NextCursor);

public sealed record ServiceOrderHistoryReadEntry(
    long Id,
    string EntryType,
    string Description,
    string EmployeeName,
    string ShopName,
    DateTime CreatedAtUtc,
    bool IsContextOnly,
    IReadOnlyList<ServiceOrderHistoryReadEntry> Corrections);

public sealed record ServiceOrderHistoryReadPage(
    IReadOnlyList<ServiceOrderHistoryReadEntry> Items,
    string? NextCursor);

public enum ServiceOrderHistorySourceType
{
    ServiceOrderEvent,
    PaymentTransaction,
    DepositApplication,
    ServiceOrderTransferEvent
}

public sealed record ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType Type, long Id);

/// <summary>Server-derived scope and actor data for an append staged in the caller's DbContext transaction.</summary>
public sealed record ServiceOrderHistoryAppendData(
    long CompanyId,
    long ServiceOrderId,
    long ShopId,
    long EmployeeId,
    string EmployeeNameSnapshot,
    string EntryType,
    string Description,
    DateTime CreatedAtUtc,
    ServiceOrderHistorySourceReference? Source = null);

public sealed record AddServiceOrderHistoryNoteCommand(
    long ServiceOrderId,
    string Description,
    EmployeeCredentialChallenge EmployeeCredentials);

public sealed record ServiceOrderHistoryValidationError(string Field, string Code, string Message);

public sealed class ServiceOrderHistoryValidationException(
    IReadOnlyList<ServiceOrderHistoryValidationError> errors)
    : Exception("The service order history request is invalid.")
{
    public IReadOnlyList<ServiceOrderHistoryValidationError> Errors { get; } = errors;
}

public sealed class ServiceOrderHistoryNoteException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServiceOrderHistoryValidationError>? errors = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceOrderHistoryValidationError> Errors { get; } = errors ?? [];
}

public sealed class InvalidServiceOrderHistoryCursorException : Exception
{
    public InvalidServiceOrderHistoryCursorException()
        : base("The service order history cursor is invalid or incompatible with this request.")
    {
    }
}

public sealed class ServiceOrderHistoryNotFoundException : Exception
{
    public ServiceOrderHistoryNotFoundException()
        : base("The ServiceOrder History is not available in the active Shop.") { }
}

public interface IServiceOrderHistoryRepository
{
    Task<ServiceOrderHistoryReadPage> GetPageAsync(
        long serviceOrderId,
        long companyId,
        long activeShopId,
        ServiceOrderHistoryFilter? filters = null,
        string? cursor = null,
        CancellationToken cancellationToken = default);

    Task<bool> IsOrderInActiveShopAsync(
        long serviceOrderId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default);

    /// <summary>Adds to the caller's unit of work; implementations must not save or commit independently.</summary>
    void StageAppend(ServiceOrderHistoryAppendData entry);
}

public interface IServiceOrderHistoryQueryHandler
{
    Task<ServiceOrderHistoryPageDto> HandleAsync(
        ServiceOrderHistoryQuery query,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderHistoryNoteCommandHandler
{
    Task HandleAsync(
        AddServiceOrderHistoryNoteCommand command,
        CancellationToken cancellationToken = default);
}

/// <summary>Commits History entries staged by the command handler in the scoped unit of work.</summary>
public interface IServiceOrderHistoryCommitter
{
    Task CommitAsync(CancellationToken cancellationToken = default);
}
