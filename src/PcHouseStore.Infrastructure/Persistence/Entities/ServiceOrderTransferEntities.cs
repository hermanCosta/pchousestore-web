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

public sealed class ServiceOrderTransferFinancialEventRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ServiceOrderTransferId { get; set; }
    public long ServiceOrderId { get; set; }
    public long SourceShopId { get; set; }
    public long DestinationShopId { get; set; }
    public long EmployeeId { get; set; }
    public string EmployeeNameSnapshot { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public string CurrencyCode { get; set; } = "EUR";
    public DateTime CreatedAt { get; set; }
}

public sealed class ServiceOrderTransferEventRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ServiceOrderTransferId { get; set; }
    public long ServiceOrderId { get; set; }
    public long SourceShopId { get; set; }
    public long DestinationShopId { get; set; }
    public long ActorShopId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public long EmployeeId { get; set; }
    public string EmployeeNameSnapshot { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? DeviceCondition { get; set; }
    public string? Observations { get; set; }
    public long? FinancialEventId { get; set; }
    public string? OutcomeReference { get; set; }
    public DateTime OccurredAt { get; set; }
    public string? PayloadJson { get; set; }
}
