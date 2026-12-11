namespace PcHouseStore.Application.ServiceOrders.Listing;

public sealed record ServiceOrderListQuery(
    string? Search = null,
    IReadOnlyList<string>? Statuses = null,
    DateTimeOffset? CreatedFrom = null,
    DateTimeOffset? CreatedTo = null,
    int Page = 1,
    int PageSize = 20,
    string SortBy = "createdAt",
    string SortDirection = "desc");

public sealed record ServiceOrderListCustomerDto(
    string Id,
    string DisplayName,
    string Phone,
    string? Email);

public sealed record ServiceOrderListDeviceDto(
    string Brand,
    string Model,
    string SerialNumber);

public sealed record ServiceOrderListItemDto(
    string Id,
    long DisplayNumber,
    string Status,
    string? TechnicalOutcome,
    DateTime CreatedAtUtc,
    ServiceOrderListCustomerDto Customer,
    ServiceOrderListDeviceDto Device,
    decimal BalanceDue);

public sealed record ServiceOrderListResponseDto(
    IReadOnlyList<ServiceOrderListItemDto> Items,
    int Page,
    int PageSize,
    long TotalItems,
    int TotalPages);

public sealed record ServiceOrderListValidationError(string Field, string Code, string Message);

public sealed class ServiceOrderListValidationException(
    IReadOnlyList<ServiceOrderListValidationError> errors)
    : Exception("One or more ServiceOrder list parameters are invalid.")
{
    public IReadOnlyList<ServiceOrderListValidationError> Errors { get; } = errors;
}

public interface IServiceOrderListRepository
{
    Task<ServiceOrderListResponseDto> ListAsync(
        long companyId,
        long shopId,
        ServiceOrderListQuery query,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderListQueryValidator
{
    IReadOnlyList<ServiceOrderListValidationError> Validate(ServiceOrderListQuery query);
}

public interface IServiceOrderListQueryHandler
{
    Task<ServiceOrderListResponseDto> HandleAsync(
        ServiceOrderListQuery query,
        CancellationToken cancellationToken = default);
}
