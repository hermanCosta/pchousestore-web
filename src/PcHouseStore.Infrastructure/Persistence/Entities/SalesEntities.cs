namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class SaleRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long CustomerId { get; set; }
    public long CreatedByEmployeeId { get; set; }
    public string Status { get; set; } = "OPEN";
    public string CurrencyCode { get; set; } = "EUR";
    public decimal Total { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public long? DeliveredByEmployeeId { get; set; }
    public DateTime? CancelledAt { get; set; }
    public long? CancelledByEmployeeId { get; set; }
}

public sealed class SaleItemRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SaleId { get; set; }
    public long CatalogItemId { get; set; }
    public long? RefurbishedUnitId { get; set; }
    public string ItemKindSnapshot { get; set; } = string.Empty;
    public string DescriptionSnapshot { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public sealed class SaleEventRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long SaleId { get; set; }
    public long EmployeeId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public string PayloadJson { get; set; } = "{}";
}
