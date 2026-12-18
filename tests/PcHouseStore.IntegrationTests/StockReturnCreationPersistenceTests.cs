using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockReturnCreationPersistenceTests
{
    [PostgreSqlFact]
    public async Task CreateAsync_PersistsReturnAndReusesIdempotencyKeyAfterExpiry()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_return_create_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context);
            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Return Actor", "EMPLOYEE");
            var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
            var repository = new StockReturnCreationRepository(context, session, clock);
            var key = Guid.NewGuid();
            var command = new CreateStockReturnCommand(
                seed.SaleId,
                null,
                null,
                [new StockReturnLineSelection(seed.SaleItemId, 1)],
                "Customer returned one item",
                new EmployeeCredentialChallenge("employee", "secret"),
                key);

            var first = await repository.CreateAsync(command, actor);
            var replay = await repository.CreateAsync(command, actor);

            Assert.Equal(201, first.StatusCodeOrDefault());
            Assert.Equal(first.Id, replay.Id);
            Assert.Equal(first.Status, "RECEIVED");
            var firstLine = Assert.Single(first.Lines);
            Assert.Equal(seed.SaleItemId.ToString(), firstLine.SourceItemId);
            Assert.Equal(seed.ProductId.ToString(), firstLine.ProductCatalogItemId);
            Assert.Equal(1, firstLine.QuantityReceived);
            Assert.Equal("PENDING_INSPECTION", firstLine.InspectionStatus);
            Assert.Equal(1, await context.StockReturns.CountAsync());
            Assert.Equal(1, await context.StockReturnLines.CountAsync());

            await context.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE idempotency_record
                SET expires_at = {clock.GetUtcNow().UtcDateTime.AddSeconds(-1)}
                WHERE shop_id = {seed.ShopId}
                  AND operation_code = "STOCK_RETURN_CREATE"
                  AND resource_type = "Sale"
                  AND resource_id = {seed.SaleId}
                  AND idempotency_key = {key}
                """);

            clock.Advance(TimeSpan.FromSeconds(2));
            var second = await repository.CreateAsync(command, actor);

            Assert.NotEqual(first.Id, second.Id);
            Assert.Equal(2, await context.StockReturns.CountAsync());
            Assert.Equal(2, await context.StockReturnLines.CountAsync());
            Assert.Equal(2, await context.IdempotencyRecords.CountAsync(record =>
                record.ShopId == seed.ShopId &&
                record.OperationCode == "STOCK_RETURN_CREATE" &&
                record.ResourceType == "Sale" &&
                record.ResourceId == seed.SaleId &&
                record.IdempotencyKey == key));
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
            Name = "Stock Return Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord { CompanyId = company.Id, Code = "RETURN", Name = "Return Shop", IsActive = true };
        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Test",
            LastName = "Customer",
            ContactNo = "+353000000000"
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "employee",
            PasswordHash = "unused",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var category = new ProductCategoryRecord
        {
            CompanyId = company.Id,
            Name = "Test Products",
            Code = "TEST",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(shop, person, employee, category);
        await context.SaveChangesAsync();

        var customer = new CustomerRecord
        {
            CompanyId = company.Id,
            PersonId = person.Id,
            PhoneE164 = "+353000000000",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var product = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "PRODUCT",
            Name = "Returned Product",
            ListPrice = 25m,
            ProductCategoryId = category.Id,
            InventoryTrackingMode = "QUANTITY",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(customer, product);
        await context.SaveChangesAsync();

        var sale = new SaleRecord
        {
            CompanyId = company.Id,
            ShopId = shop.Id,
            CustomerId = customer.Id,
            CreatedByEmployeeId = employee.Id,
            Status = "CANCELLED",
            CurrencyCode = "EUR",
            Total = 50m,
            CreatedAt = now,
            UpdatedAt = now,
            CancelledAt = now,
            CancelledByEmployeeId = employee.Id
        };
        context.Sales.Add(sale);
        await context.SaveChangesAsync();

        var saleItem = new SaleItemRecord
        {
            CompanyId = company.Id,
            SaleId = sale.Id,
            CatalogItemId = product.Id,
            ItemKindSnapshot = "PRODUCT",
            DescriptionSnapshot = product.Name,
            Quantity = 2,
            UnitPrice = 25m,
            LineTotal = 50m
        };
        context.SaleItems.Add(saleItem);
        await context.SaveChangesAsync();

        var inventory = new ShopInventoryRecord
        {
            CompanyId = company.Id,
            ShopId = shop.Id,
            ProductCatalogItemId = product.Id,
            IsQuantityTrackedProduct = true,
            QuantityOnHand = 3,
            QuantityReserved = 0
        };
        context.ShopInventories.Add(inventory);
        await context.SaveChangesAsync();

        context.InventoryMovements.AddRange(
            new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = inventory.Id,
                QuantityDelta = 5,
                MovementKind = "RECEIPT",
                EmployeeId = employee.Id,
                OccurredAt = now,
                Reason = "Initial test stock"
            },
            new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = inventory.Id,
                QuantityDelta = -2,
                MovementKind = "SALE_CONSUMPTION",
                EmployeeId = employee.Id,
                OccurredAt = now,
                Reason = "Cancelled sale consumption",
                SaleId = sale.Id,
                SaleItemId = saleItem.Id
            });
        await context.SaveChangesAsync();

        return new Seed(company.Id, shop.Id, customer.Id, employee.Id, product.Id, sale.Id, saleItem.Id);
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long CustomerId,
        long EmployeeId,
        long ProductId,
        long SaleId,
        long SaleItemId);

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;

        public override DateTimeOffset GetUtcNow() => current;

        public void Advance(TimeSpan duration) => current = current.Add(duration);
    }
}
