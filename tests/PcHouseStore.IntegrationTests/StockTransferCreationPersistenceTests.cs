using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferCreationPersistenceTests
{
    [PostgreSqlFact]
    public async Task CreateAsync_PersistsDraftLinesAndReplaysCanonicalRequest()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_create_{Guid.NewGuid():N}";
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
            var repository = new StockTransferCreationRepository(
                context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Transfer Actor", "EMPLOYEE");
            var key = Guid.NewGuid();
            var command = new CreateStockTransferCommand(
                seed.DestinationShopId,
                [
                    new StockTransferLineSelection(seed.SecondProductId, 2),
                    new StockTransferLineSelection(seed.FirstProductId, 3)
                ],
                new EmployeeCredentialChallenge("employee", "secret"),
                key);

            var created = await repository.CreateAsync(
                command, seed.CompanyId, seed.SourceShopId, actor);
            var replay = await repository.CreateAsync(
                command with { Lines = command.Lines!.Reverse().ToArray() },
                seed.CompanyId,
                seed.SourceShopId,
                actor);

            Assert.Equal("DRAFT", created.Status);
            Assert.Equal(seed.SourceShopId, created.SourceShopId);
            Assert.Equal(seed.DestinationShopId, created.DestinationShopId);
            Assert.Equal(actor.EmployeeId, created.CreatedByEmployeeId);
            Assert.Equal("Verified Transfer Actor", created.EmployeeNameSnapshot);
            Assert.Equal(2, created.Lines.Count);
            Assert.Equal(seed.FirstProductId, created.Lines[0].ProductCatalogItemId);
            Assert.Equal(3, created.Lines[0].QuantityRequested);
            Assert.Equal(seed.SecondProductId, created.Lines[1].ProductCatalogItemId);
            Assert.Equal(2, created.Lines[1].QuantityRequested);
            Assert.Equal(created.Id, replay.Id);
            Assert.Equal(
                System.Text.Json.JsonSerializer.Serialize(created),
                System.Text.Json.JsonSerializer.Serialize(replay));
            Assert.Equal(1, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer"));
            Assert.Equal(2, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_line"));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM idempotency_record WHERE idempotency_key = @key", key));
            Assert.Equal(0, await ScalarAsync(context, "SELECT COUNT(*) FROM inventory_movement"));

            var reusedKey = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
                repository.CreateAsync(
                    command with
                    {
                        Lines = [new StockTransferLineSelection(seed.FirstProductId, 1)]
                    },
                    seed.CompanyId,
                    seed.SourceShopId,
                    actor));
            Assert.Equal("idempotency_key_reused", reusedKey.Code);
            Assert.Equal(1, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer"));
            Assert.Equal(2, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_line"));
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

    [PostgreSqlFact]
    public async Task CreateAsync_PersistsSerializedUnitLinesAndReplaysIdempotently()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_create_serialized_{Guid.NewGuid():N}";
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
            var unitId = await CreateSerializedUnitAsync(context, seed);
            var repository = new StockTransferCreationRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Transfer Actor", "EMPLOYEE");
            var command = new CreateStockTransferCommand(
                seed.DestinationShopId,
                null,
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid(),
                SerializedUnits: [new StockTransferSerializedUnitSelection(unitId)]);

            var created = await repository.CreateAsync(command, seed.CompanyId, seed.SourceShopId, actor);
            var replay = await repository.CreateAsync(command, seed.CompanyId, seed.SourceShopId, actor);

            Assert.Equal("DRAFT", created.Status);
            Assert.Empty(created.Lines);
            var serializedLine = Assert.Single(created.SerializedUnits!);
            Assert.Equal(unitId, serializedLine.RefurbishedUnitId);
            Assert.Equal(created.Id, replay.Id);
            Assert.Equal(created.SerializedUnits, replay.SerializedUnits);
            Assert.Equal(1, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer"));
            Assert.Equal(1, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_unit_line"));
            Assert.Equal("DRAFT", await TextAsync(context,
                "SELECT status FROM stock_transfer_unit_line WHERE id = @id", serializedLine.Id));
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

    [PostgreSqlFact]
    public async Task CreateAsync_PersistsQuantityAndSerializedLinesInSameTransfer()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_create_mixed_{Guid.NewGuid():N}";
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
            var unitId = await CreateSerializedUnitAsync(context, seed);
            var repository = new StockTransferCreationRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Transfer Actor", "EMPLOYEE");
            var created = await repository.CreateAsync(
                new CreateStockTransferCommand(
                    seed.DestinationShopId,
                    [new StockTransferLineSelection(seed.FirstProductId, 4)],
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid(),
                    SerializedUnits: [new StockTransferSerializedUnitSelection(unitId)]),
                seed.CompanyId,
                seed.SourceShopId,
                actor);

            Assert.Single(created.Lines);
            Assert.Equal(4, created.Lines[0].QuantityRequested);
            Assert.Equal(unitId, Assert.Single(created.SerializedUnits!).RefurbishedUnitId);
            Assert.Equal(1, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer"));
            Assert.Equal(1, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_line"));
            Assert.Equal(1, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_unit_line"));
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

    [PostgreSqlFact]
    public async Task CreateAsync_RejectsUnavailableSerializedUnitWithoutPersistingTransfer()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_create_unavailable_{Guid.NewGuid():N}";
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
            var unitId = await CreateSerializedUnitAsync(context, seed);
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE refurbished_unit SET status = 'QUARANTINED' WHERE id = {unitId}");

            var repository = new StockTransferCreationRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Transfer Actor", "EMPLOYEE");
            var exception = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
                repository.CreateAsync(
                    new CreateStockTransferCommand(
                        seed.DestinationShopId,
                        null,
                        new EmployeeCredentialChallenge("employee", "secret"),
                        Guid.NewGuid(),
                        SerializedUnits: [new StockTransferSerializedUnitSelection(unitId)]),
                    seed.CompanyId,
                    seed.SourceShopId,
                    actor));

            Assert.Equal("stock_transfer_serialized_unit_unavailable", exception.Code);
            Assert.Equal(0, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer"));
            Assert.Equal(0, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_unit_line"));
            Assert.Equal("QUARANTINED", await TextAsync(context,
                "SELECT status FROM refurbished_unit WHERE id = @id", unitId));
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

    [PostgreSqlFact]
    public async Task CreateAsync_RejectsServiceAndInactiveProductsWithoutPersistingTransfer()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_invalid_{Guid.NewGuid():N}";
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
            var repository = new StockTransferCreationRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Transfer Actor", "EMPLOYEE");

            var serviceFailure = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
                repository.CreateAsync(
                    new CreateStockTransferCommand(
                        seed.DestinationShopId,
                        [new StockTransferLineSelection(seed.ServiceId, 1)],
                        new EmployeeCredentialChallenge("employee", "secret"),
                        Guid.NewGuid()),
                    seed.CompanyId,
                    seed.SourceShopId,
                    actor));
            Assert.Equal("stock_transfer_product_not_quantity_tracked", serviceFailure.Code);

            var inactiveFailure = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
                repository.CreateAsync(
                    new CreateStockTransferCommand(
                        seed.DestinationShopId,
                        [new StockTransferLineSelection(seed.InactiveProductId, 1)],
                        new EmployeeCredentialChallenge("employee", "secret"),
                        Guid.NewGuid()),
                    seed.CompanyId,
                    seed.SourceShopId,
                    actor));
            Assert.Equal("stock_transfer_product_inactive", inactiveFailure.Code);

            Assert.Equal(0, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer"));
            Assert.Equal(0, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_line"));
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

    private static async Task<long> CreateSerializedUnitAsync(PcHouseStoreDbContext context, Seed seed)
    {
        var now = DateTime.UtcNow;
        var connection = context.Database.GetDbConnection();
        await using var transaction = await context.Database.BeginTransactionAsync();
        await using var grade = connection.CreateCommand();
        grade.Transaction = transaction.GetDbTransaction();
        grade.CommandText = """
            INSERT INTO refurbished_condition_grade (company_id, code, name, is_active)
            VALUES (@company, 'A', 'Grade A', TRUE)
            RETURNING id
            """;
        grade.Parameters.Add(new NpgsqlParameter("company", seed.CompanyId));
        var gradeId = Convert.ToInt64(await grade.ExecuteScalarAsync());

        await using var product = connection.CreateCommand();
        product.Transaction = transaction.GetDbTransaction();
        product.CommandText = """
            INSERT INTO catalog_item
                (company_id, kind, name, list_price, product_category_id,
                 inventory_tracking_mode, is_active, created_at, updated_at)
            SELECT @company, 'PRODUCT', 'Serialized Test Unit', 100, id,
                   'SERIALIZED_UNIT', TRUE, @created, @updated
            FROM product_category
            WHERE company_id = @company AND code = 'TRANSFER'
            RETURNING id
            """;
        product.Parameters.Add(new NpgsqlParameter("company", seed.CompanyId));
        product.Parameters.Add(new NpgsqlParameter("created", now));
        product.Parameters.Add(new NpgsqlParameter("updated", now));
        var productId = Convert.ToInt64(await product.ExecuteScalarAsync());

        await using var unit = connection.CreateCommand();
        unit.Transaction = transaction.GetDbTransaction();
        unit.CommandText = """
            INSERT INTO refurbished_unit
                (company_id, product_catalog_item_id, is_serialized_unit_product, current_shop_id,
                 asset_code, brand, model, condition_grade_id, functional_test_status, status,
                 acquisition_date, acquisition_cost, sale_price, created_at, updated_at, version)
            VALUES
                (@company, @product, TRUE, @shop, 'refurb-000001', 'Test Brand', 'Test Model',
                 @grade, 'PASSED', 'AVAILABLE', CURRENT_DATE, 50, 100, @created, @updated, 1)
            RETURNING id
            """;
        unit.Parameters.Add(new NpgsqlParameter("company", seed.CompanyId));
        unit.Parameters.Add(new NpgsqlParameter("product", productId));
        unit.Parameters.Add(new NpgsqlParameter("shop", seed.SourceShopId));
        unit.Parameters.Add(new NpgsqlParameter("grade", gradeId));
        unit.Parameters.Add(new NpgsqlParameter("created", now));
        unit.Parameters.Add(new NpgsqlParameter("updated", now));
        var unitId = Convert.ToInt64(await unit.ExecuteScalarAsync());
        await transaction.CommitAsync();
        return unitId;
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Stock Transfer Creation Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var source = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "SOURCE",
            Name = "Source Shop",
            IsActive = true
        };
        var destination = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "DEST",
            Name = "Destination Shop",
            IsActive = true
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
            Name = "Transfer Products",
            Code = "TRANSFER",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(source, destination, employee, category);
        await context.SaveChangesAsync();

        var firstProduct = QuantityProduct(company.Id, category.Id, "First Product");
        var secondProduct = QuantityProduct(company.Id, category.Id, "Second Product");
        var inactiveProduct = QuantityProduct(company.Id, category.Id, "Inactive Product");
        inactiveProduct.IsActive = false;
        var service = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "SERVICE",
            Name = "Repair Service",
            ListPrice = 20m,
            ServiceDescription = "Repair service",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.CatalogItems.AddRange(firstProduct, secondProduct, inactiveProduct, service);
        await context.SaveChangesAsync();

        return new Seed(
            company.Id,
            source.Id,
            destination.Id,
            employee.Id,
            firstProduct.Id,
            secondProduct.Id,
            inactiveProduct.Id,
            service.Id);
    }

    private static CatalogItemRecord QuantityProduct(long companyId, long categoryId, string name)
    {
        var now = DateTime.UtcNow;
        return new CatalogItemRecord
        {
            CompanyId = companyId,
            Kind = "PRODUCT",
            Name = name,
            ListPrice = 10m,
            ProductCategoryId = categoryId,
            InventoryTrackingMode = "QUANTITY",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private static async Task<string> TextAsync(PcHouseStoreDbContext context, string sql, long id)
    {
        var connection = context.Database.GetDbConnection();
        var closeConnection = connection.State != System.Data.ConnectionState.Open;
        if (closeConnection)
            await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.Add(new NpgsqlParameter("id", NpgsqlTypes.NpgsqlDbType.Bigint) { Value = id });
            return Convert.ToString(await command.ExecuteScalarAsync())!;
        }
        finally
        {
            if (closeConnection)
                await connection.CloseAsync();
        }
    }

    private static async Task<int> ScalarAsync(
        PcHouseStoreDbContext context, string sql, Guid? key = null)
    {
        var connection = context.Database.GetDbConnection();
        var closeConnection = connection.State != System.Data.ConnectionState.Open;
        if (closeConnection)
            await connection.OpenAsync();

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            if (key.HasValue)
                command.Parameters.Add(new NpgsqlParameter("key", NpgsqlTypes.NpgsqlDbType.Uuid)
                {
                    Value = key.Value
                });
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        finally
        {
            if (closeConnection)
                await connection.CloseAsync();
        }
    }

    private sealed record Seed(
        long CompanyId,
        long SourceShopId,
        long DestinationShopId,
        long EmployeeId,
        long FirstProductId,
        long SecondProductId,
        long InactiveProductId,
        long ServiceId);
}
