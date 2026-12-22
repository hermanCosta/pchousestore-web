using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Stock.Returns;

public sealed record StockReturnDetailsLineDto(
    string Id,
    string SourceItemId,
    string ProductCatalogItemId,
    int QuantityReceived,
    string InspectionStatus,
    string? Disposition,
    long? InspectedByEmployeeId,
    DateTime? InspectedAtUtc,
    string? Notes);

public sealed record StockReturnDetailsDto(
    string Id,
    string? SaleId,
    string? ServiceOrderId,
    string? RefundPaymentTransactionId,
    string Status,
    DateTime ReturnedAtUtc,
    long ReturnedByEmployeeId,
    string? Notes,
    IReadOnlyList<StockReturnDetailsLineDto> Lines);

public sealed class StockReturnDetailsException(string code, string message, int statusCode)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IStockReturnDetailsRepository
{
    Task<StockReturnDetailsDto> GetAsync(long stockReturnId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockReturnDetailsDto>> ListForSourceAsync(long? saleId, long? serviceOrderId, CancellationToken cancellationToken = default);
}

public interface IStockReturnDetailsQueryHandler
{
    Task<StockReturnDetailsDto> HandleAsync(long stockReturnId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StockReturnDetailsDto>> ListForSourceAsync(long? saleId, long? serviceOrderId, CancellationToken cancellationToken = default);
}

public sealed class StockReturnDetailsQueryHandler(
    IStockReturnDetailsRepository repository,
    IShopSessionContext shopSession) : IStockReturnDetailsQueryHandler
{
    public Task<StockReturnDetailsDto> HandleAsync(long stockReturnId, CancellationToken cancellationToken = default)
    {
        if (stockReturnId <= 0)
            throw new StockReturnDetailsException("invalid_stock_return_id", "A positive StockReturn identifier is required.", 400);
        try
        {
            if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
                throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new StockReturnDetailsException("shop_session_required", "An active ShopSession is required.", 401);
        }

        return repository.GetAsync(stockReturnId, cancellationToken);
    }

    public Task<IReadOnlyList<StockReturnDetailsDto>> ListForSourceAsync(
        long? saleId, long? serviceOrderId, CancellationToken cancellationToken = default)
    {
        if ((saleId is null) == (serviceOrderId is null) || saleId is <= 0 || serviceOrderId is <= 0)
            throw new StockReturnDetailsException(
                "invalid_source_id",
                "Exactly one positive SaleId or ServiceOrderId query parameter is required.",
                400);
        try
        {
            if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
                throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new StockReturnDetailsException("shop_session_required", "An active ShopSession is required.", 401);
        }

        return repository.ListForSourceAsync(saleId, serviceOrderId, cancellationToken);
    }
}
