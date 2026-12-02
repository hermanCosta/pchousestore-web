namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ServiceOrderEventRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ServiceOrderId { get; set; }
    public long ShopId { get; set; }
    public long EmployeeId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? PayloadJson { get; set; }
    public DateTime OccurredAt { get; set; }
}
