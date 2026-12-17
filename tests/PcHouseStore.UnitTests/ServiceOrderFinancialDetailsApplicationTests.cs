using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.FinancialDetails;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderFinancialDetailsApplicationTests
{
    [Fact]
    public async Task Handler_UsesCompanyAndShopFromAuthenticatedSession()
    {
        var repository = new CapturingRepository();
        var handler = new ServiceOrderFinancialDetailsQueryHandler(
            repository,
            new TestShopSession(71, 82));

        var result = await handler.HandleAsync(901);

        Assert.Null(result);
        Assert.Equal(71, repository.CompanyId);
        Assert.Equal(82, repository.ShopId);
        Assert.Equal(901, repository.ServiceOrderId);
    }

    [Fact]
    public async Task Handler_RejectsInvalidServiceOrderIdBeforeRepository()
    {
        var repository = new CapturingRepository();
        var handler = new ServiceOrderFinancialDetailsQueryHandler(
            repository,
            new TestShopSession(71, 82));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => handler.HandleAsync(0));

        Assert.Equal(0, repository.ServiceOrderId);
    }

    [Fact]
    public async Task Handler_RejectsInvalidShopSessionBeforeRepository()
    {
        var repository = new CapturingRepository();
        var handler = new ServiceOrderFinancialDetailsQueryHandler(
            repository,
            new TestShopSession(0, 82));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.HandleAsync(901));

        Assert.Equal(0, repository.ServiceOrderId);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingRepository : IServiceOrderFinancialDetailsRepository
    {
        public long CompanyId { get; private set; }
        public long ShopId { get; private set; }
        public long ServiceOrderId { get; private set; }

        public Task<ServiceOrderFinancialDetailsDto?> GetAsync(
            long companyId,
            long shopId,
            long serviceOrderId,
            CancellationToken cancellationToken = default)
        {
            CompanyId = companyId;
            ShopId = shopId;
            ServiceOrderId = serviceOrderId;
            return Task.FromResult<ServiceOrderFinancialDetailsDto?>(null);
        }
    }
}
