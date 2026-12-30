using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Refurbished.Images;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class RefurbishedUnitImageQueryRepository(PcHouseStoreDbContext dbContext) : IRefurbishedUnitImageQueryRepository
{
    public async Task<RefurbishedUnitImageContentDto?> GetAsync(long companyId, long shopId, long refurbishedUnitId, long imageId, bool original, CancellationToken cancellationToken = default)
    {
        var image = await (
            from unit in dbContext.RefurbishedUnits.AsNoTracking()
            join ownership in dbContext.RefurbishedUnitImages.AsNoTracking()
                on new { UnitId = unit.Id, unit.CompanyId } equals new { UnitId = ownership.RefurbishedUnitId, ownership.CompanyId }
            join stored in dbContext.StoredImages.AsNoTracking()
                on new { StoredId = original ? ownership.OriginalStoredImageId : ownership.ProcessedStoredImageId, ownership.CompanyId }
                equals new { StoredId = stored.Id, stored.CompanyId }
            where unit.Id == refurbishedUnitId && unit.CompanyId == companyId && unit.CurrentShopId == shopId && ownership.Id == imageId
            select new RefurbishedUnitImageContentDto(stored.Content, stored.ContentType, stored.Sha256))
            .SingleOrDefaultAsync(cancellationToken);
        return image;
    }
}