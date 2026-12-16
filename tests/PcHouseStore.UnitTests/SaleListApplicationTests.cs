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
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    public async Task DetailsHandler_UsesActiveShopSessionAndReturnsRepositoryResult()
    {
        var repository = new CapturingRepository();
        var handler = new SaleDetailsQueryHandler(repository, new TestShopSession(71, 82));
        var details = new SaleDetailsDto(
            "1001", "OPEN", DateTime.UtcNow, "20", "Test Customer", "+353000000000",
            "EUR", 50m, 10m, 40m, null, null, null, null, null, null, [], [], []);

        repository.Details = details;

        var result = await handler.HandleAsync(new SaleDetailsQuery(1001));

        Assert.Same(details, result);
        Assert.Equal(1001L, repository.DetailsSaleId);
    }

    [Fact]
    public async Task DetailsHandler_RejectsInvalidSaleIdentifier()
    {
        var handler = new SaleDetailsQueryHandler(
            new CapturingRepository(), new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<SaleListValidationException>(
            () => handler.HandleAsync(new SaleDetailsQuery(0)));

        Assert.Contains(exception.Errors, error => error.Field == nameof(SaleDetailsQuery.SaleId));
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingRepository : ISaleListRepository
    {
        public SaleListQuery? Query { get; private set; }
        public SaleDetailsDto? Details { get; set; }
        public long? DetailsSaleId { get; private set; }

        public Task<SaleListPageDto> ListAsync(SaleListQuery query, CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult(new SaleListPageDto([], query.Page, query.PageSize, 0, 0));
        }

        public Task<SaleDetailsDto?> GetDetailsAsync(long saleId, CancellationToken cancellationToken = default)
        {
            DetailsSaleId = saleId;
            return Task.FromResult(Details);
        }
    }
}
