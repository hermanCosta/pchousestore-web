using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class PartsToBuyRepository(PcHouseStoreDbContext dbContext) : IPartsToBuyRepository
{
    public async Task<PartsToBuyResponseDto> ListAsync(
        long companyId,
        long shopId,
        PartsToBuyQuery query,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));

        var requirements =
            from requirement in dbContext.ServicePartRequirements.AsNoTracking()
            join order in dbContext.ServiceOrders.AsNoTracking()
                on new { requirement.ServiceOrderId, requirement.CompanyId } equals new { ServiceOrderId = order.Id, order.CompanyId }
            join product in dbContext.CatalogItems.AsNoTracking()
                on new { requirement.ProductCatalogItemId, requirement.CompanyId } equals new { ProductCatalogItemId = product.Id, product.CompanyId }
            join customer in dbContext.Customers.AsNoTracking()
                on new { order.CustomerId, order.CompanyId } equals new { CustomerId = customer.Id, customer.CompanyId }
            join person in dbContext.People.AsNoTracking()
                on new { customer.PersonId, customer.CompanyId } equals new { PersonId = person.Id, person.CompanyId }
            join device in dbContext.Devices.AsNoTracking()
                on new { order.DeviceId, order.CompanyId } equals new { DeviceId = device.Id, device.CompanyId }
            where requirement.CompanyId == companyId &&
                  requirement.ShopId == shopId &&
                  requirement.Status != "CANCELLED"
            select new
            {
                Requirement = requirement,
                Order = order,
                Product = product,
                Person = person,
                Device = device,
                ReservedQuantity = dbContext.InventoryReservationLines
                    .Where(line => line.ServiceOrderItemId == requirement.ServiceOrderItemId &&
                                   line.ServiceOrderId == requirement.ServiceOrderId &&
                                   line.CompanyId == requirement.CompanyId &&
                                   line.ShopId == requirement.ShopId)
                    .Select(line => line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased)
                    .Sum(),
                Inventory = dbContext.ShopInventories
                    .Where(inventory => inventory.ShopId == requirement.ShopId &&
                                        inventory.CompanyId == requirement.CompanyId &&
                                        inventory.ProductCatalogItemId == requirement.ProductCatalogItemId)
                    .Select(inventory => new
                    {
                        inventory.QuantityOnHand,
                        inventory.QuantityReserved
                    })
                    .FirstOrDefault()
            };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLikePattern(query.Search.Trim())}%";
            requirements = requirements.Where(row => EF.Functions.ILike(row.Product.Name, pattern, "\\"));
        }

        var rows = await requirements
            .Select(row => new PartsToBuyRequirementProjection(
                row.Product.Id,
                row.Product.Name,
                row.Order.Id,
                row.Order.DisplayNumber,
                row.Order.CreatedAt,
                row.Person.FirstName + " " + row.Person.LastName,
                row.Device.Brand,
                row.Device.Model,
                row.Requirement.RequiredQuantity,
                row.ReservedQuantity,
                row.Inventory == null
                    ? 0
                    : Math.Max(row.Inventory.QuantityOnHand - row.Inventory.QuantityReserved, 0)))
            .ToListAsync(cancellationToken);

        var groups = rows
            .Select(row => row with
            {
                UncoveredQuantity = Math.Max(row.RequiredQuantity - row.ReservedQuantity, 0)
            })
            .Where(row => row.UncoveredQuantity > 0)
            .GroupBy(row => new { row.ProductId, row.ProductName })
            .Select(group =>
            {
                var contributions = group
                    .GroupBy(row => new
                    {
                        row.ServiceOrderId,
                        row.DisplayNumber,
                        row.ServiceOrderCreatedAtUtc,
                        row.CustomerName,
                        row.DeviceBrand,
                        row.DeviceModel
                    })
                    .Select(orderGroup => new PartsToBuyServiceOrderContributionDto(
                        orderGroup.Key.ServiceOrderId.ToString(),
                        orderGroup.Key.DisplayNumber,
                        orderGroup.Key.ServiceOrderCreatedAtUtc,
                        orderGroup.Key.CustomerName,
                        orderGroup.Key.DeviceBrand,
                        orderGroup.Key.DeviceModel,
                        orderGroup.Sum(row => row.UncoveredQuantity)))
                    .OrderByDescending(order => order.CreatedAtUtc)
                    .ThenByDescending(order => order.DisplayNumber)
                    .ToArray();
                var totalUncovered = contributions.Sum(item => item.UncoveredQuantity);
                var available = group.Max(row => row.AvailableStockQuantity);
                return new PartsToBuyProductGroupDto(
                    group.Key.ProductId.ToString(),
                    group.Key.ProductName,
                    totalUncovered,
                    available,
                    Math.Max(totalUncovered - available, 0),
                    contributions[0].CreatedAtUtc,
                    contributions);
            })
            .Where(group => group.QuantityToBuy > 0)
            .OrderByDescending(group => group.LatestServiceOrderCreatedAtUtc)
            .ThenBy(group => group.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var manualQuery =
            from entry in dbContext.ManualPartsToBuyEntries.AsNoTracking()
            join product in dbContext.CatalogItems.AsNoTracking()
                on new { ProductCatalogItemId = entry.ProductCatalogItemId, entry.CompanyId }
                equals new { ProductCatalogItemId = (long?)product.Id, product.CompanyId } into products
            from product in products.DefaultIfEmpty()
            where entry.CompanyId == companyId && entry.ShopId == shopId
            select new
            {
                Entry = entry,
                ProductName = product == null ? null : product.Name
            };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLikePattern(query.Search.Trim())}%";
            manualQuery = manualQuery.Where(row =>
                (row.ProductName != null && EF.Functions.ILike(row.ProductName, pattern, "\\")) ||
                (row.Entry.Description != null && EF.Functions.ILike(row.Entry.Description, pattern, "\\")));
        }

        var manualRows = await manualQuery
            .OrderByDescending(row => row.Entry.CreatedAt)
            .ThenByDescending(row => row.Entry.Id)
            .Select(row => new
            {
                EntryId = row.Entry.Id,
                ProductCatalogItemId = row.Entry.ProductCatalogItemId,
                row.ProductName,
                row.Entry.Description,
                row.Entry.Quantity,
                row.Entry.CreatedAt,
                row.Entry.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        var productIds = manualRows
            .Where(row => row.ProductCatalogItemId.HasValue)
            .Select(row => row.ProductCatalogItemId!.Value)
            .Distinct()
            .ToArray();
        var productReferences = productIds.Length == 0
            ? new List<ProductExternalReferenceProjection>()
            : await dbContext.ProductExternalReferences.AsNoTracking()
                .Where(reference => reference.CompanyId == companyId && productIds.Contains(reference.ProductCatalogItemId))
                .OrderBy(reference => reference.SortOrder)
                .ThenBy(reference => reference.Id)
                .Select(reference => new ProductExternalReferenceProjection(reference.ProductCatalogItemId, reference.Url))
                .ToListAsync(cancellationToken);
        var manualEntryIds = manualRows.Select(row => row.EntryId).ToArray();
        var manualReferences = manualEntryIds.Length == 0
            ? new List<ManualPartToBuyReferenceProjection>()
            : await dbContext.ManualPartsToBuyReferences.AsNoTracking()
                .Where(reference => reference.CompanyId == companyId &&
                                    reference.ShopId == shopId &&
                                    manualEntryIds.Contains(reference.ManualPartToBuyId))
                .OrderBy(reference => reference.SortOrder)
                .ThenBy(reference => reference.Id)
                .Select(reference => new ManualPartToBuyReferenceProjection(reference.ManualPartToBuyId, reference.Url))
                .ToListAsync(cancellationToken);

        var productUrlsById = productReferences
            .GroupBy(reference => reference.ProductCatalogItemId)
            .ToDictionary(group => group.Key, group => group.Select(reference => reference.Url).ToArray());
        var manualUrlsById = manualReferences
            .GroupBy(reference => reference.ManualPartToBuyId)
            .ToDictionary(group => group.Key, group => group.Select(reference => reference.Url).ToArray());

        var manualEntries = manualRows.Select(row =>
        {
            IReadOnlyList<string> urls = row.ProductCatalogItemId is long productId
                ? productUrlsById.GetValueOrDefault(productId) ?? []
                : manualUrlsById.GetValueOrDefault(row.EntryId) ?? [];
            return new ManualPartsToBuyEntryDto(
                row.EntryId.ToString(CultureInfo.InvariantCulture),
                row.ProductCatalogItemId?.ToString(CultureInfo.InvariantCulture),
                row.ProductName,
                row.Description,
                row.Quantity,
                urls,
                row.CreatedAt,
                row.UpdatedAt);
        }).ToArray();

        return new PartsToBuyResponseDto(groups, manualEntries);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private sealed record ProductExternalReferenceProjection(long ProductCatalogItemId, string Url);
    private sealed record ManualPartToBuyReferenceProjection(long ManualPartToBuyId, string Url);

    private sealed record PartsToBuyRequirementProjection(
        long ProductId,
        string ProductName,
        long ServiceOrderId,
        long DisplayNumber,
        DateTime ServiceOrderCreatedAtUtc,
        string CustomerName,
        string DeviceBrand,
        string DeviceModel,
        int RequiredQuantity,
        int ReservedQuantity,
        int AvailableStockQuantity)
    {
        public int UncoveredQuantity { get; init; }
    }
}
