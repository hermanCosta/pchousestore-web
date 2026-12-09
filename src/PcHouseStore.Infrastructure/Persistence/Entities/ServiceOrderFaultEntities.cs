namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ServiceOrderFaultRecord
{
    public long Id { get; set; }
    public long ServiceOrderId { get; set; }
    public long FaultId { get; set; }
    public string DescriptionSnapshot { get; set; } = string.Empty;
    public DateTime? RemovedAt { get; set; }
}

public sealed class IdempotencyRecord
{
    public long Id { get; set; }
    public long ShopId { get; set; }
    public string OperationCode { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public long ResourceId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public string RequestHash { get; set; } = string.Empty;
    public int? ResponseStatus { get; set; }
    public string? ResponseBody { get; set; }
    public string? ResponseLocation { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
}
