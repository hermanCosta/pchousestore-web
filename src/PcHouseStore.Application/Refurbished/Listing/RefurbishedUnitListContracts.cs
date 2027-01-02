namespace PcHouseStore.Application.Refurbished.Listing;

public sealed record RefurbishedUnitListQuery(
    string? Search = null,
    IReadOnlyList<string>? Statuses = null,
    long? ProductCategoryId = null,
    string? GradeCode = null,
    long? CurrentShopId = null,
    DateOnly? AcquisitionDateFrom = null,
    DateOnly? AcquisitionDateTo = null,
    int Page = 1,
    int PageSize = 25,
    string SortBy = "createdAt",
    string SortDirection = "desc",
    long? ProductCatalogItemId = null,
    bool ExcludeLinkedToNonCancelledSale = false);

public sealed record RefurbishedUnitListItemDto(
    string Id,
    string AssetCode,
    long ProductCatalogItemId,
    string ProductCategory,
    string Brand,
    string Model,
    string? ManufacturerName,
    string? SerialNumber,
    string GradeCode,
    string GradeName,
    string Status,
    string FunctionalTestStatus,
    long? CurrentShopId,
    string? CurrentShopName,
    DateOnly AcquisitionDate,
    decimal AcquisitionCost,
    decimal SalePrice,
    DateTime CreatedAtUtc);

public sealed record RefurbishedUnitListResponseDto(
    IReadOnlyList<RefurbishedUnitListItemDto> Items,
    int Page,
    int PageSize,
    long TotalItems,
    int TotalPages);

public sealed record RefurbishedUnitListValidationError(string Field, string Code, string Message);

public sealed class RefurbishedUnitListValidationException(
    IReadOnlyList<RefurbishedUnitListValidationError> errors)
    : Exception("One or more RefurbishedUnit list parameters are invalid.")
{
    public IReadOnlyList<RefurbishedUnitListValidationError> Errors { get; } = errors;
}

public interface IRefurbishedUnitListRepository
{
    Task<RefurbishedUnitListResponseDto> ListAsync(
        long companyId,
        RefurbishedUnitListQuery query,
        CancellationToken cancellationToken = default);
}

public interface IRefurbishedUnitListQueryValidator
{
    IReadOnlyList<RefurbishedUnitListValidationError> Validate(RefurbishedUnitListQuery query);
}

public interface IRefurbishedUnitListQueryHandler
{
    Task<RefurbishedUnitListResponseDto> HandleAsync(
        RefurbishedUnitListQuery query,
        CancellationToken cancellationToken = default);
}
