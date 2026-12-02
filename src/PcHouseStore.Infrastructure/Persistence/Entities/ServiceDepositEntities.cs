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
    public string Status { get; set; } = "OPEN";
    public bool ReviewRequired { get; set; }
    public string? TermsSnapshot { get; set; }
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
