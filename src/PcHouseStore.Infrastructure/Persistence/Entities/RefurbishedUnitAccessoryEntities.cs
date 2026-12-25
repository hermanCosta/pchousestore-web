namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class RefurbishedUnitAccessoryRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RefurbishedUnitId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = "INCLUDED";
    public string? Notes { get; set; }
    public int DisplayOrder { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
