using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Parts;
using PcHouseStore.Application.ServiceOrders.Pickup;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderPickupPersistenceTests
{
    [PostgreSqlFact]
    public async Task NotFixedPickup_ConsumesAdditionalUsageReleasesRemainderAndReplaysAtomically()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_pickup_not_fixed_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            await using var context = await CreateContextAsync(baseConnectionString, schema);
            var seed = await SeedAsync(context);
            var history = new TestHistoryRepository(context);
            var shopSession = new TestShopSession(seed.CompanyId, seed.ShopId);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Pickup Employee", "EMPLOYEE");
            var parts = new ServicePartRequirementRepository(context, history, shopSession, TimeProvider.System);

            var requirement = await parts.CreateAsync(
                new CreateServicePartRequirementCommand(seed.ServiceOrderId, seed.ServiceOrderItemId, 4, true, null, Guid.NewGuid()),
                actor);
            var reserved = await parts.ReserveAsync(
                new ReserveServicePartCommand(seed.ServiceOrderId, long.Parse(requirement.RequirementId), 4, null, Guid.NewGuid()),
                actor);
            Assert.Equal(4, reserved.ReservedQuantity);
            var lineId = await context.InventoryReservationLines
                .Where(x => x.ServiceOrderId == seed.ServiceOrderId)
                .Select(x => x.Id)
                .SingleAsync();

            var order = await context.ServiceOrders.SingleAsync(x => x.Id == seed.ServiceOrderId);
            order.Status = "IN_PROGRESS";
            await context.SaveChangesAsync();
            await parts.ConsumeAsync(
                new ConsumeServicePartCommand(seed.ServiceOrderId, long.Parse(requirement.RequirementId), lineId, 1, null, Guid.NewGuid()),
                actor);

            order.Status = "NOT_FIXED";
            order.TechnicalOutcome = "NOT_FIXED";
            await context.SaveChangesAsync();

            var repository = new ServiceOrderPickupRepository(context, history, shopSession, TimeProvider.System);
            var preview = await repository.GetPreviewAsync(seed.ServiceOrderId, seed.CompanyId, seed.ShopId);
            Assert.Equal("Test Customer", preview.CustomerName);
            Assert.Single(preview.ActiveReservations);
            Assert.Equal(lineId.ToString(), preview.ActiveReservations[0].ReservationLineId);
            Assert.Equal(3, preview.ActiveReservations[0].RemainingActiveReservedQuantity);

            var command = new PickUpServiceOrderCommand(
                seed.ServiceOrderId, [new ServiceOrderPickupPartUsage(lineId, 1)], null, Guid.NewGuid());
            var result = await repository.PickUpAsync(command, actor);
            Assert.Equal("NOT_FIXED", result.PreviousStatus);
            Assert.Equal("PICKED", result.Status);
            Assert.Equal("NOT_FIXED", result.TechnicalOutcome);
            Assert.Single(result.Parts);
            Assert.Equal(1, result.Parts[0].UsedQuantity);
            Assert.Equal(2, result.Parts[0].ReleasedQuantity);

            var replay = await repository.PickUpAsync(command, actor);
            Assert.Equal(result.ServiceOrderId, replay.ServiceOrderId);
            Assert.Equal(result.Status, replay.Status);
            Assert.Equal(result.PickedAtUtc, replay.PickedAtUtc);
            Assert.Equal(result.Parts[0].UsedQuantity, replay.Parts[0].UsedQuantity);

            await context.Entry(order).ReloadAsync();
            var line = await context.InventoryReservationLines.SingleAsync(x => x.Id == lineId);
            var inventory = await context.ShopInventories.SingleAsync(x => x.Id == seed.ShopInventoryId);
            await context.Entry(inventory).ReloadAsync();

            Assert.Equal("PICKED", order.Status);
            Assert.Equal("NOT_FIXED", order.TechnicalOutcome);
            Assert.NotNull(order.PickedAt);
            Assert.Equal(80m, order.BalanceDue);
            Assert.Equal(2, line.QuantityConsumed);
            Assert.Equal(2, line.QuantityReleased);
            Assert.Equal(3, inventory.QuantityOnHand);
            Assert.Equal(0, inventory.QuantityReserved);
            Assert.Equal(2, await context.InventoryMovements.CountAsync(x => x.MovementKind == "SERVICE_CONSUMPTION"));
            Assert.Equal(-2, await context.InventoryMovements
                .Where(x => x.MovementKind == "SERVICE_CONSUMPTION")
                .SumAsync(x => x.QuantityDelta));
            Assert.Equal(4, await context.ServiceOrderEvents.CountAsync());
            Assert.Equal(4, await context.ServiceOrderHistory.CountAsync());
            var pickupEvent = await context.ServiceOrderEvents.SingleAsync(x => x.EventType == "SERVICE_ORDER_PICKED_UP");
            Assert.Equal(seed.EmployeeId, pickupEvent.EmployeeId);
            Assert.Contains("Parts used:", pickupEvent.Description);
            Assert.Contains("Parts released:", pickupEvent.Description);
            Assert.Equal(4, await context.IdempotencyRecords.CountAsync());
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task FixedPickup_DoesNotConsumeOrReleaseReservationsAndDoesNotRequireFinancialSettlement()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_pickup_fixed_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);
        try
        {
            await using var context = await CreateContextAsync(baseConnectionString, schema);
            var seed = await SeedAsync(context);
            var history = new TestHistoryRepository(context);
            var shopSession = new TestShopSession(seed.CompanyId, seed.ShopId);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Pickup Employee", "EMPLOYEE");
            var parts = new ServicePartRequirementRepository(context, history, shopSession, TimeProvider.System);

            var requirement = await parts.CreateAsync(
                new CreateServicePartRequirementCommand(seed.ServiceOrderId, seed.ServiceOrderItemId, 3, true, null, Guid.NewGuid()),
                actor);
            await parts.ReserveAsync(
                new ReserveServicePartCommand(seed.ServiceOrderId, long.Parse(requirement.RequirementId), 3, null, Guid.NewGuid()),
                actor);

            var order = await context.ServiceOrders.SingleAsync(x => x.Id == seed.ServiceOrderId);
            order.Status = "FIXED";
            order.TechnicalOutcome = "FIXED";
            await context.SaveChangesAsync();

            var repository = new ServiceOrderPickupRepository(context, history, shopSession, TimeProvider.System);
            var preview = await repository.GetPreviewAsync(seed.ServiceOrderId, seed.CompanyId, seed.ShopId);
            Assert.Single(preview.ActiveReservations);
            Assert.Equal(3, preview.ActiveReservations[0].RemainingActiveReservedQuantity);

            var result = await repository.PickUpAsync(
                new PickUpServiceOrderCommand(seed.ServiceOrderId, [], null, Guid.NewGuid()), actor);

            await context.Entry(order).ReloadAsync();
            var line = await context.InventoryReservationLines.SingleAsync();
            var inventory = await context.ShopInventories.SingleAsync();
            await context.Entry(inventory).ReloadAsync();

            Assert.Equal("PICKED", result.Status);
            Assert.Equal("FIXED", result.TechnicalOutcome);
            Assert.Equal("PICKED", order.Status);
            Assert.Equal("FIXED", order.TechnicalOutcome);
            Assert.Equal(80m, order.BalanceDue);
            Assert.Equal(0, line.QuantityConsumed);
            Assert.Equal(0, line.QuantityReleased);
            Assert.Equal(5, inventory.QuantityOnHand);
            Assert.Equal(3, inventory.QuantityReserved);
            Assert.Empty(await context.InventoryMovements.Where(x => x.MovementKind == "SERVICE_CONSUMPTION").ToListAsync());
            Assert.Equal(1, await context.ServiceOrderEvents.CountAsync(x => x.EventType == "SERVICE_ORDER_PICKED_UP"));
            Assert.Equal(3, await context.ServiceOrderHistory.CountAsync());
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

    private static async Task<PcHouseStoreDbContext> CreateContextAsync(string baseConnectionString, string schema)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            SearchPath = schema
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        var context = new PcHouseStoreDbContext(options);
        await context.Database.MigrateAsync();
        return context;
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Pickup Test Company",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "PICKUP",
            Name = "Pickup Shop",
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
            EmployeeCode = "pickup-employee",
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
            SerialNumber = "PICKUP-DEVICE",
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

        var item = new ServiceOrderItemRecord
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
        context.ServiceOrderItems.Add(item);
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
                Reason = "Initial Pickup test receipt"
            });
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        return new Seed(company.Id, shop.Id, employee.Id, order.Id, item.Id, inventory.Id);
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
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> IsOrderInActiveShopAsync(
            long serviceOrderId, long companyId, long shopId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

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
        long CompanyId, long ShopId, long EmployeeId, long ServiceOrderId, long ServiceOrderItemId, long ShopInventoryId);
}
