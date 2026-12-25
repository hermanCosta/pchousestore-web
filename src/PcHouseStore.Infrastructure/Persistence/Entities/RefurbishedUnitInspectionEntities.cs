namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class RefurbishedUnitInspectionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RefurbishedUnitId { get; set; }
    public long ShopId { get; set; }
    public long EmployeeId { get; set; }
    public long ConditionGradeId { get; set; }
    public string FunctionalTestStatus { get; set; } = "NOT_TESTED";
    public string ChecklistVersion { get; set; } = string.Empty;
    public string RequiredItemConfigurationSnapshotJson { get; set; } = "[]";
    public string ChecklistResultsJson { get; set; } = "[]";
    public string KnownCosmeticDefects { get; set; } = string.Empty;
    public string MissingAccessoriesJson { get; set; } = "[]";
    public DateTime InspectedAt { get; set; }
    public string? Notes { get; set; }
}
