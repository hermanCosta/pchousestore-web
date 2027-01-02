using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class SaleCreationPersistenceTests
{
    [PostgreSqlFact]
    public async Task CreateAsync_PersistsSaleLinesAndEventAtomicallyAndReplaysWithoutStockMutation()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sale_create_{Guid.NewGuid():N}";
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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Sale Actor", "EMPLOYEE");
            var repository = new SaleCreationRepository(context, session, TimeProvider.System);
            var command = new CreateSaleCommand(seed.CustomerId, [new SaleCreationLine(seed.CatalogItemId, 2)],
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

            var missingCustomer = await Assert.ThrowsAsync<SaleCreationException>(() =>
                repository.CreateAsync(command with { CustomerId = long.MaxValue, IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal("customer_not_found", missingCustomer.Code);
            Assert.Equal(404, missingCustomer.StatusCode);
            Assert.Empty(await context.Sales.ToListAsync());

            var eventFailureKey = Guid.NewGuid();
            await InstallFailureTriggerAsync(context, "sale_event", "fail_sale_event_insert");
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() =>
                repository.CreateAsync(command with { IdempotencyKey = eventFailureKey }, actor));
            Assert.IsType<PostgresException>(failure.InnerException);
            context.ChangeTracker.Clear();
            Assert.Empty(await context.Sales.ToListAsync());
            Assert.Empty(await context.SaleItems.ToListAsync());
            Assert.Empty(await context.SaleEvents.ToListAsync());
            Assert.False(await context.IdempotencyRecords.AnyAsync(record => record.IdempotencyKey == eventFailureKey));
            await DropFailureTriggerAsync(context, "sale_event", "fail_sale_event_insert");

            var first = await repository.CreateAsync(command, actor);
            var replay = await repository.CreateAsync(command, actor);

            Assert.Equal(201, first.StatusCode);
            Assert.Equal(first.StatusCode, replay.StatusCode);
            Assert.Equal(first.Resource.Id, replay.Resource.Id);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first.Resource),
                System.Text.Json.JsonSerializer.Serialize(replay.Resource));
            Assert.Equal("OPEN", first.Resource.Status);
            Assert.Equal("EUR", first.Resource.CurrencyCode);
            Assert.Equal(100m, first.Resource.Total);
            var line = Assert.Single(first.Resource.Lines);
            Assert.Equal("SERVICE", line.ItemKind);
            Assert.Equal("Repair", line.Description);
            Assert.Equal(2, line.Quantity);
            Assert.Equal(50m, line.UnitPrice);
            Assert.Equal(100m, line.LineTotal);
            Assert.Equal(1, await context.Sales.CountAsync());
            Assert.Equal(1, await context.SaleItems.CountAsync());
            var listHandler = new SaleListQueryHandler(
                new SaleListQueryValidator(),
                new SaleListRepository(context, session),
                session);
            var page = await listHandler.HandleAsync(new SaleListQuery(
                Search: "Customer",
                Statuses: ["OPEN"],
                Page: 1,
                PageSize: 10));
            var listedSale = Assert.Single(page.Items);
            Assert.Equal(first.Resource.Id, listedSale.Id);
            Assert.Equal("Test Customer", listedSale.CustomerName);
            Assert.Equal(100m, listedSale.Total);
            Assert.Equal(1, listedSale.LineCount);
            Assert.Equal(1, page.TotalPages);

            var saleEvent = await context.SaleEvents.SingleAsync();
            Assert.Equal("SALE_CREATED", saleEvent.EventType);
            Assert.Equal(seed.ShopId, saleEvent.ShopId);
            Assert.Equal(seed.EmployeeId, saleEvent.EmployeeId);
            Assert.Equal("Verified Sale Actor", actor.EmployeeNameSnapshot);
            Assert.Equal(1, await context.IdempotencyRecords.CountAsync(record => record.IdempotencyKey == command.IdempotencyKey));
            Assert.Empty(await context.InventoryMovements.ToListAsync());
            Assert.Empty(await context.InventoryReservations.ToListAsync());

            var serializedSale = await repository.CreateAsync(
                new CreateSaleCommand(seed.CustomerId,
                    [new SaleCreationLine(seed.SerializedCatalogItemId, 1, seed.RefurbishedUnitId)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()), actor);

            Assert.Equal(201, serializedSale.StatusCode);
            Assert.Equal(125m, serializedSale.Resource.Total);
            var serializedLine = Assert.Single(serializedSale.Resource.Lines);
            Assert.Equal("PRODUCT", serializedLine.ItemKind);
            Assert.Equal(1, serializedLine.Quantity);
            Assert.Equal(125m, serializedLine.UnitPrice);
            Assert.Equal(seed.RefurbishedUnitId.ToString(), serializedLine.RefurbishedUnitId);
            var persistedSerializedLine = await context.SaleItems.SingleAsync(item => item.SaleId == long.Parse(serializedSale.Resource.Id));
            Assert.Equal(seed.RefurbishedUnitId, persistedSerializedLine.RefurbishedUnitId);
            Assert.Equal(125m, persistedSerializedLine.LineTotal);

            var serializedEvent = await context.SaleEvents.SingleAsync(item => item.SaleId == long.Parse(serializedSale.Resource.Id));
            using (var payload = System.Text.Json.JsonDocument.Parse(serializedEvent.PayloadJson))
            {
                var serializedPayloadLine = payload.RootElement.GetProperty("lines")[0];
                Assert.Equal(seed.RefurbishedUnitId,
                    serializedPayloadLine.GetProperty("refurbishedUnitId").GetInt64());
                var unitSnapshot = serializedPayloadLine.GetProperty("refurbishedUnitSnapshot");
                Assert.Equal("Test Brand", unitSnapshot.GetProperty("brand").GetString());
                Assert.Equal("Test Model", unitSnapshot.GetProperty("model").GetString());
                Assert.Equal("A", unitSnapshot.GetProperty("conditionGradeCode").GetString());
                Assert.Equal("Minor screen scratch", unitSnapshot.GetProperty("knownCosmeticDefects").GetString());
                Assert.Equal("Power adapter", unitSnapshot.GetProperty("accessories")[0].GetProperty("name").GetString());
            }

            var originalUnitAssetCode = (await context.RefurbishedUnits.AsNoTracking()
                .SingleAsync(unit => unit.Id == seed.RefurbishedUnitId)).AssetCode;
            var saleDetails = await new SaleListRepository(context, session)
                .GetDetailsAsync(long.Parse(serializedSale.Resource.Id));
            var serializedDetailsLine = Assert.Single(saleDetails!.Lines);
            var saleUnitSnapshot = Assert.IsType<SaleRefurbishedUnitSnapshotDto>(
                serializedDetailsLine.RefurbishedUnitSnapshot);
            Assert.Equal(originalUnitAssetCode, saleUnitSnapshot.AssetCode);
            Assert.Equal("Test Brand", saleUnitSnapshot.Brand);
            Assert.Equal("Test Model", saleUnitSnapshot.Model);
            Assert.Equal("A", saleUnitSnapshot.ConditionGradeCode);
            Assert.Equal("Minor screen scratch", saleUnitSnapshot.KnownCosmeticDefects);
            Assert.Equal("Power adapter", Assert.Single(saleUnitSnapshot.Accessories).Name);

            var currentUnit = await context.RefurbishedUnits.SingleAsync(unit => unit.Id == seed.RefurbishedUnitId);
            currentUnit.Brand = "Updated Brand";
            currentUnit.KnownCosmeticDefects = "Updated defects";
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var historicalSaleDetails = await new SaleListRepository(context, session)
                .GetDetailsAsync(long.Parse(serializedSale.Resource.Id));
            var historicalSnapshot = Assert.IsType<SaleRefurbishedUnitSnapshotDto>(
                Assert.Single(historicalSaleDetails!.Lines).RefurbishedUnitSnapshot);
            Assert.Equal("Test Brand", historicalSnapshot.Brand);
            Assert.Equal("Minor screen scratch", historicalSnapshot.KnownCosmeticDefects);

            var missingUnit = await Assert.ThrowsAsync<SaleCreationException>(() =>
                repository.CreateAsync(new CreateSaleCommand(seed.CustomerId,
                    [new SaleCreationLine(seed.SerializedCatalogItemId, 1)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()), actor));
            Assert.Equal("refurbished_unit_required", missingUnit.Code);

            var invalidQuantity = await Assert.ThrowsAsync<SaleCreationException>(() =>
                repository.CreateAsync(new CreateSaleCommand(seed.CustomerId,
                    [new SaleCreationLine(seed.SerializedCatalogItemId, 2, seed.RefurbishedUnitId)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()), actor));
            Assert.Equal("refurbished_unit_quantity_must_be_one", invalidQuantity.Code);

            var duplicatedUnit = await Assert.ThrowsAsync<SaleCreationException>(() =>
                repository.CreateAsync(new CreateSaleCommand(seed.CustomerId,
                    [
                        new SaleCreationLine(seed.SerializedCatalogItemId, 1, seed.RefurbishedUnitId),
                        new SaleCreationLine(seed.SerializedCatalogItemId, 1, seed.RefurbishedUnitId)
                    ],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()), actor));
            Assert.Equal("refurbished_unit_duplicated", duplicatedUnit.Code);

            var reusedKey = await Assert.ThrowsAsync<SaleCreationException>(() =>
                repository.CreateAsync(command with { Lines = [new SaleCreationLine(seed.CatalogItemId, 1)] }, actor));
            Assert.Equal("idempotency_key_reused", reusedKey.Code);
            var reusedRefurbishedUnit = await Assert.ThrowsAsync<SaleCreationException>(() =>
                repository.CreateAsync(new CreateSaleCommand(seed.CustomerId,
                    [new SaleCreationLine(seed.SerializedCatalogItemId, 1, seed.RefurbishedUnitId)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()), actor));
            Assert.Equal("refurbished_unit_already_linked", reusedRefurbishedUnit.Code);

            Assert.Equal(2, await context.Sales.CountAsync());
            Assert.Equal(2, await context.SaleEvents.CountAsync());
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
        var company = new CompanyRecord { Name = "Sale Test", Address = "Test", ContactOne = "Test", IsActive = true };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord { CompanyId = company.Id, Code = "SALE", Name = "Sale Shop", IsActive = true };
        var person = new PersonRecord { CompanyId = company.Id, FirstName = "Test", LastName = "Customer", ContactNo = "+353000000000" };
        var employee = new EmployeeRecord { CompanyId = company.Id, EmployeeCode = "employee", PasswordHash = "unused", IsActive = true, CreatedAt = now, UpdatedAt = now };
        context.AddRange(shop, person, employee);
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
        var service = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "SERVICE",
            Name = "Repair",
            ListPrice = 50m,
            ServiceDescription = "Repair service",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var category = new ProductCategoryRecord
        {
            CompanyId = company.Id,
            Name = "Computers",
            Code = "COMPUTERS",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(customer, service, category);
        await context.SaveChangesAsync();

        var serializedProduct = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "PRODUCT",
            Name = "Refurbished Laptop",
            ListPrice = 999m,
            ProductCategoryId = category.Id,
            InventoryTrackingMode = "SERIALIZED_UNIT",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var grade = new RefurbishedConditionGradeRecord
        {
            CompanyId = company.Id,
            Code = "A",
            Name = "Excellent",
            IsActive = true
        };
        context.AddRange(serializedProduct, grade);
        await context.SaveChangesAsync();

        var unit = new RefurbishedUnitRecord
        {
            CompanyId = company.Id,
            ProductCatalogItemId = serializedProduct.Id,
            CurrentShopId = shop.Id,
            Brand = "Test Brand",
            Model = "Test Model",
            ConditionGradeId = grade.Id,
            FunctionalTestStatus = "PASSED",
            Status = "AVAILABLE",
            KnownCosmeticDefects = "Minor screen scratch",
            AcquisitionDate = DateOnly.FromDateTime(now),
            AcquisitionCost = 80m,
            SalePrice = 125m,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.RefurbishedUnits.Add(unit);
        await context.SaveChangesAsync();
        context.RefurbishedUnitAccessories.Add(new RefurbishedUnitAccessoryRecord
        {
            CompanyId = company.Id,
            RefurbishedUnitId = unit.Id,
            Name = "Power adapter",
            Status = "INCLUDED",
            DisplayOrder = 1,
            CreatedAt = now,
            UpdatedAt = now
        });
        await context.SaveChangesAsync();

        return new Seed(company.Id, shop.Id, customer.Id, service.Id, employee.Id, serializedProduct.Id, unit.Id);
    }

    private static async Task InstallFailureTriggerAsync(PcHouseStoreDbContext context, string table, string trigger)
    {
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"""
            CREATE FUNCTION {trigger}() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'injected sale persistence failure'; END;
            $$;
            CREATE TRIGGER {trigger} BEFORE INSERT ON {table}
            FOR EACH ROW EXECUTE FUNCTION {trigger}();
            """;
        await command.ExecuteNonQueryAsync();
        await context.Database.CloseConnectionAsync();
    }

    private static async Task DropFailureTriggerAsync(PcHouseStoreDbContext context, string table, string trigger)
    {
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"DROP TRIGGER {trigger} ON {table}; DROP FUNCTION {trigger}();";
        await command.ExecuteNonQueryAsync();
        await context.Database.CloseConnectionAsync();
    }

    private sealed record Seed(long CompanyId, long ShopId, long CustomerId, long CatalogItemId, long EmployeeId, long SerializedCatalogItemId, long RefurbishedUnitId);

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
