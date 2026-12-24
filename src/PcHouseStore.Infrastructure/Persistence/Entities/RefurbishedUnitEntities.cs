namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class RefurbishedConditionGradeRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public sealed class RefurbishedUnitAssetCodeCounterRecord
{
    public long CompanyId { get; set; }
    public long NextNumber { get; set; } = 1;
}

public sealed class RefurbishedUnitRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProductCatalogItemId { get; set; }
    public bool IsSerializedUnitProduct { get; private set; } = true;
    public long? CurrentShopId { get; set; }
    public string AssetCode { get; private set; } = string.Empty;
    public string? ManufacturerNameNormalized { get; set; }
    public string? SerialNumberNormalized { get; set; }
    public string Brand { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string? AcquisitionSource { get; set; }
    public string? AcquisitionReference { get; set; }
    public string? AcquisitionNotes { get; set; }
    public long ConditionGradeId { get; set; }
    public string FunctionalTestStatus { get; set; } = "NOT_TESTED";
    public string Status { get; set; } = "AVAILABLE";
    public string? Description { get; set; }
    public string? KnownCosmeticDefects { get; set; }
    public DateOnly AcquisitionDate { get; set; }
    public decimal AcquisitionCost { get; set; }
    public decimal SalePrice { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public long Version { get; set; } = 1;
}
