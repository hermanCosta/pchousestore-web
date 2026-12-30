using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Refurbished.Inspections;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class RefurbishedUnitInspectionRepository(
    PcHouseStoreDbContext dbContext,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IRefurbishedUnitInspectionRepository
{
    private sealed record ChecklistItem(string item_id, string name, bool required, int display_order);
    public async Task<RefurbishedUnitInspectionSubmittedDto> SubmitAsync(
        SubmitRefurbishedUnitInspectionCommand command, ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var companyId = shopSession.CompanyId;
        var shopId = shopSession.ShopId;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);
        var shopActive = await dbContext.Shops.AsNoTracking()
            .AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
        if (!shopActive) throw new RefurbishedUnitInspectionException("shop_session_required", "The active ShopSession is no longer valid.", 401);

        var unit = await dbContext.RefurbishedUnits
            .FromSqlInterpolated($"SELECT * FROM refurbished_unit WHERE id = {command.RefurbishedUnitId} AND company_id = {companyId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (unit is null)
            throw new RefurbishedUnitInspectionException("refurbished_unit_not_found", "The RefurbishedUnit was not found in this Company.", 404);
        if (unit.CurrentShopId != shopId || unit.Status is not ("AVAILABLE" or "QUARANTINED"))
            throw new RefurbishedUnitInspectionException("unit_not_inspectable", "Only AVAILABLE or QUARANTINED units currently held by the active Shop can be inspected.", 409);

        var product = await dbContext.CatalogItems.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == unit.ProductCatalogItemId && x.CompanyId == companyId, cancellationToken);
        if (product?.ProductCategoryId is null)
            throw new RefurbishedUnitInspectionException("product_category_missing", "The unit Product category could not be resolved.", 409);
        var gradeActive = await dbContext.RefurbishedConditionGrades.AsNoTracking()
            .AnyAsync(x => x.Id == command.ConditionGradeId && x.CompanyId == companyId && x.IsActive, cancellationToken);
        if (!gradeActive)
            throw new RefurbishedUnitInspectionException("condition_grade_not_found", "An active condition grade was not found in this Company.", 404);

        var checklist = await dbContext.RefurbishedInspectionChecklists.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == companyId && x.ProductCategoryId == product.ProductCategoryId && x.IsActive, cancellationToken);
        if (checklist is null)
            throw new RefurbishedUnitInspectionException("active_checklist_not_found", "No active inspection checklist is configured for this Product category.", 409);
        List<ChecklistItem> items;
        try { items = JsonSerializer.Deserialize<List<ChecklistItem>>(checklist.ItemsJson) ?? []; }
        catch (JsonException exception)
        {
            throw new RefurbishedUnitInspectionException("checklist_invalid", "The active inspection checklist is invalid.", 500, innerException: exception);
        }
        if (items.Count == 0 || items.Count > 100 ||
            items.Any(x => string.IsNullOrWhiteSpace(x.item_id) || string.IsNullOrWhiteSpace(x.name)) ||
            items.Select(x => x.item_id).Distinct(StringComparer.Ordinal).Count() != items.Count)
            throw new RefurbishedUnitInspectionException("checklist_invalid", "The active inspection checklist contains invalid or duplicate items.", 500);

        var submitted = command.Results!.ToDictionary(x => x.ItemId, StringComparer.Ordinal);
        var expectedIds = items.Select(x => x.item_id).ToHashSet(StringComparer.Ordinal);
        if (submitted.Count != items.Count || submitted.Keys.Any(x => !expectedIds.Contains(x)))
            throw new RefurbishedUnitInspectionException("checklist_results_mismatch", "Submit exactly one result for every item in the active checklist version.", 422);

        var requiredSnapshot = JsonSerializer.Serialize(items.OrderBy(x => x.display_order)
            .Select(x => new
            {
                item_id = x.item_id,
                name = x.name,
                required = x.required,
                display_order = x.display_order
            }));
        var resultsSnapshot = JsonSerializer.Serialize(items.OrderBy(x => x.display_order).Select(x => new
        {
            item_id = x.item_id,
            name = x.name,
            required = x.required,
            display_order = x.display_order,
            result = submitted[x.item_id].Result,
            notes = submitted[x.item_id].Notes
        }));
        var requiredItems = items.Where(x => x.required).ToArray();
        var requiredFailed = requiredItems.Any(x => submitted[x.item_id].Result == "FAIL");
        var requiredIncomplete = requiredItems.Any(x => submitted[x.item_id].Result != "PASS");
        var functionalStatus = requiredFailed ? "FAILED" : requiredIncomplete ? "NOT_TESTED" : "PASSED";
        var missingAccessories = await dbContext.RefurbishedUnitAccessories.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.RefurbishedUnitId == unit.Id && x.Status == "MISSING")
            .OrderBy(x => x.DisplayOrder)
            .Select(x => new { x.Name, x.Notes })
            .ToListAsync(cancellationToken);
        var inspection = new RefurbishedUnitInspectionRecord
        {
            CompanyId = companyId,
            RefurbishedUnitId = unit.Id,
            ShopId = shopId,
            EmployeeId = actor.EmployeeId,
            ConditionGradeId = command.ConditionGradeId,
            FunctionalTestStatus = functionalStatus,
            ChecklistVersion = checklist.Version,
            RequiredItemConfigurationSnapshotJson = requiredSnapshot,
            ChecklistResultsJson = resultsSnapshot,
            KnownCosmeticDefects = command.KnownCosmeticDefects ?? unit.KnownCosmeticDefects ?? string.Empty,
            MissingAccessoriesJson = JsonSerializer.Serialize(missingAccessories),
            InspectedAt = now,
            Notes = command.Notes
        };
        dbContext.RefurbishedUnitInspections.Add(inspection);
        unit.ConditionGradeId = command.ConditionGradeId;
        unit.FunctionalTestStatus = functionalStatus;
        unit.KnownCosmeticDefects = command.KnownCosmeticDefects ?? unit.KnownCosmeticDefects;
        if (unit.Status == "AVAILABLE" && functionalStatus != "PASSED")
            unit.Status = "QUARANTINED";
        unit.UpdatedAt = now;
        unit.Version++;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RefurbishedUnitInspectionSubmittedDto(
            inspection.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            unit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            checklist.Version, functionalStatus, unit.Status, now);
    }
}
