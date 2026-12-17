namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class StockReturnRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long? SaleId { get; set; }
    public long? ServiceOrderId { get; set; }
    public long? RefundPaymentTransactionId { get; set; }
    public long EmployeeId { get; set; }
    public string Status { get; set; } = "RECEIVED";
    public DateTime ReturnedAt { get; set; }
    public string? Notes { get; set; }
}

public sealed class StockReturnLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long StockReturnId { get; set; }
    public long? SaleId { get; set; }
    public long? ServiceOrderId { get; set; }
    public long? SaleItemId { get; set; }
    public long? ServiceOrderItemId { get; set; }
    public long ProductCatalogItemId { get; set; }
    public string SourceItemType { get; set; } = "PRODUCT";
    public int QuantityReceived { get; set; }
    public string InspectionStatus { get; set; } = "PENDING_INSPECTION";
    public string? Disposition { get; set; }
    public long? InspectedByEmployeeId { get; set; }
    public DateTime? InspectedAt { get; set; }
    public string? Notes { get; set; }
}
