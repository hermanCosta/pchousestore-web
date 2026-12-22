namespace PcHouseStore.Application.Stock.Settlement;

public sealed record ServiceOrderSettlementStockConsumptionLine(
    long ReservationLineId,
    long ProductCatalogItemId,
    int QuantityConsumed);

public sealed record ServiceOrderSettlementStockConsumptionResult(
    IReadOnlyList<ServiceOrderSettlementStockConsumptionLine> Lines)
{
    public int TotalQuantity => Lines.Sum(line => line.QuantityConsumed);
}

/// <summary>
/// Consumes active ServiceOrder reservations as part of the caller's financial transaction.
/// Implementations must not save or commit independently.
/// </summary>
public interface IServiceOrderSettlementStockConsumer
{
    Task<ServiceOrderSettlementStockConsumptionResult> ConsumeFixedServiceOrderReservationsAsync(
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

/// <summary>Consumes all quantity-tracked Product stock for a fully settled Sale, using active reservations first.</summary>
public interface ISaleSettlementStockConsumer
{
    Task ConsumeSaleProductsAsync(
        long saleId,
        long companyId,
        long shopId,
        long employeeId,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default);
}
