namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class DailyClosingRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public string CurrencyCode { get; set; } = "EUR";
    public string Status { get; set; } = "OPEN";
    public decimal OpeningFloat { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? CashVariance { get; set; }
    public string? VarianceReason { get; set; }
    public long OpenedByEmployeeId { get; set; }
    public DateTime OpenedAt { get; set; }
    public long? ClosedByEmployeeId { get; set; }
    public DateTime? ClosedAt { get; set; }
}

public sealed class DailyClosingCashCountRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long DailyClosingId { get; set; }
    public decimal Denomination { get; set; }
    public int Quantity { get; set; }
    public decimal Subtotal { get; set; }
}

public sealed class CashMovementRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long DailyClosingId { get; set; }
    public long EmployeeId { get; set; }
    public string MovementType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
}

public sealed class DailyClosingCorrectionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long DailyClosingId { get; set; }
    public long EmployeeId { get; set; }
    public decimal SignedAmount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
