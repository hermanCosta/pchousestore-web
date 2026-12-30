using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Refurbished.Details;

public sealed class RefurbishedUnitDetailsQueryHandler(
    IRefurbishedUnitDetailsRepository repository,
    IShopSessionContext shopSession) : IRefurbishedUnitDetailsQueryHandler
{
    public Task<RefurbishedUnitDetailsDto?> HandleAsync(
        long refurbishedUnitId,
        CancellationToken cancellationToken = default)
    {
        if (refurbishedUnitId <= 0)
            throw new ArgumentOutOfRangeException(nameof(refurbishedUnitId));
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        return repository.GetAsync(shopSession.CompanyId, refurbishedUnitId, cancellationToken);
    }
}
