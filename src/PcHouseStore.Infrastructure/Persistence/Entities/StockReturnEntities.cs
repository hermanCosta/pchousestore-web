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
