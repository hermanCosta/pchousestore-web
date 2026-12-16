namespace PcHouseStore.Application.Stock.Settlement;

/// <summary>
/// Consumes active ServiceOrder reservations as part of the caller's financial transaction.
/// Implementations must not save or commit independently.
/// </summary>
public interface IServiceOrderSettlementStockConsumer
{
    Task ConsumeFixedServiceOrderReservationsAsync(
        long serviceOrderId,
        long companyId,
        long shopId,
        long employeeId,
        long displayNumber,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default);
}

public sealed class StockSettlementException(string code, string message, int statusCode)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}
