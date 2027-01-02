namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class InventoryReservationRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long? ServiceOrderId { get; set; }
    public long? SaleId { get; set; }
    public long CreatedByEmployeeId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Status { get; set; } = "ACTIVE";
}

public sealed class InventoryReservationLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long? ServiceOrderId { get; set; }
    public long? SaleId { get; set; }
    public long ReservationId { get; set; }
    public long? ServiceOrderItemId { get; set; }
    public long? SaleItemId { get; set; }
    public long ProductCatalogItemId { get; set; }
    public long? ShopInventoryId { get; set; }
    public long? RefurbishedUnitId { get; set; }
    public string SourceItemType { get; set; } = "PRODUCT";
    public int QuantityRequested { get; set; }
    public int QuantityReserved { get; set; }
    public int QuantityConsumed { get; set; }
    public int QuantityReversed { get; set; }
    public int QuantityReleased { get; set; }
}
