namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ServiceDepositRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long OriginShopId { get; set; }
    public long ShopId { get; set; }
    public long ServiceOrderId { get; set; }
    public string Purpose { get; set; } = "OTHER";
    public string CurrencyCode { get; set; } = "EUR";
    public decimal TargetAmount { get; set; }
    public decimal AvailableHeld { get; set; }
    public DateTime? ValidUntil { get; set; }
    public string Status { get; set; } = "OPEN";
    public bool ReviewRequired { get; set; }
    public string TermsSnapshot { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public long CreatedByEmployeeId { get; set; }
}

public sealed class DepositApplicationRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long ServiceDepositId { get; set; }
    public long ServiceOrderId { get; set; }
    public long? ServiceOrderItemId { get; set; }
    public decimal AmountApplied { get; set; }
    public long EmployeeId { get; set; }
    public DateTime AppliedAt { get; set; }
}

public sealed class ServiceDepositEventRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ServiceDepositId { get; set; }
    public long ServiceOrderId { get; set; }
    public long ShopId { get; set; }
    public long EmployeeId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public long? PaymentTransactionId { get; set; }
    public long? DepositApplicationId { get; set; }
    public string? Reason { get; set; }
    public string? TermsSnapshot { get; set; }
    public string? EvidenceReference { get; set; }
    public DateTime OccurredAt { get; set; }
}
