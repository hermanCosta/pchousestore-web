using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Diagnosis;
using PcHouseStore.Application.ServiceOrders.MarkNotFixed;
using PcHouseStore.Application.ServiceOrders.StartWork;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderCreationPersistenceTests
{
    [PostgreSqlFact]
    public async Task CreateAsync_PersistsOrderEventHistoryAndReplaysWithoutDuplicates()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_order_create_{Guid.NewGuid():N}";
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
            var history = new ServiceOrderHistoryRepository(context, new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var repository = new ServiceOrderCreationRepository(context, history, session, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Snapshot", "EMPLOYEE");
            var command = new CreateServiceOrderCommand(seed.CustomerId, seed.DeviceId, null, [seed.FaultId],
                [new ServiceOrderCreationLine(seed.CatalogItemId, 1)], null, "  initial note  ", null, Guid.NewGuid());

            var service = await context.CatalogItems.SingleAsync(item => item.Id == seed.CatalogItemId);
            service.RequiresBadSectorCount = true;
            await context.SaveChangesAsync();
            var badSectorRequired = await Assert.ThrowsAsync<ServiceOrderCreationException>(() => repository.CreateAsync(
                command with { IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal("bad_sector_required", badSectorRequired.Code);
            Assert.Equal(422, badSectorRequired.StatusCode);
            Assert.Empty(await context.ServiceOrders.ToListAsync());
            Assert.Equal(1, await context.Shops.Where(shop => shop.Id == seed.ShopId).Select(shop => shop.NextServiceOrderDisplayNumber).SingleAsync());
            await context.CatalogItems.Where(item => item.Id == seed.CatalogItemId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.RequiresBadSectorCount, false));
            var missingCustomer = await Assert.ThrowsAsync<ServiceOrderCreationException>(() => repository.CreateAsync(
                command with { CustomerId = long.MaxValue, IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal("customer_not_found", missingCustomer.Code);
            Assert.Equal(404, missingCustomer.StatusCode);
            Assert.Empty(await context.ServiceOrders.ToListAsync());
            Assert.Equal(1, await context.Shops.Where(shop => shop.Id == seed.ShopId).Select(shop => shop.NextServiceOrderDisplayNumber).SingleAsync());
            var foreignCompany = new CompanyRecord { Name = "Foreign", Address = "Foreign", ContactOne = "Foreign", IsActive = true };
            context.Companies.Add(foreignCompany);
            await context.SaveChangesAsync();
            var foreignFault = new FaultRecord
            {
                CompanyId = foreignCompany.Id,
                SequenceNumber = 1,
                Code = "FOREIGN",
                Description = "Foreign fault",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            context.Faults.Add(foreignFault);
            await context.SaveChangesAsync();
            var outOfScopeFault = await Assert.ThrowsAsync<ServiceOrderCreationException>(() => repository.CreateAsync(
                command with { FaultIds = [foreignFault.Id], IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal("fault_not_found", outOfScopeFault.Code);
            Assert.Equal(404, outOfScopeFault.StatusCode);
            Assert.Empty(await context.ServiceOrders.ToListAsync());

            var first = await repository.CreateAsync(command with { InitialNote = "initial note" }, actor);
            var replay = await repository.CreateAsync(command with { InitialNote = "initial note" }, actor);

            Assert.Equal(201, first.StatusCode);
            Assert.Equal(first.StatusCode, replay.StatusCode);
            Assert.Equal(first.Resource.Id, replay.Resource.Id);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first.Resource), System.Text.Json.JsonSerializer.Serialize(replay.Resource));
            Assert.Equal(1, await context.ServiceOrders.CountAsync());
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync());
            var entries = await context.ServiceOrderHistory.OrderBy(entry => entry.Id).ToListAsync();
            Assert.Equal(2, entries.Count);
            var creation = Assert.Single(entries, entry => entry.EntryType == "CREATION");
            var orderEvent = Assert.Single(await context.ServiceOrderEvents.ToListAsync());
            Assert.Equal(orderEvent.Id, creation.ServiceOrderEventId);
            Assert.Equal(seed.CompanyId, creation.CompanyId);
            Assert.Equal(seed.ShopId, creation.ShopId);
            Assert.Equal(seed.EmployeeId, creation.EmployeeId);
            Assert.Equal("Verified Snapshot", creation.EmployeeNameSnapshot);
            Assert.Single(entries, entry => entry.EntryType == "MANUAL_NOTE" && entry.Description == "initial note");
            var idempotency = await context.IdempotencyRecords.SingleAsync(record => record.IdempotencyKey == command.IdempotencyKey);
            Assert.Equal(201, idempotency.ResponseStatus);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first.Resource),
                System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<ServiceOrderCreatedDto>(
                    idempotency.ResponseBody!, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))));
            var incompleteCompletion = await Assert.ThrowsAsync<PostgresException>(() =>
                context.Database.ExecuteSqlRawAsync(
                    "UPDATE idempotency_record SET response_body = NULL WHERE id = {0}", idempotency.Id));
            Assert.Equal("23514", incompleteCompletion.SqlState);
            Assert.Equal("ck_idempotency_record_completion_shape", incompleteCompletion.ConstraintName);
            Assert.Equal("CREATED", first.Resource.Status);
            var reusedKey = await Assert.ThrowsAsync<ServiceOrderCreationException>(() => repository.CreateAsync(
                command with { InitialNote = "different note" }, actor));
            Assert.Equal("idempotency_key_reused", reusedKey.Code);
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync());

            var retryKey = Guid.NewGuid();
            var retryCommand = command with { InitialNote = "   ", IdempotencyKey = retryKey };
            await InstallFailureTriggerAsync(context, "service_order_history", "fail_creation_history");
            var historyFailure = await Assert.ThrowsAsync<DbUpdateException>(() => repository.CreateAsync(retryCommand, actor));
            Assert.IsType<PostgresException>(historyFailure.InnerException);
            context.ChangeTracker.Clear();
            Assert.Equal(1, await context.ServiceOrders.CountAsync());
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(2, await context.Shops.Where(shop => shop.Id == seed.ShopId).Select(shop => shop.NextServiceOrderDisplayNumber).SingleAsync());
            Assert.False(await context.IdempotencyRecords.AnyAsync(record => record.IdempotencyKey == retryKey));
            await DropFailureTriggerAsync(context, "service_order_history", "fail_creation_history");

            var retried = await repository.CreateAsync(retryCommand, actor);
            Assert.Equal(2, retried.Resource.DisplayNumber);
            Assert.Equal(2, await context.ServiceOrders.CountAsync());
            Assert.Equal(3, await context.ServiceOrderHistory.CountAsync());
            Assert.DoesNotContain(retried.Resource.History, entry => entry.EntryType == "MANUAL_NOTE");

            var eventFailureKey = Guid.NewGuid();
            await InstallFailureTriggerAsync(context, "service_order_event", "fail_creation_event");
            var eventFailure = await Assert.ThrowsAsync<DbUpdateException>(() => repository.CreateAsync(
                retryCommand with { IdempotencyKey = eventFailureKey }, actor));
            Assert.IsType<PostgresException>(eventFailure.InnerException);
            context.ChangeTracker.Clear();
            Assert.Equal(2, await context.ServiceOrders.CountAsync());
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(3, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(3, await context.Shops.Where(shop => shop.Id == seed.ShopId).Select(shop => shop.NextServiceOrderDisplayNumber).SingleAsync());
            Assert.False(await context.IdempotencyRecords.AnyAsync(record => record.IdempotencyKey == eventFailureKey));
            await DropFailureTriggerAsync(context, "service_order_event", "fail_creation_event");

            context.ChangeTracker.Clear();
            await using var firstConcurrentContext = new PcHouseStoreDbContext(options);
            await using var secondConcurrentContext = new PcHouseStoreDbContext(options);
            var firstConcurrentRepository = NewRepository(firstConcurrentContext, session);
            var secondConcurrentRepository = NewRepository(secondConcurrentContext, session);
            var concurrentCommand = command with { InitialNote = null, IdempotencyKey = Guid.NewGuid() };
            var concurrentResults = await Task.WhenAll(
                firstConcurrentRepository.CreateAsync(concurrentCommand, actor),
                secondConcurrentRepository.CreateAsync(concurrentCommand, actor));
            Assert.Equal(201, concurrentResults[0].StatusCode);
            Assert.Equal(concurrentResults[0].StatusCode, concurrentResults[1].StatusCode);
            Assert.Equal(concurrentResults[0].Resource.Id, concurrentResults[1].Resource.Id);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(concurrentResults[0].Resource),
                System.Text.Json.JsonSerializer.Serialize(concurrentResults[1].Resource));
            Assert.Equal(3, await context.ServiceOrders.CountAsync());
            Assert.Equal(3, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(4, await context.ServiceOrderHistory.CountAsync());
            Assert.Single(concurrentResults[0].Resource.History);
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
    public async Task StartWorkAsync_TransitionsAtomicallyWritesEventAndHistoryAndReplaysWithoutDuplicates()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_start_work_{Guid.NewGuid():N}";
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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Start Actor", "EMPLOYEE");
            var createCommand = new CreateServiceOrderCommand(seed.CustomerId, seed.DeviceId, null, [seed.FaultId],
                [new ServiceOrderCreationLine(seed.CatalogItemId, 1)], null, null, null, Guid.NewGuid());
            var created = await NewRepository(context, session).CreateAsync(createCommand, actor);
            var orderId = long.Parse(created.Resource.Id);
            var historyRepository = new ServiceOrderHistoryRepository(context, new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var repository = new ServiceOrderStartWorkRepository(context, historyRepository, session, TimeProvider.System);
            var command = new StartServiceOrderWorkCommand(orderId, null, Guid.NewGuid());

            await InstallFailureTriggerAsync(context, "service_order_history", "fail_start_work_history");
            await Assert.ThrowsAsync<DbUpdateException>(() => repository.StartAsync(command, actor));
            context.ChangeTracker.Clear();
            Assert.Equal("CREATED", await context.ServiceOrders.Where(order => order.Id == orderId).Select(order => order.Status).SingleAsync());
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(1, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));
            Assert.False(await context.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM idempotency_record WHERE idempotency_key = {command.IdempotencyKey}").SingleAsync() > 0);
            await DropFailureTriggerAsync(context, "service_order_history", "fail_start_work_history");

            var first = await repository.StartAsync(command, actor);
            var replay = await repository.StartAsync(command, actor);
            Assert.Equal(200, first.StatusCode);
            Assert.Equal(first.StatusCode, replay.StatusCode);
            Assert.Equal(first.Resource, replay.Resource);
            Assert.Equal(orderId.ToString(), first.Resource.Id);
            Assert.Equal(created.Resource.DisplayNumber, first.Resource.DisplayNumber);
            Assert.Equal("CREATED", first.Resource.PreviousStatus);
            Assert.Equal("IN_PROGRESS", first.Resource.Status);
            Assert.Null(first.Resource.TechnicalOutcome);
            var startEvent = await context.ServiceOrderEvents.SingleAsync(orderEvent =>
                orderEvent.ServiceOrderId == orderId && orderEvent.EventType == "SERVICE_ORDER_STARTED");
            var startHistory = await context.ServiceOrderHistory.SingleAsync(entry =>
                entry.ServiceOrderId == orderId && entry.ServiceOrderEventId == startEvent.Id);
            Assert.Equal("Verified Start Actor", first.Resource.UpdatedBy.Name);
            Assert.Equal(seed.EmployeeId.ToString(), first.Resource.UpdatedBy.Id);
            Assert.Equal(startEvent.OccurredAt, first.Resource.UpdatedAt);
            Assert.Equal(startEvent.Id.ToString(), first.Resource.Event.Id);
            Assert.Equal("SERVICE_ORDER_STARTED", first.Resource.Event.EventType);
            Assert.Equal(startEvent.OccurredAt, first.Resource.Event.OccurredAt);
            Assert.Equal(startHistory.Id.ToString(), first.Resource.Note.Id);
            Assert.Equal("Work started by Verified Start Actor.", first.Resource.Note.Text);
            Assert.Equal(startHistory.CreatedAt, first.Resource.Note.CreatedAt);
            Assert.Equal("IN_PROGRESS", await context.ServiceOrders.Where(order => order.Id == orderId).Select(order => order.Status).SingleAsync());
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal("STATUS_CHANGE", startHistory.EntryType);
            Assert.Equal("Verified Start Actor", startHistory.EmployeeNameSnapshot);

            var differentKey = await Assert.ThrowsAsync<ServiceOrderStartWorkException>(() =>
                repository.StartAsync(command with { IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal(409, differentKey.StatusCode);
            Assert.Equal("service_order_start_work_conflict", differentKey.Code);
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));

            var secondCreated = await NewRepository(context, session).CreateAsync(
                createCommand with { IdempotencyKey = Guid.NewGuid() }, actor);
            var secondOrderId = long.Parse(secondCreated.Resource.Id);
            var reusedForAnotherOrder = await Assert.ThrowsAsync<ServiceOrderStartWorkException>(() =>
                repository.StartAsync(
                    new StartServiceOrderWorkCommand(secondOrderId, null, command.IdempotencyKey),
                    actor));
            Assert.Equal(409, reusedForAnotherOrder.StatusCode);
            Assert.Equal("idempotency_key_reused", reusedForAnotherOrder.Code);
            Assert.Equal("CREATED", await context.ServiceOrders
                .Where(order => order.Id == secondOrderId)
                .Select(order => order.Status)
                .SingleAsync());
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == secondOrderId));
            Assert.Equal(1, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == secondOrderId));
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
    public async Task DiagnosisAsync_AppendsImmutableEventAndHistoryAtomicallyAndReplaysWithoutDuplicates()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_diagnosis_{Guid.NewGuid():N}";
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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Diagnosis Actor", "EMPLOYEE");
            var createCommand = new CreateServiceOrderCommand(seed.CustomerId, seed.DeviceId, null, [seed.FaultId],
                [new ServiceOrderCreationLine(seed.CatalogItemId, 1)], null, null, null, Guid.NewGuid());
            var created = await NewRepository(context, session).CreateAsync(createCommand, actor);
            var orderId = long.Parse(created.Resource.Id);
            var historyRepository = new ServiceOrderHistoryRepository(context, new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var startRepository = new ServiceOrderStartWorkRepository(context, historyRepository, session, TimeProvider.System);
            await startRepository.StartAsync(new StartServiceOrderWorkCommand(orderId, null, Guid.NewGuid()), actor);
            var repository = new ServiceOrderDiagnosisRepository(context, historyRepository, session, TimeProvider.System);
            var command = new RecordServiceOrderDiagnosisCommand(orderId, null, "HDD health is degraded.", Guid.NewGuid());

            await InstallFailureTriggerAsync(context, "service_order_history", "fail_diagnosis_history");
            var historyFailure = await Assert.ThrowsAsync<DbUpdateException>(() => repository.RecordAsync(command, actor));
            Assert.IsType<PostgresException>(historyFailure.InnerException);
            context.ChangeTracker.Clear();
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));
            Assert.False(await context.IdempotencyRecords.AnyAsync(record => record.IdempotencyKey == command.IdempotencyKey));
            await DropFailureTriggerAsync(context, "service_order_history", "fail_diagnosis_history");

            var first = await repository.RecordAsync(command, actor);
            var replay = await repository.RecordAsync(command, actor);
            Assert.Equal(201, first.StatusCode);
            Assert.Equal(first.Resource, replay.Resource);
            Assert.Equal("SERVICE_ORDER_DIAGNOSIS_RECORDED", first.Resource.EventType);
            Assert.Equal("HDD health is degraded.", first.Resource.Description);
            Assert.Equal("Diagnosis recorded by Verified Diagnosis Actor.", first.Resource.Note.Text);
            Assert.Equal(3, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(3, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));
            var diagnosisEvent = await context.ServiceOrderEvents.SingleAsync(orderEvent =>
                orderEvent.ServiceOrderId == orderId && orderEvent.EventType == "SERVICE_ORDER_DIAGNOSIS_RECORDED");
            var diagnosisHistory = await context.ServiceOrderHistory.SingleAsync(entry =>
                entry.ServiceOrderId == orderId && entry.ServiceOrderEventId == diagnosisEvent.Id);
            Assert.Equal("DIAGNOSIS", diagnosisHistory.EntryType);
            Assert.Equal(first.Resource.Note.Id, diagnosisHistory.Id.ToString());
            Assert.Equal("Diagnosis recorded by Verified Diagnosis Actor.", diagnosisHistory.Description);

            var reusedKey = await Assert.ThrowsAsync<ServiceOrderDiagnosisException>(() => repository.RecordAsync(
                command with { Description = "Different diagnosis." }, actor));
            Assert.Equal(409, reusedKey.StatusCode);
            Assert.Equal("idempotency_key_reused", reusedKey.Code);
            var reusedForAnotherOrder = await Assert.ThrowsAsync<ServiceOrderDiagnosisException>(() =>
                repository.RecordAsync(command with { ServiceOrderId = orderId + 999 }, actor));
            Assert.Equal(409, reusedForAnotherOrder.StatusCode);
            Assert.Equal("idempotency_key_reused", reusedForAnotherOrder.Code);

            await using var firstConcurrentContext = new PcHouseStoreDbContext(options);
            await using var secondConcurrentContext = new PcHouseStoreDbContext(options);
            var firstConcurrentHistory = new ServiceOrderHistoryRepository(firstConcurrentContext,
                new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var secondConcurrentHistory = new ServiceOrderHistoryRepository(secondConcurrentContext,
                new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var concurrentCommand = command with { Description = "Power supply voltage is unstable.", IdempotencyKey = Guid.NewGuid() };
            var concurrentResults = await Task.WhenAll(
                new ServiceOrderDiagnosisRepository(firstConcurrentContext, firstConcurrentHistory, session, TimeProvider.System)
                    .RecordAsync(concurrentCommand, actor),
                new ServiceOrderDiagnosisRepository(secondConcurrentContext, secondConcurrentHistory, session, TimeProvider.System)
                    .RecordAsync(concurrentCommand, actor));
            Assert.Equal(concurrentResults[0].Resource, concurrentResults[1].Resource);
            Assert.Equal(4, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(4, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));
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
    public async Task MarkNotFixedAsync_TransitionsAtomicallyWritesEventAndHistoryAndReplaysWithoutDuplicates()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_mark_not_fixed_{Guid.NewGuid():N}";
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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Not Fixed Actor", "EMPLOYEE");
            var createCommand = new CreateServiceOrderCommand(seed.CustomerId, seed.DeviceId, null, [seed.FaultId],
                [new ServiceOrderCreationLine(seed.CatalogItemId, 1)], null, null, null, Guid.NewGuid());
            var created = await NewRepository(context, session).CreateAsync(createCommand, actor);
            var orderId = long.Parse(created.Resource.Id);
            var historyRepository = new ServiceOrderHistoryRepository(context, new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var startRepository = new ServiceOrderStartWorkRepository(context, historyRepository, session, TimeProvider.System);
            await startRepository.StartAsync(new StartServiceOrderWorkCommand(orderId, null, Guid.NewGuid()), actor);
            var repository = new ServiceOrderMarkNotFixedRepository(context, historyRepository, session, TimeProvider.System);
            var command = new MarkServiceOrderNotFixedCommand(orderId, null, Guid.NewGuid());

            await InstallFailureTriggerAsync(context, "service_order_history", "fail_mark_not_fixed_history");
            var historyFailure = await Assert.ThrowsAsync<DbUpdateException>(() => repository.MarkNotFixedAsync(command, actor));
            Assert.IsType<PostgresException>(historyFailure.InnerException);
            context.ChangeTracker.Clear();
            var unchanged = await context.ServiceOrders.SingleAsync(order => order.Id == orderId);
            Assert.Equal("IN_PROGRESS", unchanged.Status);
            Assert.Null(unchanged.TechnicalOutcome);
            Assert.Equal(2, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));
            Assert.False(await context.IdempotencyRecords.AnyAsync(record => record.IdempotencyKey == command.IdempotencyKey));
            await DropFailureTriggerAsync(context, "service_order_history", "fail_mark_not_fixed_history");

            var first = await repository.MarkNotFixedAsync(command, actor);
            var replay = await repository.MarkNotFixedAsync(command, actor);
            Assert.Equal(200, first.StatusCode);
            Assert.Equal(first.Resource, replay.Resource);
            Assert.Equal("NOT_FIXED", first.Resource.Status);
            Assert.Equal("NOT_FIXED", first.Resource.TechnicalOutcome);
            var updated = await context.ServiceOrders.SingleAsync(order => order.Id == orderId);
            Assert.Equal("NOT_FIXED", updated.Status);
            Assert.Equal("NOT_FIXED", updated.TechnicalOutcome);
            Assert.Equal(3, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(3, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));
            var transitionEvent = await context.ServiceOrderEvents.SingleAsync(orderEvent =>
                orderEvent.ServiceOrderId == orderId && orderEvent.EventType == "SERVICE_ORDER_MARKED_NOT_FIXED");
            Assert.Equal("IN_PROGRESS", transitionEvent.FromStatus);
            Assert.Equal("NOT_FIXED", transitionEvent.ToStatus);
            var transitionHistory = await context.ServiceOrderHistory.SingleAsync(entry =>
                entry.ServiceOrderId == orderId && entry.ServiceOrderEventId == transitionEvent.Id);
            Assert.Equal("STATUS_CHANGE", transitionHistory.EntryType);
            Assert.Equal("Verified Not Fixed Actor", transitionHistory.EmployeeNameSnapshot);

            var distinctKey = await Assert.ThrowsAsync<ServiceOrderMarkNotFixedException>(() =>
                repository.MarkNotFixedAsync(command with { IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal(409, distinctKey.StatusCode);
            Assert.Equal("service_order_status_conflict", distinctKey.Code);
            Assert.Equal(3, await context.ServiceOrderEvents.CountAsync(orderEvent => orderEvent.ServiceOrderId == orderId));
            Assert.Equal(3, await context.ServiceOrderHistory.CountAsync(entry => entry.ServiceOrderId == orderId));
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
    public async Task FinancialDetailsRepository_ReturnsOnlyTransactionsForTheRequestedShopOrder()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_order_financial_details_{Guid.NewGuid():N}";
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
            var otherShop = new ShopRecord { CompanyId = seed.CompanyId, Code = "OTHER", Name = "Other Shop", IsActive = true };
            context.Shops.Add(otherShop);
            await context.SaveChangesAsync();

            var actor = new ValidatedEmployee(seed.EmployeeId, "Financial Details Actor", "EMPLOYEE");
            var command = new CreateServiceOrderCommand(seed.CustomerId, seed.DeviceId, null, [seed.FaultId],
                [new ServiceOrderCreationLine(seed.CatalogItemId, 1)], null, null, null, Guid.NewGuid());
            var firstOrder = await NewRepository(context, new TestShopSession(seed.CompanyId, seed.ShopId)).CreateAsync(command, actor);
            var otherOrder = await NewRepository(context, new TestShopSession(seed.CompanyId, otherShop.Id))
                .CreateAsync(command with { IdempotencyKey = Guid.NewGuid() }, actor);

            var cashMethod = await context.PaymentMethods.SingleAsync(method => method.Code == "CASH");
            context.ShopPaymentMethods.AddRange(
                new ShopPaymentMethodRecord { ShopId = seed.ShopId, PaymentMethodId = cashMethod.Id, Enabled = true },
                new ShopPaymentMethodRecord { ShopId = otherShop.Id, PaymentMethodId = cashMethod.Id, Enabled = true });
            await context.SaveChangesAsync();

            var firstPayment = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                ServiceOrderId = long.Parse(firstOrder.Resource.Id),
                Kind = "PAYMENT",
                AmountApplied = 20m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            var otherPayment = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = otherShop.Id,
                EmployeeId = seed.EmployeeId,
                ServiceOrderId = long.Parse(otherOrder.Resource.Id),
                Kind = "PAYMENT",
                AmountApplied = 30m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var paymentUnitOfWork = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.AddRange(firstPayment, otherPayment);
                await context.SaveChangesAsync();
                context.PaymentAllocations.AddRange(
                    new PaymentAllocationRecord { PaymentTransactionId = firstPayment.Id, PaymentMethodId = cashMethod.Id, AmountApplied = 20m, AmountTendered = 20m, ChangeAmount = 0m },
                    new PaymentAllocationRecord { PaymentTransactionId = otherPayment.Id, PaymentMethodId = cashMethod.Id, AmountApplied = 30m, AmountTendered = 30m, ChangeAmount = 0m });
                await context.SaveChangesAsync();

                firstPayment.Status = "SETTLED";
                firstPayment.SettledAt = DateTime.UtcNow;
                otherPayment.Status = "SETTLED";
                otherPayment.SettledAt = DateTime.UtcNow;
                await context.SaveChangesAsync();
                await paymentUnitOfWork.CommitAsync();
            }
            context.ChangeTracker.Clear();

            var repository = new ServiceOrderFinancialDetailsRepository(context);
            var details = await repository.GetAsync(seed.CompanyId, seed.ShopId, long.Parse(firstOrder.Resource.Id));

            Assert.NotNull(details);
            var transaction = Assert.Single(details!.Transactions);
            Assert.Equal(firstPayment.Id.ToString(), transaction.Id);
            Assert.Equal(20m, details.SettledPaymentsTotal);
            Assert.Equal("CASH", Assert.Single(transaction.Allocations).PaymentMethodCode);
            Assert.Null(await repository.GetAsync(seed.CompanyId, otherShop.Id, long.Parse(firstOrder.Resource.Id)));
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
        var company = new CompanyRecord { Name = "Creation Test", Address = "Test", ContactOne = "Test", IsActive = true };
        context.Companies.Add(company);
        await context.SaveChangesAsync();
        var shop = new ShopRecord { CompanyId = company.Id, Code = "CREATE", Name = "Create Shop", IsActive = true };
        var person = new PersonRecord { CompanyId = company.Id, FirstName = "Test", LastName = "Customer", ContactNo = "+353000000000" };
        var employee = new EmployeeRecord { CompanyId = company.Id, EmployeeCode = "employee", PasswordHash = "unused", IsActive = true, CreatedAt = now, UpdatedAt = now };
        context.AddRange(shop, person, employee);
        await context.SaveChangesAsync();
        var customer = new CustomerRecord { CompanyId = company.Id, PersonId = person.Id, PhoneE164 = "+353000000000", IsActive = true, CreatedAt = now, UpdatedAt = now };
        var device = new DeviceRecord { CompanyId = company.Id, Brand = "Test", Model = "Laptop", SerialNumber = "SO-CREATE-DEVICE", IsActive = true };
        var fault = new FaultRecord { CompanyId = company.Id, SequenceNumber = 1, Code = "TEST", Description = "Broken screen", IsActive = true, CreatedAt = now, UpdatedAt = now };
        var service = new CatalogItemRecord { CompanyId = company.Id, Kind = "SERVICE", Name = "Repair", ListPrice = 50m, ServiceDescription = "Repair service", IsActive = true, CreatedAt = now, UpdatedAt = now };
        context.AddRange(customer, device, fault, service);
        await context.SaveChangesAsync();
        return new Seed(company.Id, shop.Id, customer.Id, device.Id, fault.Id, service.Id, employee.Id);
    }

    private static ServiceOrderCreationRepository NewRepository(PcHouseStoreDbContext context, IShopSessionContext session) =>
        new(context, new ServiceOrderHistoryRepository(context, new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider())),
            session, TimeProvider.System);

    private static async Task InstallFailureTriggerAsync(PcHouseStoreDbContext context, string table, string trigger)
    {
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"""
            CREATE FUNCTION {trigger}() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'injected creation persistence failure'; END;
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

    private sealed record Seed(long CompanyId, long ShopId, long CustomerId, long DeviceId, long FaultId, long CatalogItemId, long EmployeeId);
    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
