using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Stock.Transfers;

public sealed record StockTransferListQuery(
    string? Search = null,
    string? Status = null,
    string Direction = "ALL",
    DateTimeOffset? CreatedFrom = null,
    DateTimeOffset? CreatedTo = null,
    int Page = 1,
    int PageSize = 20);

public sealed record StockTransferListItemDto(
    long Id,
    string Status,
    DateTime CreatedAtUtc,
    long SourceShopId,
    string SourceShopName,
    long DestinationShopId,
    string DestinationShopName,
    long CreatedByEmployeeId,
    DateTime? DispatchedAtUtc,
    DateTime? ReceivedAtUtc,
    int LineCount,
    long QuantityRequested,
    long QuantityDispatched,
    long QuantityReceived,
    long? CorrectsDiscrepancyId = null);

public sealed record StockTransferListPageDto(
    IReadOnlyList<StockTransferListItemDto> Items,
    int Page,
    int PageSize,
    long TotalCount,
    int TotalPages);

public sealed record StockTransferListValidationError(string Field, string Code, string Message);

public sealed class StockTransferListValidationException(IReadOnlyList<StockTransferListValidationError> errors)
    : Exception("The StockTransfer list query is invalid.")
{
    public IReadOnlyList<StockTransferListValidationError> Errors { get; } = errors;
}

public interface IStockTransferListRepository
{
    Task<StockTransferListPageDto> ListAsync(
        StockTransferListQuery query,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default);
}

public interface IStockTransferListQueryHandler
{
    Task<StockTransferListPageDto> HandleAsync(
        StockTransferListQuery query,
        CancellationToken cancellationToken = default);
}

public sealed class StockTransferListQueryValidator
{
    private static readonly HashSet<string> AllowedStatuses =
        ["DRAFT", "IN_TRANSIT", "PARTIALLY_RECEIVED", "RECEIVED", "CANCELLED"];

    public IReadOnlyList<StockTransferListValidationError> Validate(StockTransferListQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new List<StockTransferListValidationError>();
        if (query.Search is { Length: > 100 })
            errors.Add(new(nameof(query.Search), "too_long", "Search must not exceed 100 characters."));
        if (query.Page <= 0 || (query.PageSize > 0 && query.Page > int.MaxValue / query.PageSize))
            errors.Add(new(nameof(query.Page), "out_of_range", "Page must be a positive supported integer."));
        if (query.PageSize is < 1 or > 50)
            errors.Add(new(nameof(query.PageSize), "out_of_range", "PageSize must be between 1 and 50."));
        if (query.Direction.Trim().ToUpperInvariant() is not ("ALL" or "OUTGOING" or "INCOMING"))
            errors.Add(new(nameof(query.Direction), "invalid_direction", "Direction must be ALL, OUTGOING or INCOMING."));
        if (query.Status is not null && !AllowedStatuses.Contains(query.Status.Trim().ToUpperInvariant()))
            errors.Add(new(nameof(query.Status), "invalid_status", "The requested StockTransfer status is not supported."));
        if (query.CreatedFrom.HasValue && query.CreatedTo.HasValue && query.CreatedFrom > query.CreatedTo)
            errors.Add(new(nameof(query.CreatedFrom), "invalid_range", "CreatedFrom must not be later than CreatedTo."));
        return errors;
    }
}

public sealed class StockTransferListQueryHandler(
    StockTransferListQueryValidator validator,
    IStockTransferListRepository repository,
    IShopSessionContext shopSession) : IStockTransferListQueryHandler
{
    public Task<StockTransferListPageDto> HandleAsync(
        StockTransferListQuery query,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(query);
        if (errors.Count > 0)
            throw new StockTransferListValidationException(errors);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("An active ShopSession is required.");

        var normalized = query with
        {
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
            Status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim().ToUpperInvariant(),
            Direction = query.Direction.Trim().ToUpperInvariant()
        };
        return repository.ListAsync(normalized, shopSession.CompanyId, shopSession.ShopId, cancellationToken);
    }
}
