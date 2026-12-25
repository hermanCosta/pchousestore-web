namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class RefurbishedUnitEventRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RefurbishedUnitId { get; set; }
    public long EmployeeId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
}

public sealed class RefurbishedUnitAcquisitionCostHistoryRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RefurbishedUnitId { get; set; }
    public long EmployeeId { get; set; }
    public decimal? PreviousAmount { get; set; }
    public decimal NewAmount { get; set; }
    public DateTime RecordedAt { get; set; }
    public string? Reason { get; set; }
}

public sealed class RefurbishedUnitSalePriceHistoryRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RefurbishedUnitId { get; set; }
    public long EmployeeId { get; set; }
    public decimal? PreviousAmount { get; set; }
    public decimal NewAmount { get; set; }
    public DateTime RecordedAt { get; set; }
    public string? Reason { get; set; }
}
