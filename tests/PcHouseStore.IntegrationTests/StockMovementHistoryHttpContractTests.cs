using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.Stock.Reporting;

namespace PcHouseStore.IntegrationTests;

public sealed class StockMovementHistoryHttpContractTests
{
    [Fact]
    public async Task ListEndpoint_MapsMovementFiltersAndPagination()
    {
        var handler = new StubStockMovementHistoryQueryHandler();
        var context = CreateContext();
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var endpoint = typeof(StockMovementHistoryEndpoints).GetMethod(
            "ListAsync",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpoint);

        context.Request.QueryString = new QueryString(
            "?productId=42&kind=RECEIPT&fromDate=2026-12-01&toDate=2026-12-10&page=2&pageSize=10");

        var pending = Assert.IsAssignableFrom<Task<IResult>>(
            endpoint!.Invoke(null, [context, handler, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.NotNull(handler.Query);
        Assert.Equal(42L, handler.Query.ProductId);
        Assert.Equal("RECEIPT", handler.Query.MovementKind);
        Assert.Equal(new DateOnly(2026, 12, 1), handler.Query.FromDate);
        Assert.Equal(new DateOnly(2026, 12, 10), handler.Query.ToDate);
        Assert.Equal(2, handler.Query.Page);
        Assert.Equal(10, handler.Query.PageSize);
    }

    [Fact]
    public async Task ListEndpoint_RejectsInvalidPaginationBeforeCallingHandler()
    {
        var handler = new StubStockMovementHistoryQueryHandler();
        var context = CreateContext();
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var endpoint = typeof(StockMovementHistoryEndpoints).GetMethod(
            "ListAsync",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpoint);

        context.Request.QueryString = new QueryString("?page=not-a-number&pageSize=25");

        var pending = Assert.IsAssignableFrom<Task<IResult>>(
            endpoint!.Invoke(null, [context, handler, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Null(handler.Query);
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddLogging()
                .AddOptions()
                .BuildServiceProvider(),
        };
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class StubStockMovementHistoryQueryHandler : IStockMovementHistoryQueryHandler
    {
        public StockMovementHistoryQuery? Query { get; private set; }

        public Task<StockMovementHistoryPageDto> HandleAsync(
            StockMovementHistoryQuery query,
            CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult(new StockMovementHistoryPageDto(
                [],
                query.Page,
                query.PageSize,
                0,
                false));
        }
    }
}
