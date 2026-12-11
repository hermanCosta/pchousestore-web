using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Listing;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderListApplicationTests
{
    [Fact]
    public void Validator_RejectsUnsupportedStatusDateRangeAndPagination()
    {
        var errors = new ServiceOrderListQueryValidator().Validate(new ServiceOrderListQuery(
            Statuses: ["IN_PROGRESS", "UNKNOWN"],
            CreatedFrom: DateTimeOffset.Parse("2026-12-10T10:00:00+00:00"),
            CreatedTo: DateTimeOffset.Parse("2026-12-10T10:00:00+00:00"),
            Page: 0,
            PageSize: 101));

        Assert.Contains(errors, error => error.Field == "status[1]");
        Assert.Contains(errors, error => error.Field == "createdTo");
        Assert.Contains(errors, error => error.Field == "page");
        Assert.Contains(errors, error => error.Field == "pageSize");
    }

    [Fact]
    public async Task Handler_UsesShopSessionScopeAndNormalizesFilters()
    {
        var repository = new CapturingRepository();
        var handler = new ServiceOrderListQueryHandler(
            repository,
            new TestShopSession(71, 82),
            new ServiceOrderListQueryValidator());

        await handler.HandleAsync(new ServiceOrderListQuery(
            Search: "  John  ",
            Statuses: ["in_progress", "CREATED", "CREATED"],
            Page: 2,
            PageSize: 25,
            SortBy: "displayNumber",
            SortDirection: "ASC"));

        Assert.Equal(71, repository.CompanyId);
        Assert.Equal(82, repository.ShopId);
        var normalizedQuery = Assert.IsType<ServiceOrderListQuery>(repository.Query);
        Assert.Equal("John", normalizedQuery.Search);
        Assert.Equal(["IN_PROGRESS", "CREATED"], normalizedQuery.Statuses);
        Assert.Equal("displayNumber", normalizedQuery.SortBy);
        Assert.Equal("asc", normalizedQuery.SortDirection);
    }

    [Fact]
    public async Task Handler_RejectsInvalidShopSessionBeforeRepository()
    {
        var repository = new CapturingRepository();
        var handler = new ServiceOrderListQueryHandler(
            repository,
            new TestShopSession(0, 82),
            new ServiceOrderListQueryValidator());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.HandleAsync(new ServiceOrderListQuery()));

        Assert.Null(repository.Query);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingRepository : IServiceOrderListRepository
    {
        public long CompanyId { get; private set; }
        public long ShopId { get; private set; }
        public ServiceOrderListQuery? Query { get; private set; }

        public Task<ServiceOrderListResponseDto> ListAsync(
            long companyId,
            long shopId,
            ServiceOrderListQuery query,
            CancellationToken cancellationToken = default)
        {
            CompanyId = companyId;
            ShopId = shopId;
            Query = query;
            return Task.FromResult(new ServiceOrderListResponseDto([], query.Page, query.PageSize, 0, 0));
        }
    }
}
