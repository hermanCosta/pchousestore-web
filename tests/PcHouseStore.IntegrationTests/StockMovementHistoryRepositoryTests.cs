using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Stock.Reporting;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockMovementHistoryRepositoryTests
{
    [PostgreSqlFact]
    public async Task ListAsync_FiltersByShopProductKindAndLocalDateAndUsesStablePaging()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_movements_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var company = new CompanyRecord
            {
                Name = "Stock Movement Test",
                Address = "Test",
                ContactOne = "Test",
                IsActive = true
            };
            context.Companies.Add(company);
            await context.SaveChangesAsync();

            var shop = new ShopRecord
            {
                CompanyId = company.Id,
                Code = "MOVE",
                Name = "Movement Shop",
                TimeZone = "Europe/Dublin",
                IsActive = true
            };
            var otherShop = new ShopRecord
            {
                CompanyId = company.Id,
                Code = "OTHER",
                Name = "Other Shop",
                TimeZone = "Europe/Dublin",
                IsActive = true
            };
            var employee = new EmployeeRecord
            {
                CompanyId = company.Id,
                EmployeeCode = "movement-employee",
                PasswordHash = "unused",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            var category = new ProductCategoryRecord
            {
                CompanyId = company.Id,
                Name = "Hardware",
                Code = "HARDWARE",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            context.AddRange(shop, otherShop, employee, category);
            await context.SaveChangesAsync();

            var product = new CatalogItemRecord
            {
                CompanyId = company.Id,
                Kind = "PRODUCT",
                Name = "Movement Test Memory",
                Sku = "SKU-00000010",
                ListPrice = 25m,
                ProductCategoryId = category.Id,
                InventoryTrackingMode = "QUANTITY",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            context.CatalogItems.Add(product);
            await context.SaveChangesAsync();

            var shopInventory = new ShopInventoryRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                IsQuantityTrackedProduct = true,
                QuantityOnHand = 0,
                QuantityReserved = 0
            };
            var otherInventory = new ShopInventoryRecord
            {
                CompanyId = company.Id,
                ShopId = otherShop.Id,
                ProductCatalogItemId = product.Id,
                IsQuantityTrackedProduct = true,
                QuantityOnHand = 0,
                QuantityReserved = 0
            };
            context.AddRange(shopInventory, otherInventory);
            await context.SaveChangesAsync();

            var firstMovement = new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = shopInventory.Id,
                QuantityDelta = 5,
                MovementKind = "RECEIPT",
                EmployeeId = employee.Id,
                OccurredAt = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc),
                Reason = "Supplier delivery"
            };
            var secondMovement = new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = shopInventory.Id,
                QuantityDelta = -1,
                MovementKind = "ADJUSTMENT_OUT",
                EmployeeId = employee.Id,
                OccurredAt = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc),
                Reason = "Damaged item"
            };
            var otherShopMovement = new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = otherShop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = otherInventory.Id,
                QuantityDelta = 9,
                MovementKind = "RECEIPT",
                EmployeeId = employee.Id,
                OccurredAt = new DateTime(2026, 12, 21, 13, 0, 0, DateTimeKind.Utc),
                Reason = "Other Shop delivery"
            };
            shopInventory.QuantityOnHand = 4;
            otherInventory.QuantityOnHand = 9;
            context.InventoryMovements.AddRange(firstMovement, secondMovement, otherShopMovement);
            await context.SaveChangesAsync();

            var repository = new StockMovementHistoryRepository(context);
            var page = await repository.ListAsync(
                company.Id,
                shop.Id,
                new StockMovementHistoryQuery(ProductId: product.Id, Page: 1, PageSize: 1));

            Assert.Equal(2, page.TotalCount);
            Assert.True(page.HasMore);
            Assert.Single(page.Items);
            Assert.Equal(secondMovement.Id.ToString(), page.Items[0].MovementId);
            Assert.Equal("ADJUSTMENT_OUT", page.Items[0].MovementKind);
            Assert.Equal(-1, page.Items[0].QuantityDelta);
            Assert.Equal("movement-employee", page.Items[0].EmployeeCode);
            Assert.Equal("Damaged item", page.Items[0].Reason);

            var filtered = await repository.ListAsync(
                company.Id,
                shop.Id,
                new StockMovementHistoryQuery(
                    ProductId: product.Id,
                    MovementKind: "RECEIPT",
                    FromDate: new DateOnly(2026, 12, 20),
                    ToDate: new DateOnly(2026, 12, 20)));
            var receipt = Assert.Single(filtered.Items);
            Assert.Equal(firstMovement.Id.ToString(), receipt.MovementId);
            Assert.Equal(1, filtered.TotalCount);
            Assert.False(filtered.HasMore);
        }
        finally
        {
            await using var admin = new NpgsqlConnection(baseConnectionString);
            await admin.OpenAsync();
            await using var drop = admin.CreateCommand();
            drop.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await drop.ExecuteNonQueryAsync();
        }
    }
}
