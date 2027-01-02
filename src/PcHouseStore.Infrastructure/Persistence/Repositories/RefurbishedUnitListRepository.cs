using System.Data;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Refurbished.Listing;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class RefurbishedUnitListRepository(PcHouseStoreDbContext dbContext) : IRefurbishedUnitListRepository
{
    public async Task<RefurbishedUnitListResponseDto> ListAsync(
        long companyId,
        RefurbishedUnitListQuery query,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY;", cancellationToken);

        var rows =
            from unit in dbContext.RefurbishedUnits.AsNoTracking()
            join product in dbContext.CatalogItems.AsNoTracking()
                on new { Id = unit.ProductCatalogItemId, unit.CompanyId } equals new { Id = product.Id, product.CompanyId }
            join category in dbContext.ProductCategories.AsNoTracking()
                on new { Id = product.ProductCategoryId!.Value, product.CompanyId } equals new { Id = category.Id, category.CompanyId }
            join grade in dbContext.RefurbishedConditionGrades.AsNoTracking()
                on new { Id = unit.ConditionGradeId, unit.CompanyId } equals new { Id = grade.Id, grade.CompanyId }
            join shop in dbContext.Shops.AsNoTracking()
                on new { Id = unit.CurrentShopId, unit.CompanyId } equals new { Id = (long?)shop.Id, shop.CompanyId } into shopJoin
            from currentShop in shopJoin.DefaultIfEmpty()
            where unit.CompanyId == companyId
            select new { Unit = unit, Product = product, Category = category, Grade = grade, Shop = currentShop };

        if (query.Statuses is { Count: > 0 })
            rows = rows.Where(row => query.Statuses.Contains(row.Unit.Status));
        if (query.ProductCategoryId is long categoryId)
            rows = rows.Where(row => row.Category.Id == categoryId);
        if (query.ProductCatalogItemId is long productCatalogItemId)
            rows = rows.Where(row => row.Unit.ProductCatalogItemId == productCatalogItemId);
        if (query.ExcludeLinkedToNonCancelledSale)
        {
            rows = rows.Where(row => !dbContext.SaleItems.Any(saleItem =>
                saleItem.CompanyId == companyId &&
                saleItem.RefurbishedUnitId == row.Unit.Id &&
                dbContext.Sales.Any(sale =>
                    sale.CompanyId == companyId &&
                    sale.Id == saleItem.SaleId &&
                    sale.Status != "CANCELLED")));
        }
        if (query.GradeCode is not null)
            rows = rows.Where(row => row.Grade.Code == query.GradeCode);
        if (query.CurrentShopId is long shopId)
            rows = rows.Where(row => row.Unit.CurrentShopId == shopId);
        if (query.AcquisitionDateFrom is DateOnly dateFrom)
            rows = rows.Where(row => row.Unit.AcquisitionDate >= dateFrom);
        if (query.AcquisitionDateTo is DateOnly dateTo)
            rows = rows.Where(row => row.Unit.AcquisitionDate <= dateTo);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLikePattern(query.Search)}%";
            rows = rows.Where(row =>
                EF.Functions.ILike(row.Unit.AssetCode, pattern, "\\") ||
                EF.Functions.ILike(row.Unit.Brand, pattern, "\\") ||
                EF.Functions.ILike(row.Unit.Model, pattern, "\\") ||
                (row.Unit.ManufacturerNameNormalized != null && EF.Functions.ILike(row.Unit.ManufacturerNameNormalized, pattern, "\\")) ||
                (row.Unit.SerialNumberNormalized != null && EF.Functions.ILike(row.Unit.SerialNumberNormalized, pattern, "\\")) ||
                EF.Functions.ILike(row.Category.Name, pattern, "\\") ||
                EF.Functions.ILike(row.Product.Name, pattern, "\\") ||
                (row.Shop != null && EF.Functions.ILike(row.Shop.Name, pattern, "\\")));
        }

        var totalItems = await rows.LongCountAsync(cancellationToken);
        var descending = query.SortDirection == "desc";
        var ordered = query.SortBy switch
        {
            "assetCode" => descending
                ? rows.OrderByDescending(x => x.Unit.AssetCode).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.AssetCode).ThenBy(x => x.Unit.Id),
            "brand" => descending
                ? rows.OrderByDescending(x => x.Unit.Brand).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.Brand).ThenBy(x => x.Unit.Id),
            "model" => descending
                ? rows.OrderByDescending(x => x.Unit.Model).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.Model).ThenBy(x => x.Unit.Id),
            "status" => descending
                ? rows.OrderByDescending(x => x.Unit.Status).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.Status).ThenBy(x => x.Unit.Id),
            "acquisitionDate" => descending
                ? rows.OrderByDescending(x => x.Unit.AcquisitionDate).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.AcquisitionDate).ThenBy(x => x.Unit.Id),
            "acquisitionCost" => descending
                ? rows.OrderByDescending(x => x.Unit.AcquisitionCost).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.AcquisitionCost).ThenBy(x => x.Unit.Id),
            "salePrice" => descending
                ? rows.OrderByDescending(x => x.Unit.SalePrice).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.SalePrice).ThenBy(x => x.Unit.Id),
            _ => descending
                ? rows.OrderByDescending(x => x.Unit.CreatedAt).ThenByDescending(x => x.Unit.Id)
                : rows.OrderBy(x => x.Unit.CreatedAt).ThenBy(x => x.Unit.Id)
        };

        var items = await ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(row => new RefurbishedUnitListItemDto(
                row.Unit.Id.ToString(),
                row.Unit.AssetCode,
                row.Unit.ProductCatalogItemId,
                row.Category.Name,
                row.Unit.Brand,
                row.Unit.Model,
                row.Unit.ManufacturerNameNormalized,
                row.Unit.SerialNumberNormalized,
                row.Grade.Code,
                row.Grade.Name,
                row.Unit.Status,
                row.Unit.FunctionalTestStatus,
                row.Unit.CurrentShopId,
                row.Shop == null ? null : row.Shop.Name,
                row.Unit.AcquisitionDate,
                row.Unit.AcquisitionCost,
                row.Unit.SalePrice,
                row.Unit.CreatedAt))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)query.PageSize);
        return new RefurbishedUnitListResponseDto(items, query.Page, query.PageSize, totalItems, totalPages);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
