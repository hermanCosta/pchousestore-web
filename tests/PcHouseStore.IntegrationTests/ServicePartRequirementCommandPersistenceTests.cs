using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Parts;
using PcHouseStore.Application.ServiceOrders.PartsLifecycle;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class ServicePartRequirementCommandPersistenceTests
{
    [PostgreSqlFact]
    public async Task RequirementCreationDoesNotReserveStock_ExplicitReserveAndReleaseAreAtomicAndIdempotent()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_part_requirement_command_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connectionString)
                .Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var history = new TestHistoryRepository(context);
            var repository = new ServicePartRequirementRepository(
                context, history, new TestShopSession(seed.CompanyId, seed.ShopId), TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Test Employee", "EMPLOYEE");

            var createKey = Guid.NewGuid();
            var created = await repository.CreateAsync(
                new CreateServicePartRequirementCommand(
                    seed.ServiceOrderId, seed.ServiceOrderItemId, 4, true, null, createKey),
                actor);

            Assert.Equal("OPEN", created.Status);
            Assert.Equal(0, created.CoveredQuantity);
            Assert.Equal(4, created.UncoveredQuantity);
            Assert.Empty(await context.InventoryReservations.ToListAsync());
            Assert.Empty(await context.InventoryReservationLines.ToListAsync());
            Assert.Equal(0, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));

            var requirementId = long.Parse(created.RequirementId);
            var updated = await repository.UpdateAsync(
                new UpdateServicePartRequirementCommand(
                    seed.ServiceOrderId, requirementId, 4, false, null, Guid.NewGuid()),
                actor);
            Assert.Equal("OPEN", updated.Status);
            Assert.Equal(4, updated.RequiredQuantity);
            Assert.Equal(4, updated.UncoveredQuantity);
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync());

            var noOpUpdate = await repository.UpdateAsync(
                new UpdateServicePartRequirementCommand(
                    seed.ServiceOrderId, requirementId, 4, false, null, Guid.NewGuid()),
                actor);
            Assert.Equal(updated, noOpUpdate);
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync());

            var reserveCommand = new ReserveServicePartCommand(
                seed.ServiceOrderId, requirementId, 3, null, Guid.NewGuid());
            var reserved = await repository.ReserveAsync(reserveCommand, actor);

            Assert.Equal("PARTIALLY_RESERVED", reserved.Status);
            Assert.Equal(3, reserved.ReservedQuantity);
            Assert.Equal(3, reserved.CoveredQuantity);
            Assert.Equal(1, reserved.UncoveredQuantity);
            Assert.Equal(3, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));

            var replayed = await repository.ReserveAsync(reserveCommand, actor);
            Assert.Equal(reserved, replayed);
            Assert.Equal(1, await context.InventoryReservations.CountAsync());
            Assert.Equal(1, await context.InventoryReservationLines.CountAsync());

            var released = await repository.ReleaseAsync(
                new ReleaseServicePartReservationCommand(
                    seed.ServiceOrderId, requirementId, 1, null, Guid.NewGuid()),
                actor);

            Assert.Equal("PARTIALLY_RESERVED", released.Status);
            Assert.Equal(2, released.CoveredQuantity);
            Assert.Equal(2, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(5, await ScalarIntAsync(context,
                $"SELECT quantity_on_hand FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));

            var blockedDecrease = await Assert.ThrowsAsync<ServicePartRequirementException>(() =>
                repository.UpdateAsync(new UpdateServicePartRequirementCommand(
                    seed.ServiceOrderId, requirementId, 1, false, null, Guid.NewGuid()), actor));
            Assert.Equal(409, blockedDecrease.StatusCode);

            var cancelled = await repository.CancelAsync(
                new CancelServicePartRequirementCommand(
                    seed.ServiceOrderId, requirementId, null, Guid.NewGuid()),
                actor);
            Assert.Equal("CANCELLED", cancelled.Status);
            Assert.Equal(2, cancelled.ReleasedQuantity);
            Assert.Equal(0, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(5, await ScalarIntAsync(context,
                $"SELECT quantity_on_hand FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(3, await ScalarIntAsync(context,
                $"SELECT quantity_released FROM inventory_reservation_line WHERE service_order_id = {seed.ServiceOrderId}"));
            Assert.Equal(5, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(5, await context.ServiceOrderHistory.CountAsync());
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
    public async Task PartConsumption_IsPartialIdempotentAndAtomicWithInventoryMovementAndHistory()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_part_consumption_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connectionString)
                .Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var history = new TestHistoryRepository(context);
            var repository = new ServicePartRequirementRepository(
                context, history, new TestShopSession(seed.CompanyId, seed.ShopId), TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Parts Technician", "EMPLOYEE");

            var requirement = await repository.CreateAsync(
                new CreateServicePartRequirementCommand(
                    seed.ServiceOrderId, seed.ServiceOrderItemId, 4, true, null, Guid.NewGuid()),
                actor);
            var requirementId = long.Parse(requirement.RequirementId);
            var reserved = await repository.ReserveAsync(
                new ReserveServicePartCommand(
                    seed.ServiceOrderId, requirementId, 4, null, Guid.NewGuid()),
                actor);
            Assert.Equal(4, reserved.ReservedQuantity);
            var reservationLineId = await context.InventoryReservationLines
                .Where(x => x.ServiceOrderId == seed.ServiceOrderId)
                .Select(x => x.Id)
                .SingleAsync();

            var order = await context.ServiceOrders.SingleAsync(x => x.Id == seed.ServiceOrderId);
            order.Status = "IN_PROGRESS";
            await context.SaveChangesAsync();

            var firstCommand = new ConsumeServicePartCommand(
                seed.ServiceOrderId, requirementId, reservationLineId, 2, null, Guid.NewGuid());
            var first = await repository.ConsumeAsync(firstCommand, actor);
            Assert.Equal(2, first.ConsumedQuantity);
            Assert.Equal(reservationLineId.ToString(), first.ReservationLineId);
            Assert.Equal(first, await repository.ConsumeAsync(firstCommand, actor));

            var second = await repository.ConsumeAsync(
                new ConsumeServicePartCommand(
                    seed.ServiceOrderId, requirementId, reservationLineId, 1, null, Guid.NewGuid()),
                actor);
            Assert.Equal(1, second.ConsumedQuantity);

            var overConsumption = await Assert.ThrowsAsync<ServicePartRequirementException>(() =>
                repository.ConsumeAsync(
                    new ConsumeServicePartCommand(
                        seed.ServiceOrderId, requirementId, reservationLineId, 2, null, Guid.NewGuid()),
                    actor));
            Assert.Equal("consumption_exceeds_active_reservation", overConsumption.Code);
            Assert.Equal(422, overConsumption.StatusCode);

            var line = await context.InventoryReservationLines.SingleAsync(x => x.Id == reservationLineId);
            var inventory = await context.ShopInventories.SingleAsync(x => x.Id == seed.ShopInventoryId);
            await context.Entry(inventory).ReloadAsync();
            Assert.Equal(3, line.QuantityConsumed);
            Assert.Equal(0, line.QuantityReleased);
            Assert.Equal(1, line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased);
            Assert.Equal(2, inventory.QuantityOnHand);
            Assert.Equal(1, inventory.QuantityReserved);
            Assert.Equal(2, await context.InventoryMovements.CountAsync(x => x.MovementKind == "SERVICE_CONSUMPTION"));
            Assert.Equal(-3, await context.InventoryMovements
                .Where(x => x.MovementKind == "SERVICE_CONSUMPTION")
                .SumAsync(x => x.QuantityDelta));
            Assert.Equal(4, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(4, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(4, await context.IdempotencyRecords.CountAsync());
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
    public async Task ConsumptionReversal_RestoresStockAndReservationWithPartialReplayAndOriginalMovementLink()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_part_consumption_reversal_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connectionString)
                .Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var history = new TestHistoryRepository(context);
            var repository = new ServicePartRequirementRepository(
                context, history, new TestShopSession(seed.CompanyId, seed.ShopId), TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Parts Technician", "EMPLOYEE");

            var requirement = await repository.CreateAsync(
                new CreateServicePartRequirementCommand(
                    seed.ServiceOrderId, seed.ServiceOrderItemId, 4, true, null, Guid.NewGuid()),
                actor);
            var requirementId = long.Parse(requirement.RequirementId);
            await repository.ReserveAsync(
                new ReserveServicePartCommand(
                    seed.ServiceOrderId, requirementId, 4, null, Guid.NewGuid()),
                actor);
            var reservationLineId = await context.InventoryReservationLines
                .Where(x => x.ServiceOrderId == seed.ServiceOrderId)
                .Select(x => x.Id)
                .SingleAsync();

            var order = await context.ServiceOrders.SingleAsync(x => x.Id == seed.ServiceOrderId);
            order.Status = "IN_PROGRESS";
            await context.SaveChangesAsync();

            await repository.ConsumeAsync(
                new ConsumeServicePartCommand(
                    seed.ServiceOrderId, requirementId, reservationLineId, 3, null, Guid.NewGuid()),
                actor);
            var original = await context.InventoryMovements
                .SingleAsync(x => x.MovementKind == "SERVICE_CONSUMPTION");
            var reversalCommand = new ReverseServicePartConsumptionCommand(
                seed.ServiceOrderId, requirementId, original.Id, 2,
                "Consumption was entered with the wrong quantity.", null, Guid.NewGuid());

            var first = await repository.ReverseConsumptionAsync(reversalCommand, actor);
            Assert.Equal(2, first.ReversedQuantity);
            Assert.Equal(original.Id.ToString(), first.OriginalConsumptionMovementId);
            Assert.Equal(first, await repository.ReverseConsumptionAsync(reversalCommand, actor));

            var second = await repository.ReverseConsumptionAsync(
                reversalCommand with { Quantity = 1, IdempotencyKey = Guid.NewGuid() }, actor);
            Assert.Equal(1, second.ReversedQuantity);

            var excess = await Assert.ThrowsAsync<ServicePartRequirementException>(() =>
                repository.ReverseConsumptionAsync(
                    reversalCommand with { Quantity = 1, IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal("consumption_already_fully_reversed", excess.Code);
            Assert.Equal(409, excess.StatusCode);

            var line = await context.InventoryReservationLines.SingleAsync(x => x.Id == reservationLineId);
            var inventory = await context.ShopInventories.SingleAsync(x => x.Id == seed.ShopInventoryId);
            await context.Entry(inventory).ReloadAsync();
            Assert.Equal(3, line.QuantityConsumed);
            Assert.Equal(3, line.QuantityReversed);
            Assert.Equal(0, line.QuantityReleased);
            Assert.Equal(4, line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased);
            Assert.Equal(5, inventory.QuantityOnHand);
            Assert.Equal(4, inventory.QuantityReserved);
            Assert.Equal(1, await context.InventoryMovements.CountAsync(x => x.MovementKind == "SERVICE_CONSUMPTION"));
            Assert.Equal(2, await context.InventoryMovements.CountAsync(x =>
                x.MovementKind == "SERVICE_CONSUMPTION_REVERSAL" &&
                x.ReversalOfInventoryMovementId == original.Id));
            Assert.Equal(3, await context.InventoryMovements
                .Where(x => x.MovementKind == "SERVICE_CONSUMPTION_REVERSAL")
                .SumAsync(x => x.QuantityDelta));
            Assert.Equal(5, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(5, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(5, await context.IdempotencyRecords.CountAsync());

            await repository.CancelAsync(
                new CancelServicePartRequirementCommand(
                    seed.ServiceOrderId, requirementId, null, Guid.NewGuid()),
                actor);
            await context.Entry(inventory).ReloadAsync();
            Assert.Equal(4, line.QuantityReleased);
            Assert.Equal(0, inventory.QuantityReserved);

            var cancelledRequirementReversal = await Assert.ThrowsAsync<ServicePartRequirementException>(() =>
                repository.ReverseConsumptionAsync(
                    reversalCommand with { IdempotencyKey = Guid.NewGuid() },
                    actor));
            Assert.Equal("part_requirement_cancelled", cancelledRequirementReversal.Code);
            Assert.Equal(409, cancelledRequirementReversal.StatusCode);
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
    public async Task AwaitingPartsAndResume_RequireReservationCoverageAndPersistAtomicHistoryWithReplay()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_parts_lifecycle_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connectionString)
                .Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var history = new TestHistoryRepository(context);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Employee", "EMPLOYEE");
            var requirements = new ServicePartRequirementRepository(context, history, session, TimeProvider.System);
            var lifecycle = new ServiceOrderPartsLifecycleRepository(context, history, session, TimeProvider.System);

            var requirement = await requirements.CreateAsync(
                new CreateServicePartRequirementCommand(
                    seed.ServiceOrderId, seed.ServiceOrderItemId, 3, true, null, Guid.NewGuid()),
                actor);
            Assert.Equal("OPEN", requirement.Status);
            Assert.Equal(3, requirement.UncoveredQuantity);

            var awaitingCommand = new ChangeServiceOrderPartsLifecycleCommand(
                seed.ServiceOrderId, "AWAITING_PARTS", null, Guid.NewGuid());
            var awaiting = await lifecycle.ChangeAsync(awaitingCommand, actor);

            Assert.Equal("CREATED", awaiting.PreviousStatus);
            Assert.Equal("AWAITING_PARTS", awaiting.Status);
            Assert.Equal("SERVICE_ORDER_AWAITING_PARTS", awaiting.EventType);
            Assert.Equal("Verified Employee", awaiting.EmployeeName);
            var awaitingReplay = await lifecycle.ChangeAsync(awaitingCommand, actor);
            Assert.Equal(awaiting, awaitingReplay);
            Assert.Equal("AWAITING_PARTS", await context.ServiceOrders
                .Where(x => x.Id == seed.ServiceOrderId).Select(x => x.Status).SingleAsync());

            var resumeCommand = new ChangeServiceOrderPartsLifecycleCommand(
                seed.ServiceOrderId, "IN_PROGRESS", null, Guid.NewGuid());
            var blockedResume = await Assert.ThrowsAsync<ServiceOrderPartsLifecycleException>(
                () => lifecycle.ChangeAsync(resumeCommand, actor));
            Assert.Equal("blocking_parts_not_reserved", blockedResume.Code);
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync());

            var reserved = await requirements.ReserveAsync(
                new ReserveServicePartCommand(
                    seed.ServiceOrderId, long.Parse(requirement.RequirementId), 3, null, Guid.NewGuid()),
                actor);
            Assert.Equal(3, reserved.CoveredQuantity);
            Assert.Equal(0, reserved.UncoveredQuantity);

            var resumed = await lifecycle.ChangeAsync(resumeCommand, actor);
            Assert.Equal("AWAITING_PARTS", resumed.PreviousStatus);
            Assert.Equal("IN_PROGRESS", resumed.Status);
            Assert.Equal("SERVICE_ORDER_RESUMED", resumed.EventType);
            var resumeReplay = await lifecycle.ChangeAsync(resumeCommand, actor);
            Assert.Equal(resumed, resumeReplay);

            var blockedAwaiting = await Assert.ThrowsAsync<ServiceOrderPartsLifecycleException>(() =>
                lifecycle.ChangeAsync(awaitingCommand with { IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal("blocking_parts_shortage_required", blockedAwaiting.Code);

            var orderForNotFixedResume = await context.ServiceOrders.SingleAsync(x => x.Id == seed.ServiceOrderId);
            orderForNotFixedResume.Status = "NOT_FIXED";
            orderForNotFixedResume.TechnicalOutcome = "NOT_FIXED";
            await context.SaveChangesAsync();

            var notFixedResumeCommand = new ChangeServiceOrderPartsLifecycleCommand(
                seed.ServiceOrderId, "IN_PROGRESS", null, Guid.NewGuid());
            var resumedAfterNotFixed = await lifecycle.ChangeAsync(notFixedResumeCommand, actor);
            Assert.Equal("NOT_FIXED", resumedAfterNotFixed.PreviousStatus);
            Assert.Equal("IN_PROGRESS", resumedAfterNotFixed.Status);
            Assert.Equal("SERVICE_ORDER_RESUMED", resumedAfterNotFixed.EventType);
            Assert.Contains("after NOT_FIXED", resumedAfterNotFixed.Note);
            Assert.Equal("IN_PROGRESS", orderForNotFixedResume.Status);
            Assert.Null(orderForNotFixedResume.TechnicalOutcome);
            Assert.Equal(resumedAfterNotFixed, await lifecycle.ChangeAsync(notFixedResumeCommand, actor));

            Assert.Equal("IN_PROGRESS", await context.ServiceOrders
                .Where(x => x.Id == seed.ServiceOrderId).Select(x => x.Status).SingleAsync());
            Assert.Null(await context.ServiceOrders
                .Where(x => x.Id == seed.ServiceOrderId).Select(x => x.TechnicalOutcome).SingleAsync());
            Assert.Equal(5, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(5, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(5, await context.IdempotencyRecords.CountAsync());
            Assert.Equal(5, await context.ServiceOrderHistory
                .Where(x => x.ServiceOrderEventId != null).Select(x => x.ServiceOrderEventId).Distinct().CountAsync());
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
    public async Task RequirementDetails_ReturnsReadOnlyReservationAndConsumptionProjectionWithinActiveShop()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_part_requirement_details_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connectionString)
                .Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var history = new TestHistoryRepository(context);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Parts Technician", "EMPLOYEE");
            var commands = new ServicePartRequirementRepository(context, history, session, TimeProvider.System);
            var query = new ServicePartRequirementDetailsRepository(context);

            var created = await commands.CreateAsync(
                new CreateServicePartRequirementCommand(
                    seed.ServiceOrderId, seed.ServiceOrderItemId, 4, true, null, Guid.NewGuid()),
                actor);
            var requirementId = long.Parse(created.RequirementId);

            await commands.ReserveAsync(
                new ReserveServicePartCommand(
                    seed.ServiceOrderId, requirementId, 3, null, Guid.NewGuid()),
                actor);

            var order = await context.ServiceOrders.SingleAsync(x => x.Id == seed.ServiceOrderId);
            order.Status = "IN_PROGRESS";
            await context.SaveChangesAsync();

            await commands.ConsumeAsync(
                new ConsumeServicePartCommand(
                    seed.ServiceOrderId,
                    requirementId,
                    await context.InventoryReservationLines
                        .Where(x => x.ServiceOrderId == seed.ServiceOrderId)
                        .Select(x => x.Id)
                        .SingleAsync(),
                    1,
                    null,
                    Guid.NewGuid()),
                actor);

            var consumption = await context.InventoryMovements
                .SingleAsync(x => x.MovementKind == "SERVICE_CONSUMPTION");
            await commands.ReverseConsumptionAsync(
                new ReverseServicePartConsumptionCommand(
                    seed.ServiceOrderId,
                    requirementId,
                    consumption.Id,
                    1,
                    "Test reversal",
                    null,
                    Guid.NewGuid()),
                actor);

            await commands.ReleaseAsync(
                new ReleaseServicePartReservationCommand(
                    seed.ServiceOrderId, requirementId, 1, null, Guid.NewGuid()),
                actor);

            var beforeEvents = await context.ServiceOrderEvents.CountAsync();
            var beforeHistory = await context.ServiceOrderHistory.CountAsync();
            var beforeMovements = await context.InventoryMovements.CountAsync();
            var beforeReserved = await context.ShopInventories
                .Where(x => x.Id == seed.ShopInventoryId)
                .Select(x => x.QuantityReserved)
                .SingleAsync();

            var result = await query.GetAsync(
                seed.CompanyId, seed.ShopId, seed.ServiceOrderId);

            var detail = Assert.Single(result!.Requirements);
            Assert.Equal("Memory", detail.ProductName);
            Assert.Equal(4, detail.RequiredQuantity);
            Assert.Equal(3, detail.ReservedQuantity);
            Assert.Equal(2, detail.CoveredQuantity);
            Assert.Equal(2, detail.UncoveredQuantity);
            Assert.Equal(2, detail.ActiveReservedQuantity);
            Assert.Equal(0, detail.ConsumedQuantity);
            Assert.Equal(1, detail.ReversedQuantity);
            Assert.Equal(1, detail.ReleasedQuantity);

            Assert.Equal(beforeEvents, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(beforeHistory, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(beforeMovements, await context.InventoryMovements.CountAsync());
            Assert.Equal(beforeReserved, await context.ShopInventories
                .Where(x => x.Id == seed.ShopInventoryId)
                .Select(x => x.QuantityReserved)
                .SingleAsync());

            Assert.Null(await query.GetAsync(
                seed.CompanyId, seed.ShopId + 1, seed.ServiceOrderId));
            Assert.Null(await query.GetAsync(
                seed.CompanyId + 1, seed.ShopId, seed.ServiceOrderId));
            Assert.Empty((await query.GetAsync(
                seed.CompanyId, seed.ShopId, seed.ServiceOrderId + 100))?.Requirements ?? []);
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
            Name = "Part Requirement Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "PARTS",
            Name = "Parts Test Shop",
            IsActive = true
        };
        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Test",
            LastName = "Customer",
            ContactNo = "+353000000001"
        };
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
            PhoneE164 = "+353000000001",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var device = new DeviceRecord
        {
            CompanyId = company.Id,
            Brand = "Test",
            Model = "Laptop",
            SerialNumber = "PART-DEVICE",
            IsActive = true
        };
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
                Reason = "Initial test receipt"
            });
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        return new Seed(company.Id, shop.Id, employee.Id, order.Id, orderItem.Id, inventory.Id);
    }

    private static async Task<int> ScalarIntAsync(PcHouseStoreDbContext context, string sql)
    {
        await context.Database.OpenConnectionAsync();
        try
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class TestHistoryRepository(PcHouseStoreDbContext context) : IServiceOrderHistoryRepository
    {
        public Task<ServiceOrderHistoryReadPage> GetPageAsync(
            long serviceOrderId, long companyId, long activeShopId,
            ServiceOrderHistoryFilter? filters = null, string? cursor = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> IsOrderInActiveShopAsync(
            long serviceOrderId, long companyId, long shopId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void StageAppend(ServiceOrderHistoryAppendData entry)
        {
            context.ServiceOrderHistory.Add(new ServiceOrderHistoryRecord
            {
                CompanyId = entry.CompanyId,
                ServiceOrderId = entry.ServiceOrderId,
                ShopId = entry.ShopId,
                EmployeeId = entry.EmployeeId,
                EmployeeNameSnapshot = entry.EmployeeNameSnapshot,
                EntryType = entry.EntryType,
                Description = entry.Description,
                ServiceOrderEventId = entry.Source?.Id,
                CreatedAt = entry.CreatedAtUtc
            });
        }
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long EmployeeId,
        long ServiceOrderId,
        long ServiceOrderItemId,
        long ShopInventoryId);
}
