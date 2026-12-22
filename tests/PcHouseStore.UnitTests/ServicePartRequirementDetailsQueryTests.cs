using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Parts;

namespace PcHouseStore.UnitTests;

public sealed class ServicePartRequirementDetailsQueryTests
{
    [Fact]
    public async Task Handle_UsesCompanyAndShopFromAuthenticatedSession()
    {
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementDetailsQueryHandler(
            repository,
            new TestShopSession(71, 82));

        var result = await handler.HandleAsync(123);

        Assert.Equal(71, repository.CompanyId);
        Assert.Equal(82, repository.ShopId);
        Assert.Equal(123, repository.ServiceOrderId);
        Assert.Equal("123", result!.ServiceOrderId);
    }

    [Fact]
    public async Task Handle_RejectsMissingShopSessionBeforeRepository()
    {
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementDetailsQueryHandler(
            repository,
            new TestShopSession(0, 82));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            handler.HandleAsync(123));

        Assert.False(repository.Called);
    }

    [Fact]
    public async Task Handle_RejectsNonPositiveServiceOrderId()
    {
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementDetailsQueryHandler(
            repository,
            new TestShopSession(71, 82));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            handler.HandleAsync(0));

        Assert.False(repository.Called);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingRepository : IServicePartRequirementDetailsRepository
    {
        public bool Called { get; private set; }
        public long CompanyId { get; private set; }
        public long ShopId { get; private set; }
        public long ServiceOrderId { get; private set; }

        public Task<ServiceOrderPartRequirementsDto?> GetAsync(
            long companyId,
            long shopId,
            long serviceOrderId,
            CancellationToken cancellationToken = default)
        {
            Called = true;
            CompanyId = companyId;
            ShopId = shopId;
            ServiceOrderId = serviceOrderId;
            return Task.FromResult<ServiceOrderPartRequirementsDto?>(
                new ServiceOrderPartRequirementsDto(
                    serviceOrderId.ToString(),
                    Array.Empty<ServicePartRequirementDetailDto>()));
        }
    }
}
