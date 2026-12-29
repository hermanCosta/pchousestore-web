namespace PcHouseStore.Application.Refurbished.Details;

public sealed record RefurbishedUnitAttributeDto(
    long DefinitionId,
    string Code,
    string Name,
    string DataType,
    string? UnitOfMeasure,
    string? TextValue,
    decimal? NumberValue,
    bool? BooleanValue,
    DateOnly? DateValue,
    string? OptionValue);

public sealed record RefurbishedUnitAccessoryDto(
    string Name,
    string Status,
    string? Notes,
    int DisplayOrder);

public sealed record RefurbishedUnitHistoryEntryDto(
    long Id,
    string EventType,
    DateTime OccurredAtUtc,
    long EmployeeId,
    string Reason,
    string? BeforeJson,
    string? AfterJson);

public sealed record RefurbishedUnitAmountHistoryEntryDto(
    long Id,
    decimal? PreviousAmount,
    decimal NewAmount,
    DateTime RecordedAtUtc,
    long EmployeeId,
    string? Reason);

public sealed record RefurbishedUnitInspectionDto(
    long Id,
    long ShopId,
    long EmployeeId,
    string EmployeeName,
    string ShopName,
    string GradeCode,
    string FunctionalTestStatus,
    string ChecklistVersion,
    string RequiredItemConfigurationSnapshotJson,
    string ChecklistResultsJson,
    string KnownCosmeticDefects,
    string MissingAccessoriesJson,
    DateTime InspectedAtUtc,
    string? Notes);

public sealed record RefurbishedUnitImageMetadataDto(
    long Id,
    string ContentType,
    long LengthBytes,
    int DisplayOrder,
    DateTime AddedAtUtc);

public sealed record RefurbishedUnitDetailsDto(
    string Id,
    string AssetCode,
    long ProductCatalogItemId,
    string ProductName,
    string ProductCategory,
    string? Sku,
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
    string? AcquisitionSource,
    string? AcquisitionReference,
    string? AcquisitionNotes,
    string? Description,
    string? KnownCosmeticDefects,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version,
    IReadOnlyList<RefurbishedUnitAttributeDto> Attributes,
    IReadOnlyList<RefurbishedUnitAccessoryDto> Accessories,
    IReadOnlyList<RefurbishedUnitHistoryEntryDto> Events,
    IReadOnlyList<RefurbishedUnitAmountHistoryEntryDto> AcquisitionCostHistory,
    IReadOnlyList<RefurbishedUnitAmountHistoryEntryDto> SalePriceHistory,
    IReadOnlyList<RefurbishedUnitInspectionDto> Inspections,
    IReadOnlyList<RefurbishedUnitImageMetadataDto> Images);

public interface IRefurbishedUnitDetailsRepository
{
    Task<RefurbishedUnitDetailsDto?> GetAsync(
        long companyId,
        long refurbishedUnitId,
        CancellationToken cancellationToken = default);
}

public interface IRefurbishedUnitDetailsQueryHandler
{
    Task<RefurbishedUnitDetailsDto?> HandleAsync(
        long refurbishedUnitId,
        CancellationToken cancellationToken = default);
}
