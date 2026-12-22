using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Parts;
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;
using PcHouseStore.Infrastructure.Persistence.Queries;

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
            var repository = new StockReturnCreationRepository(context, CreateHistoryRepository(context), session, clock);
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

            Assert.Equal(first.Id, replay.Id);
            Assert.Equal("RECEIVED", first.Status);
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
                  AND operation_code = 'STOCK_RETURN_CREATE'
                  AND resource_type = 'Sale'
                  AND resource_id = {seed.SaleId}
                  AND idempotency_key = {key}
                """);

            clock.Advance(TimeSpan.FromSeconds(2));
            var second = await repository.CreateAsync(command, actor);

            Assert.NotEqual(first.Id, second.Id);
            Assert.Equal(2, await context.StockReturns.CountAsync());
            Assert.Equal(2, await context.StockReturnLines.CountAsync());
            Assert.Equal(1, await context.IdempotencyRecords.CountAsync(record => record.IdempotencyKey == key));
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
    [PostgreSqlFact]
    [PostgreSqlFact]
    public async Task ServiceOrderReturn_HistoryFailureRollsBackReceiptAndInspectionAtomically()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_service_order_return_rollback_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \\"{schema}\\"";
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
            var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 21, 13, 0, 0, TimeSpan.Zero));
            var history = CreateHistoryRepository(context);
            var parts = new ServicePartRequirementRepository(context, history, session, clock);
            var requirement = await parts.CreateAsync(
                new CreateServicePartRequirementCommand(
                    seed.ServiceOrderId, seed.ServiceOrderItemId, 1, true, null, Guid.NewGuid()), actor);
            await parts.ReserveAsync(
                new ReserveServicePartCommand(
                    seed.ServiceOrderId, long.Parse(requirement.RequirementId), 1, null, Guid.NewGuid()), actor);
            var reservationLineId = await context.InventoryReservationLines
                .Where(line => line.ServiceOrderId == seed.ServiceOrderId)
                .Select(line => line.Id)
                .SingleAsync();
            var order = await context.ServiceOrders.SingleAsync(item => item.Id == seed.ServiceOrderId);
            order.Status = "IN_PROGRESS";
            await context.SaveChangesAsync();
            await parts.ConsumeAsync(
                new ConsumeServicePartCommand(
                    seed.ServiceOrderId, long.Parse(requirement.RequirementId), reservationLineId, 1, null, Guid.NewGuid()),
                actor);
            order.Status = "CANCELLED";
            await context.SaveChangesAsync();

            var creation = new StockReturnCreationRepository(context, history, session, clock);
            var createCommand = new CreateStockReturnCommand(
                null, seed.ServiceOrderId, null,
                [new StockReturnLineSelection(seed.ServiceOrderItemId, 1)],
                "Atomicity test", new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

            await InstallHistoryFailureTriggerAsync(context, "STOCK_RETURN_RECEIVED");
            var receiptFailure = await Assert.ThrowsAsync<DbUpdateException>(() =>
                creation.CreateAsync(createCommand, actor));
            Assert.IsType<PostgresException>(receiptFailure.InnerException);
            context.ChangeTracker.Clear();
            Assert.Empty(await context.StockReturns.Where(item => item.ServiceOrderId == seed.ServiceOrderId).ToListAsync());
            Assert.Empty(await context.ServiceOrderEvents.Where(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EventType == "STOCK_RETURN_RECEIVED").ToListAsync());
            Assert.False(await context.IdempotencyRecords.AnyAsync(item =>
                item.OperationCode == "STOCK_RETURN_CREATE" && item.IdempotencyKey == createCommand.IdempotencyKey));
            await DropHistoryFailureTriggerAsync(context);

            var received = await creation.CreateAsync(createCommand, actor);
            var receivedLine = Assert.Single(received.Lines);
            var inspection = new StockReturnInspectionRepository(context, history, session, clock);
            var inspectCommand = new InspectStockReturnLineCommand(
                long.Parse(received.Id), long.Parse(receivedLine.Id), "RESTOCK",
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

            await InstallHistoryFailureTriggerAsync(context, "STOCK_RETURN_INSPECTED");
            var inspectionFailure = await Assert.ThrowsAsync<DbUpdateException>(() =>
                inspection.InspectAsync(inspectCommand, actor));
            Assert.IsType<PostgresException>(inspectionFailure.InnerException);
            context.ChangeTracker.Clear();

            var persistedLine = await context.StockReturnLines.SingleAsync(item => item.Id == long.Parse(receivedLine.Id));
            Assert.Equal("PENDING_INSPECTION", persistedLine.InspectionStatus);
            Assert.Null(persistedLine.Disposition);
            Assert.Empty(await context.ServiceOrderEvents.Where(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EventType == "STOCK_RETURN_INSPECTED").ToListAsync());
            Assert.Empty(await context.ServiceOrderHistory.Where(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EntryType == "STOCK_RETURN_INSPECTED").ToListAsync());
            Assert.Empty(await context.InventoryMovements.Where(item =>
                item.MovementKind == "RETURN_IN" && item.StockReturnLineId == long.Parse(receivedLine.Id)).ToListAsync());
            Assert.False(await context.IdempotencyRecords.AnyAsync(item =>
                item.OperationCode == "STOCK_RETURN_INSPECTION" && item.IdempotencyKey == inspectCommand.IdempotencyKey));

            await DropHistoryFailureTriggerAsync(context);
            var inspected = await inspection.InspectAsync(inspectCommand, actor);
            Assert.Equal("INSPECTED", inspected.InspectionStatus);
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EventType == "STOCK_RETURN_INSPECTED"));
            Assert.Equal(1, await context.InventoryMovements.CountAsync(item =>
                item.MovementKind == "RETURN_IN" && item.StockReturnLineId == long.Parse(receivedLine.Id)));
        }
        finally
        {
            await using var admin = new NpgsqlConnection(baseConnectionString);
            await admin.OpenAsync();
            await using var drop = admin.CreateCommand();
            drop.CommandText = $"DROP SCHEMA IF EXISTS \\"{schema}\\" CASCADE";
            await drop.ExecuteNonQueryAsync();
        }
    }

    public async Task ServiceOrderReturn_RecordsReceiptAndInspectionInHistoryAndReplaysWithoutDuplicates()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_service_order_return_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \\"{schema}\\"";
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
            var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
            var history = CreateHistoryRepository(context);
            var parts = new ServicePartRequirementRepository(context, history, session, clock);

            var requirement = await parts.CreateAsync(
                new CreateServicePartRequirementCommand(
                    seed.ServiceOrderId, seed.ServiceOrderItemId, 1, true, null, Guid.NewGuid()), actor);
            await parts.ReserveAsync(
                new ReserveServicePartCommand(
                    seed.ServiceOrderId, long.Parse(requirement.RequirementId), 1, null, Guid.NewGuid()), actor);
            var reservationLineId = await context.InventoryReservationLines
                .Where(line => line.ServiceOrderId == seed.ServiceOrderId)
                .Select(line => line.Id)
                .SingleAsync();

            var order = await context.ServiceOrders.SingleAsync(item => item.Id == seed.ServiceOrderId);
            order.Status = "IN_PROGRESS";
            await context.SaveChangesAsync();
            await parts.ConsumeAsync(
                new ConsumeServicePartCommand(
                    seed.ServiceOrderId, long.Parse(requirement.RequirementId), reservationLineId, 1, null, Guid.NewGuid()),
                actor);
            order.Status = "CANCELLED";
            await context.SaveChangesAsync();

            var creation = new StockReturnCreationRepository(context, history, session, clock);
            var createCommand = new CreateStockReturnCommand(
                null,
                seed.ServiceOrderId,
                null,
                [new StockReturnLineSelection(seed.ServiceOrderItemId, 1)],
                "Customer returned the consumed part",
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid());

            var received = await creation.CreateAsync(createCommand, actor);
            var replayedReceipt = await creation.CreateAsync(createCommand, actor);

            Assert.Equal(received.Id, replayedReceipt.Id);
            Assert.Equal(1, await context.StockReturns.CountAsync(item => item.ServiceOrderId == seed.ServiceOrderId));
            var receiptEvent = await context.ServiceOrderEvents.SingleAsync(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EventType == "STOCK_RETURN_RECEIVED");
            var receiptHistory = await context.ServiceOrderHistory.SingleAsync(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EntryType == "STOCK_RETURN_RECEIVED");
            Assert.Equal(receiptEvent.Id, receiptHistory.ServiceOrderEventId);
            Assert.Equal(seed.EmployeeId, receiptEvent.EmployeeId);
            Assert.Equal("Verified Return Actor", receiptHistory.EmployeeNameSnapshot);
            Assert.Contains(received.Id, receiptEvent.PayloadJson);
            Assert.Contains("PENDING_INSPECTION", receiptEvent.PayloadJson);

            var receivedLine = Assert.Single(received.Lines);
            var inspection = new StockReturnInspectionRepository(context, history, session, clock);
            var inspectCommand = new InspectStockReturnLineCommand(
                long.Parse(received.Id),
                long.Parse(receivedLine.Id),
                "RESTOCK",
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid());
            var inspected = await inspection.InspectAsync(inspectCommand, actor);
            var replayedInspection = await inspection.InspectAsync(inspectCommand, actor);

            Assert.Equal(inspected, replayedInspection);
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EventType == "STOCK_RETURN_RECEIVED"));
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EventType == "STOCK_RETURN_INSPECTED"));
            var inspectionEvent = await context.ServiceOrderEvents.SingleAsync(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EventType == "STOCK_RETURN_INSPECTED");
            var inspectionHistory = await context.ServiceOrderHistory.SingleAsync(item =>
                item.ServiceOrderId == seed.ServiceOrderId && item.EntryType == "STOCK_RETURN_INSPECTED");
            Assert.Equal(inspectionEvent.Id, inspectionHistory.ServiceOrderEventId);
            Assert.Equal(seed.EmployeeId, inspectionEvent.EmployeeId);
            Assert.Contains("RESTOCK", inspectionEvent.PayloadJson);
            Assert.Contains(receivedLine.Id, inspectionEvent.PayloadJson);
            Assert.Equal(1, await context.InventoryMovements.CountAsync(item =>
                item.MovementKind == "RETURN_IN" && item.StockReturnLineId == long.Parse(receivedLine.Id)));
        }
        finally
        {
            await using var admin = new NpgsqlConnection(baseConnectionString);
            await admin.OpenAsync();
            await using var drop = admin.CreateCommand();
            drop.CommandText = $"DROP SCHEMA IF EXISTS \\"{schema}\\" CASCADE";
            await drop.ExecuteNonQueryAsync();
        }
    }

    public async Task InspectAsync_RestockCreditsInventoryAndReplaysWithoutDuplicateMovement()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_return_inspect_{Guid.NewGuid():N}";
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
            var creation = new StockReturnCreationRepository(context, CreateHistoryRepository(context), session, clock);
            var creationKey = Guid.NewGuid();
            var created = await creation.CreateAsync(new CreateStockReturnCommand(
                seed.SaleId,
                null,
                null,
                [new StockReturnLineSelection(seed.SaleItemId, 1)],
                "Customer returned one item",
                new EmployeeCredentialChallenge("employee", "secret"),
                creationKey), actor);
            var line = Assert.Single(created.Lines);

            var inspection = new StockReturnInspectionRepository(context, CreateHistoryRepository(context), session, clock);
            var inspectionKey = Guid.NewGuid();
            var command = new InspectStockReturnLineCommand(
                long.Parse(created.Id),
                long.Parse(line.Id),
                "RESTOCK",
                new EmployeeCredentialChallenge("employee", "secret"),
                inspectionKey);

            var first = await inspection.InspectAsync(command, actor);
            var replay = await inspection.InspectAsync(command, actor);

            Assert.Equal(first, replay);
            Assert.Equal("INSPECTED", first.InspectionStatus);
            Assert.Equal("RESTOCK", first.Disposition);
            Assert.Equal(seed.EmployeeId, first.InspectedByEmployeeId);

            var persistedReturn = await context.StockReturns.SingleAsync();
            var persistedLine = await context.StockReturnLines.SingleAsync();
            var inventory = await context.ShopInventories.AsNoTracking().SingleAsync();
            var movement = await context.InventoryMovements.SingleAsync(item => item.MovementKind == "RETURN_IN");

            Assert.Equal("DISPOSED", persistedReturn.Status);
            Assert.Equal("INSPECTED", persistedLine.InspectionStatus);
            Assert.Equal("RESTOCK", persistedLine.Disposition);
            Assert.Equal(seed.EmployeeId, persistedLine.InspectedByEmployeeId);
            Assert.Equal(4, inventory.QuantityOnHand);
            Assert.Equal(1, movement.QuantityDelta);
            Assert.Equal(persistedLine.Id, movement.StockReturnLineId);
            Assert.Equal(1, await context.InventoryMovements.CountAsync(item => item.MovementKind == "RETURN_IN"));
            Assert.Equal(1, await context.IdempotencyRecords.CountAsync(item =>
                item.OperationCode == "STOCK_RETURN_INSPECTION" && item.IdempotencyKey == inspectionKey));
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
    public async Task InspectAsync_PartialRestockSplitsLineAndLeavesRemainderPending()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_return_partial_{Guid.NewGuid():N}";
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
            var creation = new StockReturnCreationRepository(context, CreateHistoryRepository(context), session, clock);
            var created = await creation.CreateAsync(new CreateStockReturnCommand(
                seed.SaleId,
                null,
                null,
                [new StockReturnLineSelection(seed.SaleItemId, 2)],
                "Customer returned two items",
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid()), actor);
            var originalLine = Assert.Single(created.Lines);
            var inspection = new StockReturnInspectionRepository(context, CreateHistoryRepository(context), session, clock);
            var inspectionKey = Guid.NewGuid();
            var command = new InspectStockReturnLineCommand(
                long.Parse(created.Id),
                long.Parse(originalLine.Id),
                "RESTOCK",
                new EmployeeCredentialChallenge("employee", "secret"),
                inspectionKey,
                1);

            var first = await inspection.InspectAsync(command, actor);
            var replay = await inspection.InspectAsync(command, actor);

            Assert.Equal(first, replay);
            Assert.NotNull(first.PendingRemainderLineId);
            Assert.Equal("INSPECTED", first.InspectionStatus);
            Assert.Equal("RESTOCK", first.Disposition);

            var persistedLines = await context.StockReturnLines.AsNoTracking()
                .OrderBy(item => item.Id).ToListAsync();
            Assert.Equal(2, persistedLines.Count);
            Assert.Equal(1, persistedLines[0].QuantityReceived);
            Assert.Equal("INSPECTED", persistedLines[0].InspectionStatus);
            Assert.Equal("RESTOCK", persistedLines[0].Disposition);
            Assert.Equal(1, persistedLines[1].QuantityReceived);
            Assert.Equal("PENDING_INSPECTION", persistedLines[1].InspectionStatus);
            Assert.Null(persistedLines[1].Disposition);
            Assert.Equal(first.PendingRemainderLineId, persistedLines[1].Id.ToString());

            var inventory = await context.ShopInventories.AsNoTracking().SingleAsync();
            Assert.Equal(4, inventory.QuantityOnHand);
            var movement = await context.InventoryMovements.AsNoTracking()
                .SingleAsync(item => item.MovementKind == "RETURN_IN");
            Assert.Equal(1, movement.QuantityDelta);
            Assert.Equal(persistedLines[0].Id, movement.StockReturnLineId);
            Assert.Equal(1, await context.InventoryMovements.CountAsync(item => item.MovementKind == "RETURN_IN"));
            Assert.Equal("PARTIALLY_DISPOSED",
                (await context.StockReturns.AsNoTracking().SingleAsync()).Status);

            var remainderResult = await inspection.InspectAsync(new InspectStockReturnLineCommand(
                long.Parse(created.Id),
                long.Parse(first.PendingRemainderLineId!),
                "DISPOSE",
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid()), actor);

            Assert.Equal("INSPECTED", remainderResult.InspectionStatus);
            Assert.Equal("DISPOSE", remainderResult.Disposition);
            Assert.Equal("DISPOSED", (await context.StockReturns.AsNoTracking().SingleAsync()).Status);
            Assert.Equal(4, (await context.ShopInventories.AsNoTracking().SingleAsync()).QuantityOnHand);
            Assert.Equal(1, await context.InventoryMovements.CountAsync(item => item.MovementKind == "RETURN_IN"));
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
    public Task InspectAsync_QuarantineDoesNotCreditInventory() =>
        AssertNonRestockDispositionAsync("QUARANTINE");

    [PostgreSqlFact]
    public Task InspectAsync_DisposeDoesNotCreditInventory() =>
        AssertNonRestockDispositionAsync("DISPOSE");

    private static async Task AssertNonRestockDispositionAsync(string disposition)
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_return_{disposition.ToLowerInvariant()}_{Guid.NewGuid():N}";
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
            var creation = new StockReturnCreationRepository(context, CreateHistoryRepository(context), session, clock);
            var created = await creation.CreateAsync(new CreateStockReturnCommand(
                seed.SaleId,
                null,
                null,
                [new StockReturnLineSelection(seed.SaleItemId, 1)],
                "Customer returned one item",
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid()), actor);
            var line = Assert.Single(created.Lines);
            var inspection = new StockReturnInspectionRepository(context, CreateHistoryRepository(context), session, clock);

            var result = await inspection.InspectAsync(new InspectStockReturnLineCommand(
                long.Parse(created.Id),
                long.Parse(line.Id),
                disposition,
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid()), actor);

            Assert.Equal("INSPECTED", result.InspectionStatus);
            Assert.Equal(disposition, result.Disposition);
            var inventory = await context.ShopInventories.AsNoTracking().SingleAsync();
            Assert.Equal(3, inventory.QuantityOnHand);
            Assert.Empty(await context.InventoryMovements.AsNoTracking()
                .Where(item => item.MovementKind == "RETURN_IN").ToListAsync());
            var persistedLine = await context.StockReturnLines.AsNoTracking().SingleAsync();
            Assert.Equal("INSPECTED", persistedLine.InspectionStatus);
            Assert.Equal(disposition, persistedLine.Disposition);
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
    public async Task DetailsRepository_ReturnsShopScopedHeaderAndInspectionLines()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_return_details_{Guid.NewGuid():N}";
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
            var created = await new StockReturnCreationRepository(context, CreateHistoryRepository(context), session, clock).CreateAsync(
                new CreateStockReturnCommand(
                    seed.SaleId,
                    null,
                    null,
                    [new StockReturnLineSelection(seed.SaleItemId, 2)],
                    "Customer returned two items",
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid()), actor);

            var details = await new StockReturnDetailsRepository(context, session)
                .GetAsync(long.Parse(created.Id));

            Assert.Equal(created.Id, details.Id);
            Assert.Equal(seed.SaleId.ToString(), details.SaleId);
            Assert.Equal("RECEIVED", details.Status);
            Assert.Equal(seed.EmployeeId, details.ReturnedByEmployeeId);
            Assert.Equal("Customer returned two items", details.Notes);
            var line = Assert.Single(details.Lines);
            Assert.Equal(seed.SaleItemId.ToString(), line.SourceItemId);
            Assert.Equal(seed.ProductId.ToString(), line.ProductCatalogItemId);
            Assert.Equal(2, line.QuantityReceived);
            Assert.Equal("PENDING_INSPECTION", line.InspectionStatus);
            Assert.Null(line.Disposition);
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
    public async Task DetailsRepository_ListsReturnsForSaleWithinActiveShop()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_return_list_{Guid.NewGuid():N}";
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
            var creation = new StockReturnCreationRepository(context, CreateHistoryRepository(context), session, clock);
            await creation.CreateAsync(new CreateStockReturnCommand(
                seed.SaleId,
                null,
                null,
                [new StockReturnLineSelection(seed.SaleItemId, 1)],
                "First physical return",
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid()), actor);
            await creation.CreateAsync(new CreateStockReturnCommand(
                seed.SaleId,
                null,
                null,
                [new StockReturnLineSelection(seed.SaleItemId, 1)],
                "Second physical return",
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid()), actor);

            var returns = await new StockReturnDetailsRepository(context, session)
                .ListForSourceAsync(seed.SaleId, null);

            Assert.Equal(2, returns.Count);
            Assert.All(returns, item => Assert.Equal(seed.SaleId.ToString(), item.SaleId));
            Assert.All(returns, item => Assert.Single(item.Lines));
            Assert.Equal(
                returns.OrderByDescending(item => item.ReturnedAtUtc).ThenByDescending(item => long.Parse(item.Id)).Select(item => item.Id),
                returns.Select(item => item.Id));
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

    private static Task InstallHistoryFailureTriggerAsync(PcHouseStoreDbContext context, string entryType) =>
        context.Database.ExecuteSqlInterpolatedAsync($"""
            CREATE FUNCTION fail_selected_service_order_history_insert() RETURNS trigger
            LANGUAGE plpgsql AS $
            BEGIN
                IF NEW.entry_type = {entryType} THEN
                    RAISE EXCEPTION 'Injected ServiceOrderHistory failure' USING ERRCODE = 'P0001';
                END IF;
                RETURN NEW;
            END;
            $;
            CREATE TRIGGER fail_selected_service_order_history_insert
            BEFORE INSERT ON service_order_history
            FOR EACH ROW EXECUTE FUNCTION fail_selected_service_order_history_insert();
            """);

    private static Task DropHistoryFailureTriggerAsync(PcHouseStoreDbContext context) =>
        context.Database.ExecuteSqlRawAsync("""
            DROP TRIGGER IF EXISTS fail_selected_service_order_history_insert ON service_order_history;
            DROP FUNCTION IF EXISTS fail_selected_service_order_history_insert();
            """);

    private static IServiceOrderHistoryRepository CreateHistoryRepository(PcHouseStoreDbContext context) =>
        new ServiceOrderHistoryRepository(
            context,
            new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));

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
        var device = new DeviceRecord
        {
            CompanyId = company.Id,
            Brand = "Test",
            Model = "Laptop",
            SerialNumber = "RETURN-DEVICE",
            IsActive = true
        };
        context.Add(device);
        await context.SaveChangesAsync();

        context.AddRange(customer, product);
        await context.SaveChangesAsync();

        var serviceOrder = new ServiceOrderRecord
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
            Subtotal = 50m,
            TaxTotal = 0m,
            Total = 50m,
            BalanceDue = 50m
        };
        context.ServiceOrders.Add(serviceOrder);
        await context.SaveChangesAsync();

        var serviceOrderItem = new ServiceOrderItemRecord
        {
            CompanyId = company.Id,
            ServiceOrderId = serviceOrder.Id,
            CatalogItemId = product.Id,
            ItemType = "PRODUCT",
            NameSnapshot = product.Name,
            Quantity = 2,
            UnitPrice = 25m,
            Discount = 0m,
            TaxableAmount = 50m,
            TaxAmount = 0m,
            LineTotal = 50m
        };
        context.ServiceOrderItems.Add(serviceOrderItem);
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
            QuantityOnHand = 0,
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
        inventory.QuantityOnHand = 3;
        await context.SaveChangesAsync();

        return new Seed(company.Id, shop.Id, customer.Id, employee.Id, product.Id, sale.Id, saleItem.Id, serviceOrder.Id, serviceOrderItem.Id);
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long CustomerId,
        long EmployeeId,
        long ProductId,
        long SaleId,
        long SaleItemId,
        long ServiceOrderId,
        long ServiceOrderItemId);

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
