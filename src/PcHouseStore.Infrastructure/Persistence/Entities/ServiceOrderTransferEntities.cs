namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ServiceOrderTransferRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ServiceOrderId { get; set; }
    public long SourceShopId { get; set; }
    public long DestinationShopId { get; set; }
    public string Status { get; set; } = "DRAFT";
    public long CreatedByEmployeeId { get; set; }
    public long? DispatchedByEmployeeId { get; set; }
    public long? ReceivedByEmployeeId { get; set; }
    public long? RejectedByEmployeeId { get; set; }
    public long? ReturnDispatchedByEmployeeId { get; set; }
    public long? ReturnedToSourceByEmployeeId { get; set; }
    public long? CancelledByEmployeeId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DispatchedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateTime? RejectedAt { get; set; }
    public DateTime? ReturnDispatchedAt { get; set; }
    public DateTime? ReturnedToSourceAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public decimal OpenBalanceTransferred { get; set; }
    public decimal HeldDepositLiabilityTransferred { get; set; }
    public long Version { get; set; } = 1;
}
