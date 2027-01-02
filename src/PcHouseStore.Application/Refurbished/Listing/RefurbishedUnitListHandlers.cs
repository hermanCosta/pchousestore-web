using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Refurbished.Listing;

public sealed class RefurbishedUnitListQueryValidator : IRefurbishedUnitListQueryValidator
{
    private static readonly HashSet<string> AllowedStatuses =
    [
        "AVAILABLE", "RESERVED", "IN_TRANSIT", "SOLD", "QUARANTINED", "DISPOSED"
    ];

    private static readonly HashSet<string> AllowedSortFields =
    [
        "createdAt", "assetCode", "brand", "model", "status", "acquisitionDate", "acquisitionCost", "salePrice"
    ];

    public IReadOnlyList<RefurbishedUnitListValidationError> Validate(RefurbishedUnitListQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new List<RefurbishedUnitListValidationError>();

        if (query.Page <= 0)
            errors.Add(new("page", "must_be_positive", "Page must be a positive integer."));
        if (query.PageSize is <= 0 or > 100)
            errors.Add(new("pageSize", "out_of_range", "PageSize must be between 1 and 100."));
        if (query.Page > 0 && query.PageSize > 0 &&
            (long)(query.Page - 1) * query.PageSize > int.MaxValue)
            errors.Add(new("page", "out_of_range", "The requested page is too large."));
        if (query.ProductCategoryId is <= 0)
            errors.Add(new("productCategoryId", "must_be_positive", "Product category identifier must be positive."));
        if (query.ProductCatalogItemId is <= 0)
            errors.Add(new("productCatalogItemId", "must_be_positive", "Product catalogue item identifier must be positive."));
        if (query.CurrentShopId is <= 0)
            errors.Add(new("currentShopId", "must_be_positive", "Shop identifier must be positive."));
        if (query.AcquisitionDateFrom is DateOnly from && query.AcquisitionDateTo is DateOnly to && to < from)
            errors.Add(new("acquisitionDateTo", "must_not_precede_from", "Acquisition date to must not precede acquisition date from."));
        if (!AllowedSortFields.Contains(query.SortBy))
            errors.Add(new("sortBy", "unsupported_value", "sortBy must be createdAt, assetCode, brand, model, status, acquisitionDate, acquisitionCost or salePrice."));
        if (!string.Equals(query.SortDirection, "asc", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase))
            errors.Add(new("sortDirection", "unsupported_value", "sortDirection must be asc or desc."));
        if (query.GradeCode is not null && query.GradeCode.Trim().ToUpperInvariant() is not ("A" or "B" or "C"))
            errors.Add(new("gradeCode", "unsupported_value", "gradeCode must be A, B or C."));
        if (query.Statuses is not null)
        {
            for (var index = 0; index < query.Statuses.Count; index++)
            {
                var status = query.Statuses[index]?.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(status) || !AllowedStatuses.Contains(status))
                    errors.Add(new($"status[{index}]", "unsupported_value", "A supplied RefurbishedUnit status is not supported."));
            }
        }

        return errors;
    }
}

public sealed class RefurbishedUnitListQueryHandler(
    IRefurbishedUnitListRepository repository,
    IShopSessionContext shopSession,
    IRefurbishedUnitListQueryValidator validator) : IRefurbishedUnitListQueryHandler
{
    public async Task<RefurbishedUnitListResponseDto> HandleAsync(
        RefurbishedUnitListQuery query,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(query);
        if (errors.Count > 0) throw new RefurbishedUnitListValidationException(errors);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        var normalized = query with
        {
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
            Statuses = query.Statuses?.Select(x => x.Trim().ToUpperInvariant()).Distinct().ToArray(),
            GradeCode = query.GradeCode?.Trim().ToUpperInvariant(),
            SortDirection = query.SortDirection.Trim().ToLowerInvariant()
        };

        return await repository.ListAsync(shopSession.CompanyId, normalized, cancellationToken);
    }
}
