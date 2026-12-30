using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferDispatchPersistenceTests
{
    [PostgreSqlFact]
    public async Task DispatchAsync_WritesTransferOutMovementsAndReplaysIdempotently()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_dispatch_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 5);
            var transferId = await CreateTransferAsync(context, seed, 3);
            var repository = new StockTransferDispatchRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Dispatch Actor", "EMPLOYEE");
            var command = new DispatchStockTransferCommand(
                transferId, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

            var dispatched = await repository.DispatchAsync(command, seed.CompanyId, seed.SourceShopId, actor);
            var replay = await repository.DispatchAsync(command, seed.CompanyId, seed.SourceShopId, actor);

            Assert.Equal("IN_TRANSIT", dispatched.Status);
            Assert.Equal(actor.EmployeeId, dispatched.DispatchedByEmployeeId);
            Assert.Equal("Dispatch Actor", dispatched.EmployeeNameSnapshot);
            Assert.Single(dispatched.Lines);
            Assert.Equal(3, dispatched.Lines[0].QuantityDispatched);
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.SourceShopId), ("product", seed.ProductId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_OUT'",
                ("line", dispatched.Lines[0].Id)));
            Assert.Equal(-3, await ScalarAsync(context,
                "SELECT quantity_delta FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_OUT'",
                ("line", dispatched.Lines[0].Id)));
            Assert.Equal(dispatched.Id, replay.Id);
            Assert.Equal(dispatched.Status, replay.Status);
            Assert.Equal(dispatched.DispatchedByEmployeeId, replay.DispatchedByEmployeeId);
            Assert.Equal(dispatched.Lines, replay.Lines);
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE movement_kind = 'TRANSFER_OUT'"));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task DispatchAsync_MovesSerializedUnitToTransitAndReplaysIdempotently()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_serialized_dispatch_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 1);
            var productId = await CreateSerializedUnitAsync(context, seed);
            var transferId = await CreateSerializedTransferAsync(context, seed, productId);
            var repository = new StockTransferDispatchRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Serialized Dispatch Actor", "EMPLOYEE");
            var command = new DispatchStockTransferCommand(
                transferId, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

            var dispatched = await repository.DispatchAsync(command, seed.CompanyId, seed.SourceShopId, actor);
            var replay = await repository.DispatchAsync(command, seed.CompanyId, seed.SourceShopId, actor);

            Assert.Equal("IN_TRANSIT", dispatched.Status);
            Assert.Empty(dispatched.Lines);
            var unitLine = Assert.Single(dispatched.SerializedUnits!);
            Assert.Equal(productId, Convert.ToInt64(await ScalarAsync(context,
                "SELECT product_catalog_item_id FROM refurbished_unit WHERE id = @unit",
                ("unit", unitLine.RefurbishedUnitId))));
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM refurbished_unit WHERE id = @unit", ("unit", unitLine.RefurbishedUnitId)));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM refurbished_unit WHERE id = @unit AND current_shop_id IS NOT NULL",
                ("unit", unitLine.RefurbishedUnitId)));
            Assert.Equal("DISPATCHED", await TextAsync(context,
                "SELECT status FROM stock_transfer_unit_line WHERE id = @line", ("line", unitLine.Id)));
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @transfer", ("transfer", transferId)));
            Assert.Equal(dispatched.SerializedUnits, replay.SerializedUnits);
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task DispatchAsync_OnlyOneTransferCanDispatchTheSameSerializedUnitConcurrently()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_serialized_dispatch_race_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var setup = new PcHouseStoreDbContext(options);
            await setup.Database.MigrateAsync();
            var seed = await SeedAsync(setup, 1);
            var productId = await CreateSerializedUnitAsync(setup, seed);
            var firstTransferId = await CreateSerializedTransferAsync(setup, seed, productId);
            var secondTransferId = await CreateSerializedTransferAsync(setup, seed, productId);

            async Task<(bool Succeeded, string? ErrorCode)> Dispatch(long transferId)
            {
                await using var context = new PcHouseStoreDbContext(options);
                var repository = new StockTransferDispatchRepository(context, TimeProvider.System);
                try
                {
                    await repository.DispatchAsync(
                        new DispatchStockTransferCommand(
                            transferId, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                        seed.CompanyId, seed.SourceShopId,
                        new ValidatedEmployee(seed.EmployeeId, "Concurrent Dispatcher", "EMPLOYEE"));
                    return (true, null);
                }
                catch (StockTransferDispatchException exception)
                {
                    return (false, exception.Code);
                }
            }

            var outcomes = await Task.WhenAll(
                Dispatch(firstTransferId),
                Dispatch(secondTransferId));

            Assert.Single(outcomes.Where(outcome => outcome.Succeeded));
            Assert.Single(outcomes.Where(outcome => !outcome.Succeeded &&
                outcome.ErrorCode == "stock_transfer_unit_unavailable"));
            Assert.Equal("IN_TRANSIT", await TextAsync(setup,
                "SELECT status FROM refurbished_unit WHERE product_catalog_item_id = @product",
                ("product", productId)));
            Assert.Equal(1, await ScalarAsync(setup,
                "SELECT COUNT(*) FROM stock_transfer_unit_line l JOIN stock_transfer t ON t.id = l.transfer_id WHERE l.refurbished_unit_id = (SELECT id FROM refurbished_unit WHERE product_catalog_item_id = @product) AND t.status = 'IN_TRANSIT'",
                ("product", productId)));
            Assert.Equal(1, await ScalarAsync(setup,
                "SELECT COUNT(*) FROM stock_transfer_unit_line l JOIN stock_transfer t ON t.id = l.transfer_id WHERE l.refurbished_unit_id = (SELECT id FROM refurbished_unit WHERE product_catalog_item_id = @product) AND t.status = 'DRAFT'",
                ("product", productId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task DispatchAsync_RejectsInsufficientUnreservedStockWithoutAnyMovement()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_dispatch_short_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 2);
            var transferId = await CreateTransferAsync(context, seed, 3);
            var repository = new StockTransferDispatchRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Dispatch Actor", "EMPLOYEE");

            var exception = await Assert.ThrowsAsync<StockTransferDispatchException>(() =>
                repository.DispatchAsync(
                    new DispatchStockTransferCommand(
                        transferId, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                    seed.CompanyId, seed.SourceShopId, actor));

            Assert.Equal("stock_transfer_insufficient_stock", exception.Code);
            Assert.Equal("DRAFT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @id", ("id", transferId)));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE movement_kind = 'TRANSFER_OUT'"));
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.SourceShopId), ("product", seed.ProductId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task RegisterSerializedDiscrepancy_PersistsImmutableExpectedAndObservedSnapshotsAndReplays()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_serialized_discrepancy_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 1);
            var productId = await CreateSerializedUnitAsync(context, seed);
            var transferId = await CreateSerializedTransferAsync(context, seed, productId);
            var dispatched = await new StockTransferDispatchRepository(context, TimeProvider.System).DispatchAsync(
                new DispatchStockTransferCommand(transferId, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.SourceShopId, new ValidatedEmployee(seed.EmployeeId, "Dispatcher", "EMPLOYEE"));
            var unitLine = Assert.Single(dispatched.SerializedUnits!);
            var command = new RegisterStockTransferUnitDiscrepancyCommand(
                transferId, unitLine.Id, "IDENTITY_MISMATCH", "refurb-999999", null, null, "Test Brand", "Test Model",
                null, null, null, "Observed asset code differs", "Receiving inspection", ["photo-1"],
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());
            var repository = new StockTransferUnitDiscrepancyRepository(context, TimeProvider.System);

            var registered = await repository.RegisterAsync(command, seed.CompanyId, seed.DestinationShopId,
                new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE"));
            var replay = await repository.RegisterAsync(command, seed.CompanyId, seed.DestinationShopId,
                new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE"));

            Assert.Equal(registered.Id, replay.Id);
            Assert.Equal("OPEN", registered.Status);
            Assert.Contains("refurb-000001", registered.ExpectedIdentitySnapshot, StringComparison.Ordinal);
            Assert.Contains("refurb-999999", registered.ObservedIdentitySnapshot, StringComparison.Ordinal);
            Assert.Contains("Grade A", registered.ExpectedConditionSnapshot, StringComparison.Ordinal);
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM stock_transfer_unit_discrepancy WHERE id=@id", ("id", registered.Id)));
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_unit_discrepancy WHERE id=@id", ("id", registered.Id)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    private static async Task CreateSchemaAsync(string connectionString, string schema)
    {
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = $"CREATE SCHEMA \"{schema}\"";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropSchemaAsync(string connectionString, string schema)
    {
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context, int initialQuantity)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Stock Transfer Dispatch Test",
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

        var product = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "PRODUCT",
            Name = "Transfer Product",
            ListPrice = 10m,
            ProductCategoryId = category.Id,
            InventoryTrackingMode = "QUANTITY",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.CatalogItems.Add(product);
        await context.SaveChangesAsync();

        var inventory = new ShopInventoryRecord
        {
            CompanyId = company.Id,
            ShopId = source.Id,
            ProductCatalogItemId = product.Id,
            IsQuantityTrackedProduct = true,
            QuantityOnHand = 0,
            QuantityReserved = 0
        };
        context.ShopInventories.Add(inventory);
        await context.SaveChangesAsync();
        context.InventoryMovements.Add(new InventoryMovementRecord
        {
            CompanyId = company.Id,
            ShopId = source.Id,
            ProductCatalogItemId = product.Id,
            ShopInventoryId = inventory.Id,
            QuantityDelta = initialQuantity,
            MovementKind = "RECEIPT",
            EmployeeId = employee.Id,
            OccurredAt = now,
            Reason = "Initial stock for dispatch test"
        });
        inventory.QuantityOnHand = initialQuantity;
        await context.SaveChangesAsync();

        return new Seed(company.Id, source.Id, destination.Id, employee.Id, product.Id);
    }

    private static async Task<long> CreateSerializedUnitAsync(PcHouseStoreDbContext context, Seed seed)
    {
        var now = DateTime.UtcNow;
        await using var transaction = await context.Database.BeginTransactionAsync();
        var connection = context.Database.GetDbConnection();
        await using var grade = connection.CreateCommand();
        grade.Transaction = transaction.GetDbTransaction();
        grade.CommandText = """
            INSERT INTO refurbished_condition_grade (company_id, code, name, is_active)
            VALUES (@company, 'A', 'Grade A', TRUE)
            RETURNING id
            """;
        Add(grade, "company", NpgsqlDbType.Bigint, seed.CompanyId);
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
        Add(product, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(product, "created", NpgsqlDbType.TimestampTz, now);
        Add(product, "updated", NpgsqlDbType.TimestampTz, now);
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
        Add(unit, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(unit, "product", NpgsqlDbType.Bigint, productId);
        Add(unit, "shop", NpgsqlDbType.Bigint, seed.SourceShopId);
        Add(unit, "grade", NpgsqlDbType.Bigint, gradeId);
        Add(unit, "created", NpgsqlDbType.TimestampTz, now);
        Add(unit, "updated", NpgsqlDbType.TimestampTz, now);
        _ = await unit.ExecuteScalarAsync();
        await transaction.CommitAsync();
        return productId;
    }

    private static async Task<long> CreateSerializedTransferAsync(
        PcHouseStoreDbContext context, Seed seed, long productId)
    {
        var unitId = Convert.ToInt64(await ScalarAsync(context,
            "SELECT id FROM refurbished_unit WHERE company_id = @company AND product_catalog_item_id = @product",
            ("company", seed.CompanyId), ("product", productId)));
        var repository = new StockTransferCreationRepository(context, TimeProvider.System);
        var created = await repository.CreateAsync(
            new CreateStockTransferCommand(
                seed.DestinationShopId,
                null,
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid(),
                SerializedUnits: [new StockTransferSerializedUnitSelection(unitId)]),
            seed.CompanyId,
            seed.SourceShopId,
            new ValidatedEmployee(seed.EmployeeId, "Transfer Creator", "EMPLOYEE"));
        return created.Id;
    }

    private static async Task<long> CreateTransferAsync(PcHouseStoreDbContext context, Seed seed, int quantity)
    {
        var connection = context.Database.GetDbConnection();
        await using var transaction = await context.Database.BeginTransactionAsync();
        await using var header = connection.CreateCommand();
        header.Transaction = transaction.GetDbTransaction();
        header.CommandText = """
            INSERT INTO stock_transfer
                (company_id, source_shop_id, destination_shop_id, status, created_by_employee_id, created_at)
            VALUES (@company, @source, @destination, 'DRAFT', @employee, @created)
            RETURNING id
            """;
        Add(header, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(header, "source", NpgsqlDbType.Bigint, seed.SourceShopId);
        Add(header, "destination", NpgsqlDbType.Bigint, seed.DestinationShopId);
        Add(header, "employee", NpgsqlDbType.Bigint, seed.EmployeeId);
        Add(header, "created", NpgsqlDbType.TimestampTz, DateTime.UtcNow);
        var transferId = Convert.ToInt64(await header.ExecuteScalarAsync());

        await using var line = connection.CreateCommand();
        line.Transaction = transaction.GetDbTransaction();
        line.CommandText = """
            INSERT INTO stock_transfer_line
                (transfer_id, company_id, source_shop_id, destination_shop_id,
                 product_catalog_item_id, is_quantity_tracked_product, quantity_requested)
            VALUES (@transfer, @company, @source, @destination, @product, TRUE, @quantity)
            """;
        Add(line, "transfer", NpgsqlDbType.Bigint, transferId);
        Add(line, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(line, "source", NpgsqlDbType.Bigint, seed.SourceShopId);
        Add(line, "destination", NpgsqlDbType.Bigint, seed.DestinationShopId);
        Add(line, "product", NpgsqlDbType.Bigint, seed.ProductId);
        Add(line, "quantity", NpgsqlDbType.Integer, quantity);
        await line.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return transferId;
    }

    private static async Task<int> ScalarAsync(
        PcHouseStoreDbContext context, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
                command.Parameters.Add(new NpgsqlParameter(name, value));
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        finally
        {
            if (close) await connection.CloseAsync();
        }
    }

    private static async Task<string> TextAsync(
        PcHouseStoreDbContext context, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
                command.Parameters.Add(new NpgsqlParameter(name, value));
            return (string)(await command.ExecuteScalarAsync())!;
        }
        finally
        {
            if (close) await connection.CloseAsync();
        }
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record Seed(
        long CompanyId, long SourceShopId, long DestinationShopId, long EmployeeId, long ProductId);
}
