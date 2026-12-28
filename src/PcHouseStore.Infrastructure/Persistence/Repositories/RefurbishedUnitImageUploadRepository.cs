using System.Data;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Refurbished.Images;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class RefurbishedUnitImageUploadRepository(PcHouseStoreDbContext dbContext, IShopSessionContext shopSession, TimeProvider timeProvider) : IRefurbishedUnitImageUploadRepository
{
    private const int MaximumImagesPerUnit = 10;
    public async Task<RefurbishedUnitImageUploadedDto> UploadAsync(long refurbishedUnitId, RefurbishedUnitImageProcessingResult image, ValidatedEmployee actor, CancellationToken cancellationToken = default)
    {
        if (!image.IsValid || image.OriginalContent is null || image.OriginalContentType is null || image.ProcessedContent is null || image.ProcessedContentType is null || image.OriginalSha256 is null || image.ProcessedSha256 is null || image.Width is null || image.Height is null)
            throw new RefurbishedUnitImageUploadException("invalid_processed_image", "The processed image payload is incomplete.", 422);
        var companyId = shopSession.CompanyId;
        var shopId = shopSession.ShopId;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);
        var unit = await dbContext.RefurbishedUnits.FromSqlInterpolated($"SELECT * FROM refurbished_unit WHERE id = {refurbishedUnitId} AND company_id = {companyId} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);
        if (unit is null) throw new RefurbishedUnitImageUploadException("refurbished_unit_not_found", "The RefurbishedUnit was not found in this Company.", 404);
        if (unit.CurrentShopId != shopId) throw new RefurbishedUnitImageUploadException("unit_not_in_active_shop", "The RefurbishedUnit is not currently held by the active Shop.", 409);
        var currentCount = await dbContext.RefurbishedUnitImages.AsNoTracking().CountAsync(x => x.CompanyId == companyId && x.RefurbishedUnitId == unit.Id, cancellationToken);
        if (currentCount >= MaximumImagesPerUnit) throw new RefurbishedUnitImageUploadException("image_limit_reached", "A RefurbishedUnit may have no more than 10 stored photos.", 409);
        var original = new StoredImageRecord { CompanyId = companyId, ContentType = image.OriginalContentType, Content = image.OriginalContent, Sha256 = image.OriginalSha256, LengthBytes = image.OriginalContent.LongLength, UploadedByEmployeeId = actor.EmployeeId, UploadedAt = now };
        var processed = new StoredImageRecord { CompanyId = companyId, ContentType = image.ProcessedContentType, Content = image.ProcessedContent, Sha256 = image.ProcessedSha256, LengthBytes = image.ProcessedContent.LongLength, UploadedByEmployeeId = actor.EmployeeId, UploadedAt = now };
        dbContext.StoredImages.AddRange(original, processed);
        await dbContext.SaveChangesAsync(cancellationToken);
        var ownership = new RefurbishedUnitImageRecord { CompanyId = companyId, RefurbishedUnitId = unit.Id, OriginalStoredImageId = original.Id, ProcessedStoredImageId = processed.Id, DisplayOrder = currentCount, AddedAt = now };
        dbContext.RefurbishedUnitImages.Add(ownership);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RefurbishedUnitImageUploadedDto(ownership.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), unit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), original.ContentType, original.LengthBytes, processed.ContentType, processed.LengthBytes, image.Width.Value, image.Height.Value, ownership.DisplayOrder, now);
    }
}
