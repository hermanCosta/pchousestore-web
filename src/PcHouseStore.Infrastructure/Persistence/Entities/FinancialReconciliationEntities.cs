namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class FinancialReconciliationRunRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public string Trigger { get; set; } = "MANUAL";
    public string InitiatorType { get; set; } = "EMPLOYEE";
    public long? InitiatedByEmployeeId { get; set; }
    public string CheckSetVersion { get; set; } = "FIN-01-V1";
    public string Status { get; set; } = "RUNNING";
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
    public int InfoCount { get; set; }
    public string ScopeJson { get; set; } = "{}";
}

public sealed class FinancialReconciliationFindingRecord
{
    public long Id { get; set; }
    public long RunId { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public string CheckCode { get; set; } = string.Empty;
    public string Severity { get; set; } = "ERROR";
    public string AggregateType { get; set; } = string.Empty;
    public string AggregateId { get; set; } = string.Empty;
    public decimal? ExpectedAmount { get; set; }
    public decimal? ObservedAmount { get; set; }
    public long? ExpectedQuantity { get; set; }
    public long? ObservedQuantity { get; set; }
    public string? CurrencyCode { get; set; } = "EUR";
    public string Message { get; set; } = string.Empty;
    public string SourceReferencesJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; }
}
