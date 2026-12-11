using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.ServiceOrders.Listing;

public sealed class ServiceOrderListQueryValidator : IServiceOrderListQueryValidator
{
    private static readonly HashSet<string> AllowedStatuses =
    [
        "CREATED", "IN_PROGRESS", "AWAITING_PARTS", "FIXED", "NOT_FIXED", "PICKED", "CANCELLED"
    ];

    public IReadOnlyList<ServiceOrderListValidationError> Validate(ServiceOrderListQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new List<ServiceOrderListValidationError>();

        if (query.Page <= 0)
            errors.Add(new("page", "must_be_positive", "Page must be a positive integer."));
        if (query.PageSize is <= 0 or > 100)
            errors.Add(new("pageSize", "out_of_range", "PageSize must be between 1 and 100."));
        if (query.Page > 0 && query.PageSize > 0 &&
            (long)(query.Page - 1) * query.PageSize > int.MaxValue)
            errors.Add(new("page", "out_of_range", "The requested page is too large."));
        if (query.CreatedFrom is DateTimeOffset from &&
            query.CreatedTo is DateTimeOffset to && to <= from)
            errors.Add(new("createdTo", "must_be_after_created_from", "createdTo must be later than createdFrom."));
        if (!string.Equals(query.SortBy, "createdAt", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(query.SortBy, "displayNumber", StringComparison.OrdinalIgnoreCase))
            errors.Add(new("sortBy", "unsupported_value", "sortBy must be createdAt or displayNumber."));
        if (!string.Equals(query.SortDirection, "asc", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase))
            errors.Add(new("sortDirection", "unsupported_value", "sortDirection must be asc or desc."));

        if (query.Statuses is not null)
        {
            for (var index = 0; index < query.Statuses.Count; index++)
            {
                var status = query.Statuses[index]?.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(status) || !AllowedStatuses.Contains(status))
                    errors.Add(new($"status[{index}]", "unsupported_value", "A supplied ServiceOrder status is not supported."));
            }
        }

        return errors;
    }
}

public sealed class ServiceOrderListQueryHandler(
    IServiceOrderListRepository repository,
    IShopSessionContext shopSession,
    IServiceOrderListQueryValidator validator) : IServiceOrderListQueryHandler
{
    public async Task<ServiceOrderListResponseDto> HandleAsync(
        ServiceOrderListQuery query,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(query);
        if (errors.Count > 0) throw new ServiceOrderListValidationException(errors);

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        var normalized = query with
        {
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
            Statuses = query.Statuses?.Select(status => status.Trim().ToUpperInvariant()).Distinct().ToArray(),
            SortBy = query.SortBy.Trim(),
            SortDirection = query.SortDirection.Trim().ToLowerInvariant()
        };

        return await repository.ListAsync(
            shopSession.CompanyId,
            shopSession.ShopId,
            normalized,
            cancellationToken);
    }
}
