using System.Text.Json.Serialization;

namespace PcHouseStore.Infrastructure.Persistence.Queries;

public sealed record ServiceOrderHistoryQueryFilter(
    IReadOnlyCollection<string>? EntryTypes = null,
    long? EmployeeId = null,
    long? ShopId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null)
{
    internal NormalizedServiceOrderHistoryQueryFilter Normalize()
    {
        if (EmployeeId is <= 0)
            throw new ArgumentOutOfRangeException(nameof(EmployeeId), "The history employee filter must be positive.");
        if (ShopId is <= 0)
            throw new ArgumentOutOfRangeException(nameof(ShopId), "The history Shop filter must be positive.");
        if (FromDate.HasValue && ToDate.HasValue && ToDate.Value < FromDate.Value)
            throw new ArgumentException("The history end date must not precede its start date.");

        var entryTypes = (EntryTypes ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        return new NormalizedServiceOrderHistoryQueryFilter(
            entryTypes,
            EmployeeId,
            ShopId,
            FromDate,
            ToDate);
    }
}

internal sealed record NormalizedServiceOrderHistoryQueryFilter(
    string[] EntryTypes,
    long? EmployeeId,
    long? ShopId,
    DateOnly? FromDate,
    DateOnly? ToDate)
{
    [JsonIgnore]
    public string CursorBinding => System.Text.Json.JsonSerializer.Serialize(this);
    public bool HasFilters => EntryTypes.Length > 0 || EmployeeId.HasValue || ShopId.HasValue || FromDate.HasValue || ToDate.HasValue;
}

public sealed record ServiceOrderHistoryPage(
    IReadOnlyList<ServiceOrderHistoryEntry> Items,
    string? NextCursor);

public sealed record ServiceOrderHistoryEntry(
    long Id,
    string EntryType,
    string Description,
    string EmployeeName,
    string ShopName,
    DateTime CreatedAtUtc,
    bool IsContextOnly,
    IReadOnlyList<ServiceOrderHistoryEntry> Corrections);

public sealed class InvalidServiceOrderHistoryCursorException : Exception
{
    public InvalidServiceOrderHistoryCursorException()
        : base("The service order history cursor is invalid or incompatible with this request.")
    {
    }
}
