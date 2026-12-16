namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ServicePartRequirementRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long ServiceOrderId { get; set; }
    public long ServiceOrderItemId { get; set; }
    public long ProductCatalogItemId { get; set; }
    public string SourceItemType { get; set; } = "PRODUCT";
    public int RequiredQuantity { get; set; }
    public bool BlocksWork { get; set; } = true;
    public string Status { get; set; } = "OPEN";
    public long CreatedByEmployeeId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}
