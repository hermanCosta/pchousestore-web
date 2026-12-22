using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferDiscrepancyPersistenceTests
{
    [PostgreSqlFact]
    public async Task RegisterAsync_PersistsDiscrepancyReplaysIdempotentlyAndDoesNotChangeStock()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_discrepancy_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context, 5);
            var transferId = await CreateAndDispatchAsync(context, seed, 3);
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", transferId));
            var repository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Discrepancy Reporter", "EMPLOYEE");
            var command = new RegisterStockTransferDiscrepancyCommand(
                transferId, lineId, "SHORT", 3, 2, "One unit was not present",
                "Counted at destination", ["photo:receipt-1"],
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

            var sourceQuantityBefore = await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.SourceShopId), ("product", seed.ProductId));
            var movementCountBefore = await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line",
                ("line", lineId));

            var registered = await repository.RegisterAsync(
                command, seed.CompanyId, seed.DestinationShopId, actor);
            var replay = await repository.RegisterAsync(
                command, seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal(transferId, registered.StockTransferId);
            Assert.Equal(lineId, registered.StockTransferLineId);
            Assert.Equal("SHORT", registered.DiscrepancyType);
            Assert.Equal(3, registered.ExpectedQuantity);
            Assert.Equal(2, registered.ObservedQuantity);
            Assert.Equal("OPEN", registered.Status);
            Assert.Equal(seed.EmployeeId, registered.EmployeeId);
            Assert.Equal("Discrepancy Reporter", registered.EmployeeNameSnapshot);
            Assert.Equal(["photo:receipt-1"], registered.Evidence);
            Assert.Equal(registered.Id, replay.Id);
            Assert.Equal(registered.ReportedAtUtc, replay.ReportedAtUtc);

            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM stock_transfer_discrepancy WHERE transfer_id = @transfer",
                ("transfer", transferId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM idempotency_record WHERE shop_id = @shop AND operation_code = 'STOCK_TRANSFER_DISCREPANCY_REGISTER'",
                ("shop", seed.DestinationShopId)));
            Assert.Equal(sourceQuantityBefore, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.SourceShopId), ("product", seed.ProductId)));
            Assert.Equal(movementCountBefore, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line",
                ("line", lineId)));
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @transfer", ("transfer", transferId)));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.DestinationShopId), ("product", seed.ProductId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task RegisterAsync_RejectsDraftTransferWithoutPersistingDiscrepancyOrIdempotency()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_discrepancy_draft_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context, 5);
            var created = await new StockTransferCreationRepository(context, TimeProvider.System).CreateAsync(
                new CreateStockTransferCommand(seed.DestinationShopId,
                    [new StockTransferLineSelection(seed.ProductId, 2)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.SourceShopId,
                new ValidatedEmployee(seed.EmployeeId, "Creator", "EMPLOYEE"));
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", created.Id));
            var exception = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() =>
                new StockTransferDiscrepancyRepository(context, TimeProvider.System).RegisterAsync(
                    Command(created.Id, lineId), seed.CompanyId, seed.DestinationShopId,
                    new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE")));

            Assert.Equal("stock_transfer_discrepancy_conflict", exception.Code);
            Assert.Equal(409, exception.StatusCode);
            Assert.Equal("DRAFT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @transfer", ("transfer", created.Id)));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM stock_transfer_discrepancy WHERE transfer_id = @transfer",
                ("transfer", created.Id)));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM idempotency_record WHERE operation_code = 'STOCK_TRANSFER_DISCREPANCY_REGISTER'"));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task RegisterAsync_RejectsReusingIdempotencyKeyWithDifferentPayload()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_discrepancy_idempotency_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context, 5);
            var transferId = await CreateAndDispatchAsync(context, seed, 3);
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", transferId));
            var repository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE");
            var key = Guid.NewGuid();
            var original = Command(transferId, lineId) with { IdempotencyKey = key };
            var conflicting = original with { Reason = "A different physical count explanation" };

            var registered = await repository.RegisterAsync(
                original, seed.CompanyId, seed.DestinationShopId, actor);
            var exception = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() =>
                repository.RegisterAsync(conflicting, seed.CompanyId, seed.DestinationShopId, actor));

            Assert.Equal("idempotency_key_reused", exception.Code);
            Assert.Equal(409, exception.StatusCode);
            Assert.Equal(registered.Id, await ScalarAsync(context,
                "SELECT id FROM stock_transfer_discrepancy WHERE transfer_id = @transfer",
                ("transfer", transferId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM stock_transfer_discrepancy WHERE transfer_id = @transfer",
                ("transfer", transferId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM idempotency_record WHERE shop_id = @shop AND operation_code = 'STOCK_TRANSFER_DISCREPANCY_REGISTER'",
                ("shop", seed.DestinationShopId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task RegisterAsync_RejectsWrongDestinationAndLineFromAnotherTransfer()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_discrepancy_scope_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context, 6);
            var firstTransferId = await CreateAndDispatchAsync(context, seed, 2);
            var secondTransferId = await CreateAndDispatchAsync(context, seed, 1);
            var firstLineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", firstTransferId));
            var repository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE");

            var wrongShop = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() =>
                repository.RegisterAsync(
                    Command(firstTransferId, firstLineId), seed.CompanyId, seed.SourceShopId, actor));
            Assert.Equal("stock_transfer_not_found", wrongShop.Code);

            var wrongLine = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() =>
                repository.RegisterAsync(
                    Command(secondTransferId, firstLineId), seed.CompanyId, seed.DestinationShopId, actor));
            Assert.Equal("stock_transfer_line_not_found", wrongLine.Code);

            Assert.Equal(0, await ScalarAsync(context, "SELECT COUNT(*) FROM stock_transfer_discrepancy"));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM idempotency_record WHERE operation_code = 'STOCK_TRANSFER_DISCREPANCY_REGISTER'"));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task Persistence_RejectsChangesToOriginalDiscrepancyEvidence()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_discrepancy_immutable_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 5);
            var transferId = await CreateAndDispatchAsync(context, seed, 3);
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", transferId));
            var repository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var registered = await repository.RegisterAsync(
                Command(transferId, lineId), seed.CompanyId, seed.DestinationShopId,
                new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE"));

            await context.Database.OpenConnectionAsync();
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = "UPDATE stock_transfer_discrepancy SET reason = 'Edited after registration' WHERE id = @id";
            command.Parameters.Add(new NpgsqlParameter("id", registered.Id));
            var exception = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

            Assert.Equal("55000", exception.SqlState);
            Assert.Equal("Short quantity", await TextAsync(context,
                "SELECT reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", registered.Id)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task Persistence_AllowsResolutionWithoutChangingOriginalEvidence()
    {
        var scenario = await CreateDiscrepancyScenarioAsync("allowed_resolution");
        try
        {
            var context = scenario.Context;
            var affected = await ExecuteAsync(context, """
                UPDATE stock_transfer_discrepancy
                SET status = 'RESOLVED_BY_RECEIPT',
                    resolved_at = NOW(),
                    resolved_by_employee_id = @employee,
                    resolution_reason = 'Verified physical receipt'
                WHERE id = @id
                """, ("employee", scenario.EmployeeId), ("id", scenario.DiscrepancyId));

            Assert.Equal(1, affected);
            Assert.Equal("RESOLVED_BY_RECEIPT", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
            Assert.Equal("Short quantity", await TextAsync(context,
                "SELECT reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
            Assert.Equal("SHORT", await TextAsync(context,
                "SELECT discrepancy_type FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT expected_quantity FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT observed_quantity FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
        }
        finally
        {
            await DropSchemaAsync(scenario.ConnectionString, scenario.Schema);
        }
    }

    [PostgreSqlFact]
    public async Task ResolveAsync_ResolvesAdministrativelyWithAuditAndIdempotentReplayWithoutStockMovement()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_discrepancy_admin_resolution_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context, 5);
            var transferId = await CreateAndDispatchAsync(context, seed, 3);
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", transferId));
            var discrepancy = await new StockTransferDiscrepancyRepository(context, TimeProvider.System).RegisterAsync(
                Command(transferId, lineId), seed.CompanyId, seed.DestinationShopId,
                new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE"));
            var repository = new StockTransferDiscrepancyResolutionRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Manager Actor", "MANAGER");
            var command = new ResolveStockTransferDiscrepancyCommand(
                transferId, discrepancy.Id, "Verified through administrative investigation",
                new EmployeeCredentialChallenge("manager", "secret"), Guid.NewGuid());

            var movementsBefore = await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line", ("line", lineId));
            var resolved = await repository.ResolveAsync(
                command, seed.CompanyId, seed.DestinationShopId, actor);
            var replay = await repository.ResolveAsync(
                command, seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("RESOLVED_ADMINISTRATIVELY", resolved.Status);
            Assert.Equal("Verified through administrative investigation", resolved.ResolutionReason);
            Assert.Equal(seed.EmployeeId, resolved.ResolvedByEmployeeId);
            Assert.Equal("Manager Actor", resolved.EmployeeNameSnapshot);
            Assert.Equal(resolved.Id, replay.Id);
            Assert.Equal(resolved.ResolvedAtUtc, replay.ResolvedAtUtc);
            Assert.Equal("RESOLVED_ADMINISTRATIVELY", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("Verified through administrative investigation", await TextAsync(context,
                "SELECT resolution_reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal(seed.EmployeeId, await ScalarAsync(context,
                "SELECT resolved_by_employee_id FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("Short quantity", await TextAsync(context,
                "SELECT reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @transfer", ("transfer", transferId)));
            Assert.Equal(movementsBefore, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line", ("line", lineId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM idempotency_record WHERE shop_id = @shop AND operation_code = 'STOCK_TRANSFER_DISCREPANCY_RESOLVE'",
                ("shop", seed.DestinationShopId)));

            var alreadyResolved = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() =>
                repository.ResolveAsync(
                    command with { IdempotencyKey = Guid.NewGuid() },
                    seed.CompanyId, seed.DestinationShopId, actor));
            Assert.Equal("stock_transfer_discrepancy_conflict", alreadyResolved.Code);
            Assert.Equal(409, alreadyResolved.StatusCode);
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task Persistence_RejectsDeletingDiscrepancyAuditRecord()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_discrepancy_delete_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 5);
            var transferId = await CreateAndDispatchAsync(context, seed, 3);
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", transferId));
            var repository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var registered = await repository.RegisterAsync(
                Command(transferId, lineId), seed.CompanyId, seed.DestinationShopId,
                new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE"));

            await context.Database.OpenConnectionAsync();
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = "DELETE FROM stock_transfer_discrepancy WHERE id = @id";
            command.Parameters.Add(new NpgsqlParameter("id", registered.Id));
            var exception = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

            Assert.Equal("55000", exception.SqlState);
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM stock_transfer_discrepancy WHERE id = @id", ("id", registered.Id)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task Persistence_RejectsResolutionWithoutTimestamp()
    {
        var scenario = await CreateDiscrepancyScenarioAsync("missing_timestamp");
        await using var context = scenario.Context;
        try
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(context, """
                    UPDATE stock_transfer_discrepancy
                    SET status = 'RESOLVED_BY_RECEIPT',
                        resolved_by_employee_id = @employee,
                        resolution_reason = 'Physical receipt reconciled the discrepancy'
                    WHERE id = @id
                    """, ("employee", scenario.EmployeeId), ("id", scenario.DiscrepancyId)));

            Assert.Equal("23514", exception.SqlState);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
        }
        finally { await DropSchemaAsync(scenario.ConnectionString, scenario.Schema); }
    }

    [PostgreSqlFact]
    public async Task Persistence_RejectsResolutionWithoutEmployeeAttribution()
    {
        var scenario = await CreateDiscrepancyScenarioAsync("missing_employee");
        await using var context = scenario.Context;
        try
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(context, """
                    UPDATE stock_transfer_discrepancy
                    SET status = 'RESOLVED_BY_RECEIPT',
                        resolved_at = now(),
                        resolution_reason = 'Physical receipt reconciled the discrepancy'
                    WHERE id = @id
                    """, ("id", scenario.DiscrepancyId)));

            Assert.Equal("23514", exception.SqlState);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
        }
        finally { await DropSchemaAsync(scenario.ConnectionString, scenario.Schema); }
    }

    [PostgreSqlFact]
    public async Task Persistence_RejectsBlankResolutionReason()
    {
        var scenario = await CreateDiscrepancyScenarioAsync("blank_reason");
        await using var context = scenario.Context;
        try
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(context, """
                    UPDATE stock_transfer_discrepancy
                    SET status = 'RESOLVED_BY_RECEIPT',
                        resolved_at = now(),
                        resolved_by_employee_id = @employee,
                        resolution_reason = '   '
                    WHERE id = @id
                    """, ("employee", scenario.EmployeeId), ("id", scenario.DiscrepancyId)));

            Assert.Equal("23514", exception.SqlState);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
        }
        finally { await DropSchemaAsync(scenario.ConnectionString, scenario.Schema); }
    }

    [PostgreSqlFact]
    public async Task Persistence_RejectsCorrectiveTransferResolutionWithoutTransferReference()
    {
        var scenario = await CreateDiscrepancyScenarioAsync("missing_corrective_transfer");
        await using var context = scenario.Context;
        try
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(context, """
                    UPDATE stock_transfer_discrepancy
                    SET status = 'RESOLVED_BY_CORRECTIVE_TRANSFER',
                        resolved_at = now(),
                        resolved_by_employee_id = @employee,
                        resolution_reason = 'Corrective transfer completed'
                    WHERE id = @id
                    """, ("employee", scenario.EmployeeId), ("id", scenario.DiscrepancyId)));

            Assert.Equal("23514", exception.SqlState);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
        }
        finally { await DropSchemaAsync(scenario.ConnectionString, scenario.Schema); }
    }

    [PostgreSqlFact]
    public async Task Persistence_RejectsReceiptResolutionWithCorrectiveTransferReference()
    {
        var scenario = await CreateDiscrepancyScenarioAsync("receipt_with_transfer_reference");
        await using var context = scenario.Context;
        try
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(context, """
                    UPDATE stock_transfer_discrepancy
                    SET status = 'RESOLVED_BY_RECEIPT',
                        resolved_at = now(),
                        resolved_by_employee_id = @employee,
                        resolution_reason = 'Physical receipt reconciled the discrepancy',
                        resolution_transfer_id = (
                            SELECT transfer_id FROM stock_transfer_discrepancy WHERE id = @id)
                    WHERE id = @id
                    """, ("employee", scenario.EmployeeId), ("id", scenario.DiscrepancyId)));

            Assert.Equal("23514", exception.SqlState);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", scenario.DiscrepancyId)));
        }
        finally { await DropSchemaAsync(scenario.ConnectionString, scenario.Schema); }
    }

    [PostgreSqlFact]
    public async Task Migration_DoesNotAllowRemovingDiscrepancyPersistenceWhenAuditRecordsExist()
    {
        var scenario = await CreateDiscrepancyScenarioAsync("rollback_with_records");
        await using var context = scenario.Context;
        try
        {
            var appliedMigrations = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
            var discrepancyMigrationIndex = Array.FindIndex(appliedMigrations,
                migration => migration.EndsWith("AddStockTransferDiscrepancyPersistence", StringComparison.Ordinal));
            Assert.True(discrepancyMigrationIndex > 0);

            var previousMigration = appliedMigrations[discrepancyMigrationIndex - 1];
            var migrator = context.GetService<IMigrator>();
            var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
                migrator.MigrateAsync(previousMigration));

            Assert.Contains(
                "Cannot remove stock transfer discrepancy persistence while audit records exist.",
                exception.ToString(),
                StringComparison.Ordinal);
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM stock_transfer_discrepancy WHERE id = @id",
                ("id", scenario.DiscrepancyId)));
            Assert.Contains(
                await context.Database.GetAppliedMigrationsAsync(),
                migration => migration.EndsWith(
                    "AddStockTransferDiscrepancyPersistence", StringComparison.Ordinal));
        }
        finally
        {
            await DropSchemaAsync(scenario.ConnectionString, scenario.Schema);
        }
    }

    private static RegisterStockTransferDiscrepancyCommand Command(long transferId, long lineId) =>
        new(transferId, lineId, "SHORT", 2, 1, "Short quantity", null, [],
            new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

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
            Name = "Stock Transfer Discrepancy Test",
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
            Reason = "Initial discrepancy test stock"
        });
        inventory.QuantityOnHand = initialQuantity;
        await context.SaveChangesAsync();
        return new Seed(company.Id, source.Id, destination.Id, employee.Id, product.Id);
    }

    private static async Task<long> CreateAndDispatchAsync(PcHouseStoreDbContext context, Seed seed, int quantity)
    {
        var creation = new StockTransferCreationRepository(context, TimeProvider.System);
        var created = await creation.CreateAsync(
            new CreateStockTransferCommand(seed.DestinationShopId,
                [new StockTransferLineSelection(seed.ProductId, quantity)],
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
            seed.CompanyId, seed.SourceShopId,
            new ValidatedEmployee(seed.EmployeeId, "Creator", "EMPLOYEE"));
        var dispatch = new StockTransferDispatchRepository(context, TimeProvider.System);
        await dispatch.DispatchAsync(
            new DispatchStockTransferCommand(created.Id,
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
            seed.CompanyId, seed.SourceShopId,
            new ValidatedEmployee(seed.EmployeeId, "Dispatcher", "EMPLOYEE"));
        return created.Id;
    }

    private static async Task<int> ScalarAsync(
        PcHouseStoreDbContext context, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != System.Data.ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
                command.Parameters.Add(new NpgsqlParameter(name, value));
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    private static async Task<string> TextAsync(
        PcHouseStoreDbContext context, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != System.Data.ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
                command.Parameters.Add(new NpgsqlParameter(name, value));
            return (string)(await command.ExecuteScalarAsync())!;
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    private static async Task<DiscrepancyScenario> CreateDiscrepancyScenarioAsync(string suffix)
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_discrepancy_resolution_{suffix}_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 5);
            var transferId = await CreateAndDispatchAsync(context, seed, 3);
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", transferId));
            var registered = await new StockTransferDiscrepancyRepository(context, TimeProvider.System).RegisterAsync(
                Command(transferId, lineId), seed.CompanyId, seed.DestinationShopId,
                new ValidatedEmployee(seed.EmployeeId, "Reporter", "EMPLOYEE"));
            return new DiscrepancyScenario(baseConnectionString, schema, context, seed.EmployeeId, registered.Id);
        }
        catch
        {
            await DropSchemaAsync(baseConnectionString, schema);
            throw;
        }
    }

    private static async Task<int> ExecuteAsync(
        PcHouseStoreDbContext context, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != System.Data.ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
                command.Parameters.Add(new NpgsqlParameter(name, value));
            return await command.ExecuteNonQueryAsync();
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    private sealed record DiscrepancyScenario(
        string ConnectionString, string Schema, PcHouseStoreDbContext Context, long EmployeeId, long DiscrepancyId);

    private sealed record Seed(long CompanyId, long SourceShopId, long DestinationShopId, long EmployeeId, long ProductId);
}
