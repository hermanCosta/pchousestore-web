using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ManualPartsToBuyEntryRepository(
    PcHouseStoreDbContext dbContext,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IManualPartsToBuyEntryRepository
{
    public async Task<ManualPartsToBuyEntryDto> CreateAsync(
        CreateManualPartsToBuyEntryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var (companyId, shopId) = await GetActiveScopeAsync(cancellationToken);
        var product = await ResolveProductAsync(command.ProductCatalogItemId, companyId, cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var entry = new ManualPartsToBuyEntryRecord
        {
            CompanyId = companyId,
            ShopId = shopId,
            ProductCatalogItemId = product?.Id,
            Description = product is null ? command.Description!.Trim() : null,
            Quantity = command.Quantity,
            ReferenceUrls = product is null ? NormalizeReferenceUrls(command.ReferenceUrls) : [],
            CreatedByEmployeeId = actor.EmployeeId,
            CreatedAt = now,
            UpdatedByEmployeeId = actor.EmployeeId,
            UpdatedAt = now
        };
        dbContext.ManualPartsToBuyEntries.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        AddAudit(entry, actor, "PARTS_TO_BUY_MANUAL_ENTRY_CREATED", now);
        await dbContext.SaveChangesAsync(cancellationToken);
        var result = await ToDtoAsync(entry, product, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<ManualPartsToBuyEntryDto> UpdateAsync(
        UpdateManualPartsToBuyEntryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var (companyId, shopId) = await GetActiveScopeAsync(cancellationToken);
        var entry = await dbContext.ManualPartsToBuyEntries
            .FromSqlInterpolated($"""
                SELECT * FROM manual_parts_to_buy_entry
                WHERE id = {command.EntryId}
                  AND company_id = {companyId}
                  AND shop_id = {shopId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (entry is null)
            throw new ManualPartsToBuyEntryException("manual_parts_to_buy_entry_not_found",
                "The manual Parts to Buy entry was not found in the active Shop.", 404);

        var product = await ResolveProductAsync(command.ProductCatalogItemId, companyId, cancellationToken);
        var description = product is null ? command.Description!.Trim() : null;
        var referenceUrls = product is null
            ? command.ReferenceUrls is null ? entry.ReferenceUrls : NormalizeReferenceUrls(command.ReferenceUrls)
            : [];
        var unchanged = entry.ProductCatalogItemId == product?.Id &&
                        string.Equals(entry.Description, description, StringComparison.Ordinal) &&
                        entry.Quantity == command.Quantity &&
                        entry.ReferenceUrls.SequenceEqual(referenceUrls, StringComparer.Ordinal);
        if (unchanged)
        {
            var current = await ToDtoAsync(entry, product, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return current;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        entry.ProductCatalogItemId = product?.Id;
        entry.Description = description;
        entry.Quantity = command.Quantity;
        entry.ReferenceUrls = referenceUrls;
        entry.UpdatedByEmployeeId = actor.EmployeeId;
        entry.UpdatedAt = now;
        await dbContext.SaveChangesAsync(cancellationToken);
        AddAudit(entry, actor, "PARTS_TO_BUY_MANUAL_ENTRY_UPDATED", now);
        await dbContext.SaveChangesAsync(cancellationToken);
        var result = await ToDtoAsync(entry, product, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task DeleteAsync(
        DeleteManualPartsToBuyEntryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        _ = actor;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var (companyId, shopId) = await GetActiveScopeAsync(cancellationToken);
        var entry = await dbContext.ManualPartsToBuyEntries
            .FromSqlInterpolated($"""
                SELECT * FROM manual_parts_to_buy_entry
                WHERE id = {command.EntryId}
                  AND company_id = {companyId}
                  AND shop_id = {shopId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (entry is null)
            throw new ManualPartsToBuyEntryException("manual_parts_to_buy_entry_not_found",
                "The manual Parts to Buy entry was not found in the active Shop.", 404);

        dbContext.ManualPartsToBuyEntries.Remove(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        // Product-owner decision: removal is permanent and intentionally has no audit/history record.
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<(long CompanyId, long ShopId)> GetActiveScopeAsync(CancellationToken cancellationToken)
    {
        var companyId = shopSession.CompanyId;
        var shopId = shopSession.ShopId;
        if (companyId <= 0 || shopId <= 0 ||
            !await dbContext.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) ||
            !await dbContext.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken))
            throw new ManualPartsToBuyEntryException("shop_session_required",
                "The active ShopSession is no longer valid.", 401);
        return (companyId, shopId);
    }

    private async Task<CatalogItemRecord?> ResolveProductAsync(
        long? productCatalogItemId,
        long companyId,
        CancellationToken cancellationToken)
    {
        if (productCatalogItemId is null) return null;
        var product = await dbContext.CatalogItems.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == productCatalogItemId && item.CompanyId == companyId &&
                    item.Kind == "PRODUCT" && item.IsActive,
            cancellationToken);
        if (product is null)
            throw new ManualPartsToBuyEntryException("product_not_found",
                "Choose an active Product from the Company catalogue.", 404);
        return product;
    }

    private async Task<ManualPartsToBuyEntryDto> ToDtoAsync(
        ManualPartsToBuyEntryRecord entry,
        CatalogItemRecord? product,
        CancellationToken cancellationToken)
    {
        product ??= entry.ProductCatalogItemId is long productId
            ? await dbContext.CatalogItems.AsNoTracking().SingleAsync(
                item => item.Id == productId && item.CompanyId == entry.CompanyId,
                cancellationToken)
            : null;
        return new ManualPartsToBuyEntryDto(
            entry.Id.ToString(),
            entry.ProductCatalogItemId?.ToString(),
            product?.Name,
            entry.Description,
            entry.Quantity,
            product?.ReferenceUrls ?? entry.ReferenceUrls,
            entry.CreatedAt,
            entry.UpdatedAt);
    }

    private void AddAudit(
        ManualPartsToBuyEntryRecord entry,
        ValidatedEmployee actor,
        string actionCode,
        DateTime occurredAt) =>
        dbContext.CatalogueAuditEvents.Add(new CatalogueAuditEventRecord
        {
            CompanyId = entry.CompanyId,
            ShopId = entry.ShopId,
            ShopSessionId = null,
            ActorType = "EMPLOYEE",
            ActorEmployeeId = actor.EmployeeId,
            ResourceType = "ManualPartsToBuyEntry",
            ResourceId = entry.Id,
            ActionCode = actionCode,
            OccurredAt = occurredAt
        });

    private static string[] NormalizeReferenceUrls(IEnumerable<string>? values) =>
        values?.Select(value => value?.Trim())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray() ?? [];
}
