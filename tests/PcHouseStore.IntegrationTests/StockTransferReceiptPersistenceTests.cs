using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferReceiptPersistenceTests
{
    [PostgreSqlFact]
    public async Task ReceiveAsync_SupportsPartialAndFullReceiptAndReplaysWithoutDuplicateMovements()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_receipt_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 5);
            var transferId = await CreateAndDispatchAsync(context, seed, 3);
            var repository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Receipt Actor", "EMPLOYEE");
            var lineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", transferId));

            var partialCommand = new ReceiveStockTransferCommand(
                transferId, [new StockTransferReceiptLineSelection(lineId, 2)],
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());
            var partial = await repository.ReceiveAsync(
                partialCommand, seed.CompanyId, seed.DestinationShopId, actor);
            var replay = await repository.ReceiveAsync(
                partialCommand, seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("PARTIALLY_RECEIVED", partial.Status);
            Assert.Equal(2, partial.Lines.Single().QuantityReceived);
            Assert.Equal(2, partial.Lines.Single().QuantityReceivedTotal);
            Assert.Equal(1, partial.Lines.Single().QuantityOutstanding);
            Assert.Equal(partial.Status, replay.Status);
            Assert.Equal(partial.Lines, replay.Lines);
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.DestinationShopId), ("product", seed.ProductId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_IN'",
                ("line", lineId)));

            var final = await repository.ReceiveAsync(
                new ReceiveStockTransferCommand(
                    transferId, [new StockTransferReceiptLineSelection(lineId, 1)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("RECEIVED", final.Status);
            Assert.Equal(1, final.Lines.Single().QuantityReceived);
            Assert.Equal(3, final.Lines.Single().QuantityReceivedTotal);
            Assert.Equal(0, final.Lines.Single().QuantityOutstanding);
            Assert.Equal(3, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.DestinationShopId), ("product", seed.ProductId)));
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_IN'",
                ("line", lineId)));
            Assert.Equal(3, await ScalarAsync(context,
                "SELECT COALESCE(SUM(quantity_delta), 0) FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_IN'",
                ("line", lineId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task ReceiveAsync_ReceivesSerializedUnitAndQuarantinesConditionDiscrepancy()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_serialized_receipt_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 1);
            var transfer = await CreateAndDispatchSerializedAsync(context, seed);
            var repository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Serialized Receiver", "EMPLOYEE");

            var mismatch = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
                repository.ReceiveAsync(
                    new ReceiveStockTransferCommand(transfer.TransferId, null,
                        new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid(), null,
                        [new StockTransferSerializedReceiptLineSelection(transfer.LineId, "wrong-asset-code", "AVAILABLE")]),
                    seed.CompanyId, seed.DestinationShopId, actor));
            Assert.Equal("stock_transfer_unit_identity_mismatch", mismatch.Code);
            Assert.Equal("DISPATCHED", await TextAsync(context,
                "SELECT status FROM stock_transfer_unit_line WHERE id = @line", ("line", transfer.LineId)));

            await context.Database.OpenConnectionAsync();
            await using (var discrepancy = context.Database.GetDbConnection().CreateCommand())
            {
                discrepancy.CommandText = """
                    INSERT INTO stock_transfer_unit_discrepancy
                        (transfer_id, stock_transfer_unit_line_id, company_id, discrepancy_type,
                         expected_identity_snapshot, observed_identity_snapshot,
                         expected_condition_snapshot, observed_condition_snapshot,
                         reason, reported_by_employee_id, reported_at)
                    VALUES (@transfer, @line, @company, 'CONDITION',
                            '{"assetCode":"refurb-000001"}'::jsonb, '{"assetCode":"refurb-000001"}'::jsonb,
                            '{"condition":"AVAILABLE"}'::jsonb, '{"condition":"DAMAGED"}'::jsonb,
                            'Damage observed on arrival', @employee, now())
                    """;
                discrepancy.Parameters.Add(new NpgsqlParameter("transfer", transfer.TransferId));
                discrepancy.Parameters.Add(new NpgsqlParameter("line", transfer.LineId));
                discrepancy.Parameters.Add(new NpgsqlParameter("company", seed.CompanyId));
                discrepancy.Parameters.Add(new NpgsqlParameter("employee", seed.EmployeeId));
                await discrepancy.ExecuteNonQueryAsync();
            }
            await context.Database.CloseConnectionAsync();

            var received = await repository.ReceiveAsync(
                new ReceiveStockTransferCommand(transfer.TransferId, null,
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid(), null,
                    [new StockTransferSerializedReceiptLineSelection(transfer.LineId, "refurb-000001", "AVAILABLE")]),
                seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("RECEIVED", received.Status);
            Assert.Equal("QUARANTINED", Assert.Single(received.SerializedLines!).ReceivedCondition);
            Assert.Equal("QUARANTINED", await TextAsync(context,
                "SELECT status FROM refurbished_unit WHERE id = @unit", ("unit", transfer.UnitId)));
            Assert.Equal(seed.DestinationShopId, await ScalarAsync(context,
                "SELECT current_shop_id FROM refurbished_unit WHERE id = @unit", ("unit", transfer.UnitId)));
            Assert.Equal("RECEIVED", await TextAsync(context,
                "SELECT status FROM stock_transfer_unit_line WHERE id = @line", ("line", transfer.LineId)));
            Assert.Equal(seed.EmployeeId, await ScalarAsync(context,
                "SELECT received_by_employee_id FROM stock_transfer_unit_line WHERE id = @line", ("line", transfer.LineId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task ReceiveAsync_OnlyOneConcurrentReceiptCanAcceptTheSameSerializedUnit()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_serialized_receipt_race_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var setup = new PcHouseStoreDbContext(options);
            await setup.Database.MigrateAsync();
            var seed = await SeedAsync(setup, 1);
            var transfer = await CreateAndDispatchSerializedAsync(setup, seed);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Concurrent Receiver", "EMPLOYEE");

            async Task<(bool Succeeded, string? ErrorCode)> Receive()
            {
                await using var context = new PcHouseStoreDbContext(options);
                var repository = new StockTransferReceiptRepository(context, TimeProvider.System);
                try
                {
                    await repository.ReceiveAsync(
                        new ReceiveStockTransferCommand(
                            transfer.TransferId, null,
                            new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid(), null,
                            [new StockTransferSerializedReceiptLineSelection(
                                transfer.LineId, "refurb-000001", "AVAILABLE")]),
                        seed.CompanyId, seed.DestinationShopId, actor);
                    return (true, null);
                }
                catch (StockTransferReceiptException exception)
                {
                    return (false, exception.Code);
                }
            }

            var outcomes = await Task.WhenAll(Receive(), Receive());

            Assert.Single(outcomes.Where(outcome => outcome.Succeeded));
            Assert.Single(outcomes.Where(outcome => !outcome.Succeeded &&
                outcome.ErrorCode == "stock_transfer_receipt_conflict"));
            Assert.Equal("AVAILABLE", await TextAsync(setup,
                "SELECT status FROM refurbished_unit WHERE id = @unit", ("unit", transfer.UnitId)));
            Assert.Equal(seed.DestinationShopId, await ScalarAsync(setup,
                "SELECT current_shop_id FROM refurbished_unit WHERE id = @unit", ("unit", transfer.UnitId)));
            Assert.Equal("RECEIVED", await TextAsync(setup,
                "SELECT status FROM stock_transfer_unit_line WHERE id = @line", ("line", transfer.LineId)));
            Assert.Equal(1, await ScalarAsync(setup,
                "SELECT COUNT(*) FROM stock_transfer WHERE id = @transfer AND status = 'RECEIVED'",
                ("transfer", transfer.TransferId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task ReceiveAsync_IdentityMismatchIsRecordedAndBlocksAcceptanceUntilResolved()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_serialized_identity_discrepancy_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 1);
            var transfer = await CreateAndDispatchSerializedAsync(context, seed);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Identity Inspector", "EMPLOYEE");
            var discrepancyRepository = new StockTransferUnitDiscrepancyRepository(context, TimeProvider.System);

            var discrepancy = await discrepancyRepository.RegisterAsync(
                new RegisterStockTransferUnitDiscrepancyCommand(
                    transfer.TransferId, transfer.LineId, "IDENTITY_MISMATCH",
                    "observed-asset-999", null, null, null, null, null, null, null,
                    "Physical asset code does not match the transfer record.",
                    "Receipt blocked pending identity verification.", ["photo:identity-mismatch"],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("OPEN", discrepancy.Status);
            Assert.Contains("refurb-000001", discrepancy.ExpectedIdentitySnapshot, StringComparison.Ordinal);
            Assert.Contains("observed-asset-999", discrepancy.ObservedIdentitySnapshot, StringComparison.Ordinal);

            var blocked = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
                new StockTransferReceiptRepository(context, TimeProvider.System).ReceiveAsync(
                    new ReceiveStockTransferCommand(
                        transfer.TransferId, null,
                        new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid(), null,
                        [new StockTransferSerializedReceiptLineSelection(
                            transfer.LineId, "refurb-000001", "AVAILABLE")]),
                    seed.CompanyId, seed.DestinationShopId, actor));

            Assert.Equal("stock_transfer_unit_identity_mismatch", blocked.Code);
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM refurbished_unit WHERE id = @unit", ("unit", transfer.UnitId)));
            Assert.Null(await NullableTextAsync(context,
                "SELECT current_shop_id::text FROM refurbished_unit WHERE id = @unit", ("unit", transfer.UnitId)));
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_unit_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @transfer", ("transfer", transfer.TransferId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task ReceiveAsync_RejectsReusingIdempotencyKeyWithDifferentPayload()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_receipt_idempotency_{Guid.NewGuid():N}";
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
            var repository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Receipt Actor", "EMPLOYEE");
            var key = Guid.NewGuid();
            var original = new ReceiveStockTransferCommand(
                transferId, [new StockTransferReceiptLineSelection(lineId, 1)],
                new EmployeeCredentialChallenge("employee", "secret"), key);
            var conflicting = original with
            {
                Lines = [new StockTransferReceiptLineSelection(lineId, 2)]
            };

            var received = await repository.ReceiveAsync(
                original, seed.CompanyId, seed.DestinationShopId, actor);
            var exception = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
                repository.ReceiveAsync(conflicting, seed.CompanyId, seed.DestinationShopId, actor));

            Assert.Equal("idempotency_key_reused", exception.Code);
            Assert.Equal(409, exception.StatusCode);
            Assert.Equal("PARTIALLY_RECEIVED", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @transfer", ("transfer", transferId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT quantity_received FROM stock_transfer_line WHERE id = @line", ("line", lineId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_IN'",
                ("line", lineId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM idempotency_record WHERE shop_id = @shop AND operation_code = 'STOCK_TRANSFER_RECEIVE'",
                ("shop", seed.DestinationShopId)));
            Assert.Equal(1, received.Lines.Single().QuantityReceivedTotal);
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task ReceiveAsync_RejectsOverReceiptAndWrongDestinationWithoutInventoryMovement()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_receipt_invalid_{Guid.NewGuid():N}";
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
            var repository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Receipt Actor", "EMPLOYEE");

            var overReceipt = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
                repository.ReceiveAsync(
                    new ReceiveStockTransferCommand(
                        transferId, [new StockTransferReceiptLineSelection(lineId, 4)],
                        new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                    seed.CompanyId, seed.DestinationShopId, actor));
            Assert.Equal("stock_transfer_receipt_quantity_exceeded", overReceipt.Code);

            var wrongShop = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
                repository.ReceiveAsync(
                    new ReceiveStockTransferCommand(
                        transferId, [new StockTransferReceiptLineSelection(lineId, 1)],
                        new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                    seed.CompanyId, seed.SourceShopId, actor));
            Assert.Equal("stock_transfer_not_found", wrongShop.Code);
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @transfer", ("transfer", transferId)));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE movement_kind = 'TRANSFER_IN'"));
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
    public async Task ReceiveAsync_DoesNotAutomaticallyResolveOpenDiscrepancy()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_receipt_discrepancy_{Guid.NewGuid():N}";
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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Receipt Actor", "EMPLOYEE");
            var discrepancyRepository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var discrepancy = await discrepancyRepository.RegisterAsync(
                new RegisterStockTransferDiscrepancyCommand(
                    transferId, lineId, "SHORT", 3, 2, "One unit was not present",
                    "Initial count", ["photo:initial-count"],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            var receiptRepository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var receipt = await receiptRepository.ReceiveAsync(
                new ReceiveStockTransferCommand(
                    transferId, [new StockTransferReceiptLineSelection(lineId, 1)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("PARTIALLY_RECEIVED", receipt.Status);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("One unit was not present", await TextAsync(context,
                "SELECT reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("[\"photo:initial-count\"]", await TextAsync(context,
                "SELECT evidence::text FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task ReceiveAsync_DoesNotResolveDiscrepancyWhenTransferIsFullyReceived()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_receipt_full_discrepancy_{Guid.NewGuid():N}";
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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Receipt Actor", "EMPLOYEE");
            var discrepancyRepository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var discrepancy = await discrepancyRepository.RegisterAsync(
                new RegisterStockTransferDiscrepancyCommand(
                    transferId, lineId, "SHORT", 3, 2, "Initial shortage report",
                    null, ["photo:shortage"],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            var receiptRepository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var receipt = await receiptRepository.ReceiveAsync(
                new ReceiveStockTransferCommand(
                    transferId, [new StockTransferReceiptLineSelection(lineId, 3)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("RECEIVED", receipt.Status);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Null(await NullableTextAsync(context,
                "SELECT resolution_reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("Initial shortage report", await TextAsync(context,
                "SELECT reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task ReceiveAsync_ResolvesOnlyExplicitlySelectedDiscrepanciesAtomically()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_receipt_explicit_discrepancy_{Guid.NewGuid():N}";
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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Receipt Actor", "EMPLOYEE");
            var discrepancyRepository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var selected = await discrepancyRepository.RegisterAsync(
                new RegisterStockTransferDiscrepancyCommand(
                    transferId, lineId, "SHORT", 3, 2, "One unit was initially missing",
                    null, ["photo:initial"], new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);
            var unselected = await discrepancyRepository.RegisterAsync(
                new RegisterStockTransferDiscrepancyCommand(
                    transferId, lineId, "OTHER", 0, 0, "Separate observation",
                    null, [], new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            var command = new ReceiveStockTransferCommand(
                transferId, [new StockTransferReceiptLineSelection(lineId, 1)],
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid(), [selected.Id]);
            var receiptRepository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var received = await receiptRepository.ReceiveAsync(
                command, seed.CompanyId, seed.DestinationShopId, actor);
            var replay = await receiptRepository.ReceiveAsync(
                command, seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal([selected.Id], received.ResolvedDiscrepancyIds);
            Assert.Equal(received.ResolvedDiscrepancyIds, replay.ResolvedDiscrepancyIds);
            Assert.Equal("RESOLVED_BY_RECEIPT", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", selected.Id)));
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", unselected.Id)));
            Assert.Equal(seed.EmployeeId, await ScalarAsync(context,
                "SELECT resolved_by_employee_id FROM stock_transfer_discrepancy WHERE id = @id", ("id", selected.Id)));
            Assert.Equal(
                "Resolved by subsequent physical receipt explicitly associated by the receiving employee",
                await TextAsync(context,
                    "SELECT resolution_reason FROM stock_transfer_discrepancy WHERE id = @id", ("id", selected.Id)));
            Assert.NotNull(await NullableTextAsync(context,
                "SELECT resolved_at::text FROM stock_transfer_discrepancy WHERE id = @id", ("id", selected.Id)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_IN'",
                ("line", lineId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.DestinationShopId), ("product", seed.ProductId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task CorrectiveTransfer_ResolvesDiscrepancyOnlyAfterFullPhysicalReceipt()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_corrective_transfer_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 10);
            var originalTransferId = await CreateAndDispatchAsync(context, seed, 4);
            var originalLineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", originalTransferId));
            var actor = new ValidatedEmployee(seed.EmployeeId, "Corrective Transfer Actor", "EMPLOYEE");
            var discrepancyRepository = new StockTransferDiscrepancyRepository(context, TimeProvider.System);
            var discrepancy = await discrepancyRepository.RegisterAsync(
                new RegisterStockTransferDiscrepancyCommand(
                    originalTransferId, originalLineId, "SHORT", 4, 2,
                    "Two units missing from original transfer", null, ["photo:short"],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            var creationRepository = new StockTransferCreationRepository(context, TimeProvider.System);
            var wrongQuantity = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
                creationRepository.CreateAsync(
                    new CreateStockTransferCommand(
                        seed.DestinationShopId,
                        [new StockTransferLineSelection(seed.ProductId, 1)],
                        new EmployeeCredentialChallenge("employee", "secret"),
                        Guid.NewGuid(),
                        discrepancy.Id),
                    seed.CompanyId, seed.SourceShopId, actor));
            Assert.Equal("stock_transfer_corrective_line_mismatch", wrongQuantity.Code);

            var corrective = await creationRepository.CreateAsync(
                new CreateStockTransferCommand(
                    seed.DestinationShopId,
                    [new StockTransferLineSelection(seed.ProductId, 2)],
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid(),
                    discrepancy.Id),
                seed.CompanyId, seed.SourceShopId, actor);
            Assert.Equal(discrepancy.Id, corrective.CorrectsDiscrepancyId);
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT quantity_requested FROM stock_transfer_line WHERE transfer_id = @transfer",
                ("transfer", corrective.Id)));
            var duplicateCorrective = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
                creationRepository.CreateAsync(
                    new CreateStockTransferCommand(
                        seed.DestinationShopId,
                        [new StockTransferLineSelection(seed.ProductId, 2)],
                        new EmployeeCredentialChallenge("employee", "secret"),
                        Guid.NewGuid(),
                        discrepancy.Id),
                    seed.CompanyId, seed.SourceShopId, actor));
            Assert.Equal("stock_transfer_persistence_conflict", duplicateCorrective.Code);

            var dispatchRepository = new StockTransferDispatchRepository(context, TimeProvider.System);
            await dispatchRepository.DispatchAsync(
                new DispatchStockTransferCommand(corrective.Id,
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.SourceShopId, actor);

            var correctiveLineId = await ScalarAsync(context,
                "SELECT id FROM stock_transfer_line WHERE transfer_id = @transfer", ("transfer", corrective.Id));
            var receiptRepository = new StockTransferReceiptRepository(context, TimeProvider.System);
            var partial = await receiptRepository.ReceiveAsync(
                new ReceiveStockTransferCommand(
                    corrective.Id, [new StockTransferReceiptLineSelection(correctiveLineId, 1)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("PARTIALLY_RECEIVED", partial.Status);
            Assert.Null(partial.ResolvedCorrectiveDiscrepancyId);
            Assert.Equal("OPEN", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));

            var completed = await receiptRepository.ReceiveAsync(
                new ReceiveStockTransferCommand(
                    corrective.Id, [new StockTransferReceiptLineSelection(correctiveLineId, 1)],
                    new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                seed.CompanyId, seed.DestinationShopId, actor);

            Assert.Equal("RECEIVED", completed.Status);
            Assert.Equal(discrepancy.Id, completed.ResolvedCorrectiveDiscrepancyId);
            Assert.Equal("RESOLVED_BY_CORRECTIVE_TRANSFER", await TextAsync(context,
                "SELECT status FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal(corrective.Id, await ScalarAsync(context,
                "SELECT resolution_transfer_id FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal(seed.EmployeeId, await ScalarAsync(context,
                "SELECT resolved_by_employee_id FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.NotNull(await NullableTextAsync(context,
                "SELECT resolved_at::text FROM stock_transfer_discrepancy WHERE id = @id", ("id", discrepancy.Id)));
            Assert.Equal("IN_TRANSIT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @id", ("id", originalTransferId)));
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.DestinationShopId), ("product", seed.ProductId)));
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

    private static async Task<(long TransferId, long UnitId, long LineId)> CreateAndDispatchSerializedAsync(
        PcHouseStoreDbContext context, Seed seed)
    {
        var connection = context.Database.GetDbConnection();
        long unitId;
        {
            await using var transaction = await context.Database.BeginTransactionAsync();
            async Task<long> Scalar(string sql, params (string Name, object Value)[] values)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction.GetDbTransaction();
                command.CommandText = sql;
                foreach (var (name, value) in values)
                    command.Parameters.Add(new NpgsqlParameter(name, value));
                return Convert.ToInt64(await command.ExecuteScalarAsync());
            }

            var now = DateTime.UtcNow;
            var gradeId = await Scalar("""
                INSERT INTO refurbished_condition_grade (company_id, code, name, is_active)
                VALUES (@company, 'A', 'Grade A', TRUE) RETURNING id
                """, ("company", seed.CompanyId));
            var productId = await Scalar("""
                INSERT INTO catalog_item
                    (company_id, kind, name, list_price, product_category_id,
                     inventory_tracking_mode, is_active, created_at, updated_at)
                SELECT @company, 'PRODUCT', 'Serialized Receipt Unit', 100, id,
                       'SERIALIZED_UNIT', TRUE, @created, @updated
                FROM product_category WHERE company_id = @company AND code = 'TRANSFER'
                RETURNING id
                """, ("company", seed.CompanyId), ("created", now), ("updated", now));
            unitId = await Scalar("""
                INSERT INTO refurbished_unit
                    (company_id, product_catalog_item_id, is_serialized_unit_product, current_shop_id,
                     asset_code, brand, model, condition_grade_id, functional_test_status, status,
                     acquisition_date, acquisition_cost, sale_price, created_at, updated_at, version)
                VALUES (@company, @product, TRUE, @shop, 'refurb-000001', 'Test Brand', 'Test Model',
                        @grade, 'PASSED', 'AVAILABLE', CURRENT_DATE, 50, 100, @created, @updated, 1)
                RETURNING id
                """, ("company", seed.CompanyId), ("product", productId), ("shop", seed.SourceShopId),
                ("grade", gradeId), ("created", now), ("updated", now));
            await transaction.CommitAsync();
        }

        var actor = new ValidatedEmployee(seed.EmployeeId, "Serialized Creator", "EMPLOYEE");
        var creation = new StockTransferCreationRepository(context, TimeProvider.System);
        var created = await creation.CreateAsync(
            new CreateStockTransferCommand(
                seed.DestinationShopId,
                null,
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid(),
                SerializedUnits: [new StockTransferSerializedUnitSelection(unitId)]),
            seed.CompanyId, seed.SourceShopId, actor);
        var lineId = created.SerializedUnits!.Single().Id;

        var dispatch = new StockTransferDispatchRepository(context, TimeProvider.System);
        await dispatch.DispatchAsync(
            new DispatchStockTransferCommand(created.Id,
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
            seed.CompanyId, seed.SourceShopId,
            new ValidatedEmployee(seed.EmployeeId, "Serialized Dispatcher", "EMPLOYEE"));
        return (created.Id, unitId, lineId);
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context, int initialQuantity)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Stock Transfer Receipt Test",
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
            Reason = "Initial stock for receipt test"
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

    private static async Task<string?> NullableTextAsync(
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
            var result = await command.ExecuteScalarAsync();
            return result is null or DBNull ? null : (string)result;
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    private sealed record Seed(long CompanyId, long SourceShopId, long DestinationShopId, long EmployeeId, long ProductId);
}
