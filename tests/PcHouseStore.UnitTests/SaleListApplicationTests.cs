using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class SaleListApplicationTests
{
    [Fact]
    public void Validator_RejectsInvalidStatusDateRangeAndPagination()
    {
        var validator = new SaleListQueryValidator();

        var errors = validator.Validate(new SaleListQuery(
            Statuses: ["UNKNOWN"],
            CreatedFrom: DateTimeOffset.Parse("2026-12-10T00:00:00Z"),
            CreatedTo: DateTimeOffset.Parse("2026-12-01T00:00:00Z"),
            Page: int.MaxValue,
            PageSize: 100));

        Assert.Contains(errors, error => error.Field == nameof(SaleListQuery.Statuses));
        Assert.Contains(errors, error => error.Field == nameof(SaleListQuery.CreatedFrom));
        Assert.Contains(errors, error => error.Field == nameof(SaleListQuery.Page));
    }

    [Fact]
    public async Task Handler_NormalizesSearchAndStatusesAndUsesActiveShopSession()
    {
        var repository = new CapturingRepository();
        var handler = new SaleListQueryHandler(
            new SaleListQueryValidator(),
            repository,
            new TestShopSession(71, 82));

        var result = await handler.HandleAsync(new SaleListQuery(
            Search: "  customer  ",
            Statuses: ["open", "OPEN"],
            SortDirection: "desc"));

        Assert.Equal("customer", repository.Query!.Search);
        Assert.Equal(["OPEN"], repository.Query.Statuses);
        Assert.Equal(71, repository.ShopSession!.CompanyId);
        Assert.Equal(82, repository.ShopSession.ShopId);
        Assert.Equal(0, result.TotalCount);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingRepository : ISaleListRepository
    {
        public SaleListQuery? Query { get; private set; }
        public TestShopSession? ShopSession { get; set; }

        public Task<SaleListPageDto> ListAsync(SaleListQuery query, CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult(new SaleListPageDto([], query.Page, query.PageSize, 0, 0));
        }
    }
}
