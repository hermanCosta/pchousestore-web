using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Sales.Listing;

public sealed class SaleListQueryValidator : ISaleListQueryValidator
{
    private static readonly HashSet<string> AllowedStatuses = ["OPEN", "DELIVERED", "CANCELLED"];

    public IReadOnlyList<SaleListValidationError> Validate(SaleListQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new List<SaleListValidationError>();

        if (query.Search is { Length: > 100 })
            errors.Add(new(nameof(query.Search), "too_long", "Search must not exceed 100 characters."));
        if (query.Page <= 0)
            errors.Add(new(nameof(query.Page), "must_be_positive", "Page must be a positive integer."));
        if (query.PageSize is < 1 or > 100)
            errors.Add(new(nameof(query.PageSize), "out_of_range", "PageSize must be between 1 and 100."));
        if (query.Page > 0 && query.PageSize > 0 && query.Page > int.MaxValue / query.PageSize)
            errors.Add(new(nameof(query.Page), "out_of_range", "The requested page is outside the supported range."));
        if (!string.Equals(query.SortBy, "createdAt", StringComparison.OrdinalIgnoreCase))
            errors.Add(new(nameof(query.SortBy), "unsupported_sort", "Only createdAt sorting is supported."));
        if (query.SortDirection is not ("asc" or "desc"))
            errors.Add(new(nameof(query.SortDirection), "unsupported_direction", "SortDirection must be asc or desc."));
        if (query.CreatedFrom.HasValue && query.CreatedTo.HasValue && query.CreatedFrom > query.CreatedTo)
            errors.Add(new(nameof(query.CreatedFrom), "invalid_range", "CreatedFrom must not be later than CreatedTo."));

        if (query.Statuses is not null)
        {
            if (query.Statuses.Count == 0)
                errors.Add(new(nameof(query.Statuses), "invalid_status", "At least one status is required when the status filter is supplied."));
            foreach (var status in query.Statuses)
            {
                if (!AllowedStatuses.Contains(status.Trim().ToUpperInvariant()))
                    errors.Add(new(nameof(query.Statuses), "invalid_status", $"Status '{status}' is not supported."));
            }
        }

        return errors;
    }
}

public sealed class SaleListQueryHandler(
    ISaleListQueryValidator validator,
    ISaleListRepository repository,
    IShopSessionContext shopSession) : ISaleListQueryHandler
{
    public Task<SaleListPageDto> HandleAsync(SaleListQuery query, CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(query);
        if (errors.Count > 0)
            throw new SaleListValidationException(errors);

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("An active ShopSession is required.");

        var normalized = query with
        {
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
            Statuses = query.Statuses?.Select(status => status.Trim().ToUpperInvariant()).Distinct().ToArray(),
            SortBy = "createdAt",
            SortDirection = query.SortDirection.ToLowerInvariant()
        };
        return repository.ListAsync(normalized, cancellationToken);
    }
}


public sealed class SaleDetailsQueryHandler(
    ISaleListRepository repository,
    IShopSessionContext shopSession) : ISaleDetailsQueryHandler
{
    public async Task<SaleDetailsDto> HandleAsync(
        SaleDetailsQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.SaleId <= 0)
            throw new SaleListValidationException([
                new(nameof(query.SaleId), "must_be_positive", "SaleId must be a positive identifier.")
            ]);

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("An active ShopSession is required.");

        return await repository.GetDetailsAsync(query.SaleId, cancellationToken)
            ?? throw new SaleDetailsNotFoundException();
    }
}
