namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ServiceOrderHistoryRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ServiceOrderId { get; set; }
    public long ShopId { get; set; }
    public long EmployeeId { get; set; }
    public string EmployeeNameSnapshot { get; set; } = string.Empty;
    public string EntryType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
    public long? ServiceOrderEventId { get; set; }
    public long? PaymentTransactionId { get; set; }
    public long? DepositApplicationId { get; set; }
    public long? ServiceOrderTransferEventId { get; set; }
    public long? CorrectsHistoryEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
}
