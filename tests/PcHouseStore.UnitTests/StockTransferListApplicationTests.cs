using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.UnitTests;

public sealed class StockTransferListApplicationTests
{
    [Fact]
    public void Validator_RejectsInvalidStatusDirectionDateRangeAndPagination()
    {
        var validator = new StockTransferListQueryValidator();
        var errors = validator.Validate(new StockTransferListQuery(
            Status: "UNKNOWN",
            Direction: "SIDEWAYS",
            CreatedFrom: DateTimeOffset.Parse("2026-12-18T00:00:00Z"),
            CreatedTo: DateTimeOffset.Parse("2026-12-01T00:00:00Z"),
            Page: 0,
            PageSize: 100));

        Assert.Contains(errors, error => error.Field == nameof(StockTransferListQuery.Status));
        Assert.Contains(errors, error => error.Field == nameof(StockTransferListQuery.Direction));
        Assert.Contains(errors, error => error.Field == nameof(StockTransferListQuery.CreatedFrom));
        Assert.Contains(errors, error => error.Field == nameof(StockTransferListQuery.Page));
        Assert.Contains(errors, error => error.Field == nameof(StockTransferListQuery.PageSize));
    }

    [Fact]
    public async Task Handler_NormalizesFiltersAndUsesAuthenticatedShopScope()
    {
        var repository = new CapturingRepository();
        var handler = new StockTransferListQueryHandler(
            new StockTransferListQueryValidator(), repository, new TestShopSession(71, 82));

        var result = await handler.HandleAsync(new StockTransferListQuery(
            Search: "  1001  ", Status: "in_transit", Direction: "incoming"));

        Assert.Equal("1001", repository.Query!.Search);
        Assert.Equal("IN_TRANSIT", repository.Query.Status);
        Assert.Equal("INCOMING", repository.Query.Direction);
        Assert.Equal(71, repository.CompanyId);
        Assert.Equal(82, repository.ShopId);
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    public async Task Handler_RejectsInvalidSessionBeforeRepositoryCall()
    {
        var repository = new CapturingRepository();
        var handler = new StockTransferListQueryHandler(
            new StockTransferListQueryValidator(), repository, new TestShopSession(0, 82));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => handler.HandleAsync(new StockTransferListQuery()));

        Assert.Null(repository.Query);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingRepository : IStockTransferListRepository
    {
        public StockTransferListQuery? Query { get; private set; }
        public long CompanyId { get; private set; }
        public long ShopId { get; private set; }

        public Task<StockTransferListPageDto> ListAsync(
            StockTransferListQuery query,
            long companyId,
            long shopId,
            CancellationToken cancellationToken = default)
        {
            Query = query;
            CompanyId = companyId;
            ShopId = shopId;
            return Task.FromResult(new StockTransferListPageDto([], query.Page, query.PageSize, 0, 0));
        }
    }
}
