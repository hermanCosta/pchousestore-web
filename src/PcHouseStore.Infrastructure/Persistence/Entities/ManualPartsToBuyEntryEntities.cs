namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ManualPartsToBuyEntryRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long? ProductCatalogItemId { get; set; }
    public string? Description { get; set; }
    public int Quantity { get; set; } = 1;
    public ICollection<ManualPartsToBuyReferenceRecord> References { get; set; } = new List<ManualPartsToBuyReferenceRecord>();
    public long CreatedByEmployeeId { get; set; }
    public DateTime CreatedAt { get; set; }
    public long UpdatedByEmployeeId { get; set; }
    public DateTime UpdatedAt { get; set; }
}
