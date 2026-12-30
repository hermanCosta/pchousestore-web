using System.Data;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Refurbished.Details;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class RefurbishedUnitDetailsRepository(PcHouseStoreDbContext dbContext) : IRefurbishedUnitDetailsRepository
{
    public async Task<RefurbishedUnitDetailsDto?> GetAsync(
        long companyId,
        long refurbishedUnitId,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (refurbishedUnitId <= 0) throw new ArgumentOutOfRangeException(nameof(refurbishedUnitId));

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY;", cancellationToken);

        var unit = await (
            from item in dbContext.RefurbishedUnits.AsNoTracking()
            join product in dbContext.CatalogItems.AsNoTracking()
                on new { Id = item.ProductCatalogItemId, item.CompanyId } equals new { Id = product.Id, product.CompanyId }
            join category in dbContext.ProductCategories.AsNoTracking()
                on new { Id = product.ProductCategoryId!.Value, product.CompanyId } equals new { Id = category.Id, category.CompanyId }
            join grade in dbContext.RefurbishedConditionGrades.AsNoTracking()
                on new { Id = item.ConditionGradeId, item.CompanyId } equals new { Id = grade.Id, grade.CompanyId }
            join shop in dbContext.Shops.AsNoTracking()
                on new { Id = item.CurrentShopId, item.CompanyId } equals new { Id = (long?)shop.Id, shop.CompanyId } into shopJoin
            from currentShop in shopJoin.DefaultIfEmpty()
            where item.Id == refurbishedUnitId && item.CompanyId == companyId
            select new
            {
                Unit = item,
                ProductName = product.Name,
                ProductSku = product.Sku,
                CategoryId = product.ProductCategoryId!.Value,
                CategoryName = category.Name,
                GradeCode = grade.Code,
                GradeName = grade.Name,
                CurrentShopName = currentShop == null ? null : currentShop.Name
            }).SingleOrDefaultAsync(cancellationToken);

        if (unit is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var attributes = await (
            from value in dbContext.RefurbishedUnitAttributeValues.AsNoTracking()
            join definition in dbContext.ProductAttributeDefinitions.AsNoTracking()
                on new { Id = value.ProductAttributeDefinitionId, value.CompanyId } equals new { Id = definition.Id, definition.CompanyId }
            where value.CompanyId == companyId && value.RefurbishedUnitId == refurbishedUnitId
                && definition.ProductCategoryId == unit.CategoryId
            orderby definition.DisplayOrder, definition.Name
            select new RefurbishedUnitAttributeDto(
                definition.Id, definition.Code, definition.Name, definition.DataType, definition.UnitOfMeasure,
                value.TextValue, value.NumberValue, value.BooleanValue, value.DateValue, value.OptionValue))
            .ToListAsync(cancellationToken);

        var accessories = await dbContext.RefurbishedUnitAccessories.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.RefurbishedUnitId == refurbishedUnitId)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id)
            .Select(x => new RefurbishedUnitAccessoryDto(x.Name, x.Status, x.Notes, x.DisplayOrder))
            .ToListAsync(cancellationToken);

        var events = await dbContext.RefurbishedUnitEvents.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.RefurbishedUnitId == refurbishedUnitId)
            .OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id)
            .Select(x => new RefurbishedUnitHistoryEntryDto(
                x.Id, x.EventType, x.OccurredAt, x.EmployeeId, x.Reason, x.BeforeJson, x.AfterJson))
            .ToListAsync(cancellationToken);

        var acquisitionCostHistory = await dbContext.RefurbishedUnitAcquisitionCostHistory.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.RefurbishedUnitId == refurbishedUnitId)
            .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id)
            .Select(x => new RefurbishedUnitAmountHistoryEntryDto(
                x.Id, x.PreviousAmount, x.NewAmount, x.RecordedAt, x.EmployeeId, x.Reason))
            .ToListAsync(cancellationToken);

        var salePriceHistory = await dbContext.RefurbishedUnitSalePriceHistory.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.RefurbishedUnitId == refurbishedUnitId)
            .OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.Id)
            .Select(x => new RefurbishedUnitAmountHistoryEntryDto(
                x.Id, x.PreviousAmount, x.NewAmount, x.RecordedAt, x.EmployeeId, x.Reason))
            .ToListAsync(cancellationToken);

        var inspections = await (
            from inspection in dbContext.RefurbishedUnitInspections.AsNoTracking()
            join employee in dbContext.Employees.AsNoTracking()
                on new { Id = inspection.EmployeeId, inspection.CompanyId } equals new { Id = employee.Id, employee.CompanyId }
            join person in dbContext.People.AsNoTracking()
                on new { Id = employee.PersonId, employee.CompanyId } equals new { Id = (long?)person.Id, person.CompanyId } into personJoin
            from person in personJoin.DefaultIfEmpty()
            join shop in dbContext.Shops.AsNoTracking()
                on new { Id = inspection.ShopId, inspection.CompanyId } equals new { Id = shop.Id, shop.CompanyId }
            join grade in dbContext.RefurbishedConditionGrades.AsNoTracking()
                on new { Id = inspection.ConditionGradeId, inspection.CompanyId } equals new { Id = grade.Id, grade.CompanyId }
            where inspection.CompanyId == companyId && inspection.RefurbishedUnitId == refurbishedUnitId
            orderby inspection.InspectedAt descending, inspection.Id descending
            select new RefurbishedUnitInspectionDto(
                inspection.Id, inspection.ShopId, inspection.EmployeeId,
                person == null ? $"Employee #{inspection.EmployeeId}" : person.FirstName + " " + person.LastName,
                shop.Name, grade.Code, inspection.FunctionalTestStatus, inspection.ChecklistVersion,
                inspection.RequiredItemConfigurationSnapshotJson, inspection.ChecklistResultsJson,
                inspection.KnownCosmeticDefects, inspection.MissingAccessoriesJson,
                inspection.InspectedAt, inspection.Notes))
            .ToListAsync(cancellationToken);

        var images = await (
            from unitImage in dbContext.RefurbishedUnitImages.AsNoTracking()
            join storedImage in dbContext.StoredImages.AsNoTracking()
                on new { Id = unitImage.ProcessedStoredImageId, unitImage.CompanyId } equals new { Id = storedImage.Id, storedImage.CompanyId }
            where unitImage.CompanyId == companyId && unitImage.RefurbishedUnitId == refurbishedUnitId
            orderby unitImage.DisplayOrder, unitImage.Id
            select new RefurbishedUnitImageMetadataDto(
                unitImage.Id, storedImage.ContentType, storedImage.LengthBytes,
                unitImage.DisplayOrder, unitImage.AddedAt))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        var record = unit.Unit;
        return new RefurbishedUnitDetailsDto(
            record.Id.ToString(),
            record.AssetCode,
            record.ProductCatalogItemId,
            unit.ProductName,
            unit.CategoryName,
            unit.ProductSku,
            record.Brand,
            record.Model,
            record.ManufacturerNameNormalized,
            record.SerialNumberNormalized,
            unit.GradeCode,
            unit.GradeName,
            record.Status,
            record.FunctionalTestStatus,
            record.CurrentShopId,
            unit.CurrentShopName,
            record.AcquisitionDate,
            record.AcquisitionCost,
            record.SalePrice,
            record.AcquisitionSource,
            record.AcquisitionReference,
            record.AcquisitionNotes,
            record.Description,
            record.KnownCosmeticDefects,
            record.CreatedAt,
            record.UpdatedAt,
            record.Version,
            attributes,
            accessories,
            events,
            acquisitionCostHistory,
            salePriceHistory,
            inspections,
            images);
    }
}
