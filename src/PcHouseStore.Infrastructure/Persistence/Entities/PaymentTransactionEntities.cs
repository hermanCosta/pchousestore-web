namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class PaymentTransactionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long EmployeeId { get; set; }
    public long? SaleId { get; set; }
    public long? ServiceOrderId { get; set; }
    public long? ServiceDepositId { get; set; }
    public string Kind { get; set; } = "PAYMENT";
    public decimal AmountApplied { get; set; }
    public string CurrencyCode { get; set; } = "EUR";
    public decimal CashRoundingAdjustment { get; set; }
    public long? OriginalTransactionId { get; set; }
    public string Status { get; set; } = "PENDING";
    public string? ProviderReference { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SettledAt { get; set; }
}

public sealed class PaymentAllocationRecord
{
    public long Id { get; set; }
    public long PaymentTransactionId { get; set; }
    public long PaymentMethodId { get; set; }
    public decimal AmountApplied { get; set; }
    public decimal? AmountTendered { get; set; }
    public decimal? ChangeAmount { get; set; }
    public decimal? CashPaidOut { get; set; }
    public decimal? CardRefundedAmount { get; set; }
    public long? OriginalPaymentAllocationId { get; set; }
    public string? ProviderReference { get; set; }
    public string MetadataJson { get; set; } = "{}";
}
