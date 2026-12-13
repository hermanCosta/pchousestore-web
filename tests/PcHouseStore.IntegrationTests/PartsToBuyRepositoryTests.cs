using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class PartsToBuyRepositoryTests
{
    [PostgreSqlFact]
    public async Task PartsToBuyProjection_GroupsUncoveredDemandAndSubtractsAvailableStock()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_parts_to_buy_{Guid.NewGuid():N}";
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
            var seed = await SeedAsync(context);

            context.ServicePartRequirements.Add(new ServicePartRequirementRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                ServiceOrderId = seed.ServiceOrderId,
                ServiceOrderItemId = seed.ServiceOrderItemId,
                ProductCatalogItemId = seed.ProductCatalogItemId,
                SourceItemType = "PRODUCT",
                RequiredQuantity = 8,
                BlocksWork = true,
                Status = "OPEN",
                CreatedByEmployeeId = seed.EmployeeId,
                CreatedAt = DateTime.UtcNow
            });
            await context.SaveChangesAsync();

            var createdAt = DateTime.UtcNow;
            context.ManualPartsToBuyEntries.AddRange(
                new ManualPartsToBuyEntryRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    Quantity = 2,
                    ReferenceUrls = [],
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = createdAt.AddMinutes(-2),
                    UpdatedByEmployeeId = seed.EmployeeId,
                    UpdatedAt = createdAt.AddMinutes(-2)
                },
                new ManualPartsToBuyEntryRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    Description = "USB-C adapter",
                    Quantity = 1,
                    ReferenceUrls = ["https://parts.example/usb-c-adapter"],
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = createdAt.AddMinutes(-1),
                    UpdatedByEmployeeId = seed.EmployeeId,
                    UpdatedAt = createdAt.AddMinutes(-1)
                },
                new ManualPartsToBuyEntryRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    Description = "USB-C adapter",
                    Quantity = 3,
                    ReferenceUrls = [],
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = createdAt,
                    UpdatedByEmployeeId = seed.EmployeeId,
                    UpdatedAt = createdAt
                });
            await context.SaveChangesAsync();

            var repository = new PartsToBuyRepository(context);
            var result = await repository.ListAsync(seed.CompanyId, seed.ShopId, new PartsToBuyQuery());

            var group = Assert.Single(result.ServiceOrderDemand);
            Assert.Equal(seed.ProductCatalogItemId.ToString(), group.ProductId);
            Assert.Equal("Memory", group.ProductName);
            Assert.Equal(8, group.TotalUncoveredQuantity);
            Assert.Equal(5, group.AvailableStockQuantity);
            Assert.Equal(3, group.QuantityToBuy);
            var order = Assert.Single(group.ServiceOrders);
            Assert.Equal(seed.ServiceOrderId.ToString(), order.ServiceOrderId);
            Assert.Equal(8, order.UncoveredQuantity);

            Assert.Equal(3, result.ManualEntries.Count);
            var productEntry = Assert.Single(result.ManualEntries.Where(entry => entry.ProductCatalogItemId == seed.ProductCatalogItemId.ToString()));
            Assert.Equal("Memory", productEntry.ProductName);
            Assert.Equal(new[] { "https://parts.example/memory", "https://parts.example/memory-alt" }, productEntry.ReferenceUrls);
            var textEntries = result.ManualEntries.Where(entry => entry.Description == "USB-C adapter").ToArray();
            Assert.Equal(2, textEntries.Length);
            Assert.Contains("https://parts.example/usb-c-adapter", textEntries.SelectMany(entry => entry.ReferenceUrls));

            var matchingSearch = await repository.ListAsync(seed.CompanyId, seed.ShopId, new PartsToBuyQuery("mem"));
            Assert.Single(matchingSearch.ServiceOrderDemand);
            Assert.Single(matchingSearch.ManualEntries);

            var textSearch = await repository.ListAsync(seed.CompanyId, seed.ShopId, new PartsToBuyQuery("usb"));
            Assert.Empty(textSearch.ServiceOrderDemand);
            Assert.Equal(2, textSearch.ManualEntries.Count);

            var emptySearch = await repository.ListAsync(seed.CompanyId, seed.ShopId, new PartsToBuyQuery("ssd"));
            Assert.Empty(emptySearch.ServiceOrderDemand);
            Assert.Empty(emptySearch.ManualEntries);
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

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Parts to Buy Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord { CompanyId = company.Id, Code = "PARTS", Name = "Parts Shop", IsActive = true };
        var person = new PersonRecord { CompanyId = company.Id, FirstName = "Test", LastName = "Customer", ContactNo = "+353000000002" };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "parts-employee",
            PasswordHash = "unused",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(shop, person, employee);
        await context.SaveChangesAsync();

        var customer = new CustomerRecord
        {
            CompanyId = company.Id,
            PersonId = person.Id,
            PhoneE164 = "+353000000002",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var device = new DeviceRecord { CompanyId = company.Id, Brand = "Test", Model = "Laptop", SerialNumber = "PARTS-DEVICE", IsActive = true };
        var category = new ProductCategoryRecord
        {
            CompanyId = company.Id,
            Name = "Hardware",
            Code = "HARDWARE",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(customer, device, category);
        await context.SaveChangesAsync();

        var product = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "PRODUCT",
            Name = "Memory",
            ListPrice = 10m,
            ProductCategoryId = category.Id,
            InventoryTrackingMode = "QUANTITY",
            ReferenceUrls = ["https://parts.example/memory", "https://parts.example/memory-alt"],
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.CatalogItems.Add(product);
        await context.SaveChangesAsync();

        var order = new ServiceOrderRecord
        {
            CompanyId = company.Id,
            OriginShopId = shop.Id,
            ShopId = shop.Id,
            DisplayNumber = 1,
            CustomerId = customer.Id,
            DeviceId = device.Id,
            CreatedAt = now,
            CreatedByEmployeeId = employee.Id,
            Status = "CREATED",
            CurrencyCode = "EUR",
            Subtotal = 80m,
            TaxTotal = 0m,
            Total = 80m,
            BalanceDue = 80m
        };
        context.ServiceOrders.Add(order);
        await context.SaveChangesAsync();

        var orderItem = new ServiceOrderItemRecord
        {
            CompanyId = company.Id,
            ServiceOrderId = order.Id,
            CatalogItemId = product.Id,
            ItemType = "PRODUCT",
            NameSnapshot = "Memory",
            Quantity = 8,
            UnitPrice = 10m,
            Discount = 0m,
            TaxableAmount = 80m,
            TaxAmount = 0m,
            LineTotal = 80m
        };
        context.ServiceOrderItems.Add(orderItem);
        await context.SaveChangesAsync();

        var inventory = new ShopInventoryRecord
        {
            CompanyId = company.Id,
            ShopId = shop.Id,
            ProductCatalogItemId = product.Id,
            IsQuantityTrackedProduct = true,
            QuantityOnHand = 0,
            QuantityReserved = 0
        };
        context.ShopInventories.Add(inventory);
        await context.SaveChangesAsync();
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            inventory.QuantityOnHand = 5;
            context.InventoryMovements.Add(new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = inventory.Id,
                QuantityDelta = 5,
                MovementKind = "RECEIPT",
                EmployeeId = employee.Id,
                OccurredAt = now,
                Reason = "Initial Parts to Buy test receipt"
            });
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        return new Seed(company.Id, shop.Id, employee.Id, order.Id, orderItem.Id, product.Id);
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long EmployeeId,
        long ServiceOrderId,
        long ServiceOrderItemId,
        long ProductCatalogItemId);
}
