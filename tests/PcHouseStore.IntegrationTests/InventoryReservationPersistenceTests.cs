using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class InventoryReservationPersistenceTests
{
    [Fact]
    public void ReservationModel_MapsServiceOrderProductAndInventoryScope()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;
        using var context = new PcHouseStoreDbContext(options);

        var reservation = context.Model.FindEntityType(typeof(InventoryReservationRecord));
        Assert.NotNull(reservation);
        Assert.Equal("inventory_reservation", reservation!.GetTableName());
        Assert.Contains(reservation.GetKeys(), key =>
            key.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "Id", "ShopId", "CompanyId" }));
        Assert.Contains(reservation.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SaleRecord) &&
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "SaleId", "ShopId", "CompanyId" }));
        Assert.Contains(reservation.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceOrderRecord) &&
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "ServiceOrderId", "CompanyId" }));

        var line = context.Model.FindEntityType(typeof(InventoryReservationLineRecord));
        Assert.NotNull(line);
        Assert.Equal("inventory_reservation_line", line!.GetTableName());
        Assert.Contains(line.GetKeys(), key =>
            key.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "Id", "ShopInventoryId", "ShopId", "CompanyId", "ProductCatalogItemId" }));
        Assert.Contains(line.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceOrderItemRecord) &&
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    "ServiceOrderItemId", "ServiceOrderId", "CompanyId", "ProductCatalogItemId", "SourceItemType"
                }));

        var movement = context.Model.FindEntityType(typeof(InventoryMovementRecord));
        Assert.NotNull(movement);
        Assert.True(movement!.FindProperty(nameof(InventoryMovementRecord.InventoryReservationLineId))!.IsNullable);
        Assert.Contains(movement.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(InventoryReservationLineRecord));
        Assert.Contains(movement.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SaleRecord) &&
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "SaleId", "ShopId", "CompanyId" }));
        Assert.Contains(movement.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SaleItemRecord) &&
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "SaleItemId", "SaleId", "CompanyId" }));

        var orderItem = context.Model.FindEntityType(typeof(ServiceOrderItemRecord));
        Assert.Contains(orderItem!.GetKeys(), key =>
            key.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "Id", "ServiceOrderId", "CompanyId", "CatalogItemId", "ItemType" }));
    }

    [PostgreSqlFact]
    public async Task ReservationMigration_PersistsPartialReserveReleaseAndConsumptionWithReconciledCounters()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_reservation_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                var reservation = new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    ServiceOrderId = seed.ServiceOrderId,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = DateTime.UtcNow,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(reservation);
                await context.SaveChangesAsync();

                var line = new InventoryReservationLineRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    ServiceOrderId = seed.ServiceOrderId,
                    ReservationId = reservation.Id,
                    ServiceOrderItemId = seed.ServiceOrderItemId,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    ShopInventoryId = seed.ShopInventoryId,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 7,
                    QuantityReserved = 5
                };
                context.InventoryReservationLines.Add(line);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();

                Assert.Equal("ACTIVE", reservation.Status);
                Assert.Equal(5, await ScalarIntAsync(context, "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            }

            var sourceMutation = await Assert.ThrowsAsync<PostgresException>(() =>
                context.Database.ExecuteSqlRawAsync(
                    "UPDATE service_order_item SET quantity = quantity + 1 WHERE id = {0}",
                    seed.ServiceOrderItemId));
            Assert.Equal("55000", sourceMutation.SqlState);

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                var invalidReservation = new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    ServiceOrderId = seed.ServiceOrderId,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = DateTime.UtcNow,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(invalidReservation);
                await context.SaveChangesAsync();
                context.InventoryReservationLines.Add(new InventoryReservationLineRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    ServiceOrderId = seed.ServiceOrderId,
                    ReservationId = invalidReservation.Id,
                    ServiceOrderItemId = seed.ServiceOrderItemId,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    ShopInventoryId = seed.ShopInventoryId,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 5,
                    QuantityReserved = 5
                });

                var overCommit = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                var postgresException = Assert.IsType<PostgresException>(overCommit.InnerException);
                Assert.Equal("ck_inventory_reservation_line_source_quantity", postgresException.ConstraintName);
                await transaction.RollbackAsync();
            }

            context.ChangeTracker.Clear();
            Assert.Equal(5, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            var reservationLine = await context.InventoryReservationLines.SingleAsync();
            var movementCountBeforeRelease = await context.InventoryMovements.CountAsync();
            reservationLine.QuantityReleased = 5;
            await context.SaveChangesAsync();

            Assert.Equal(0, await ScalarIntAsync(context, "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(5, await ScalarIntAsync(context, "SELECT quantity_on_hand FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(movementCountBeforeRelease, await context.InventoryMovements.CountAsync());
            Assert.Equal("RELEASED", await context.InventoryReservations.Select(item => item.Status).SingleAsync());

            var nextReservation = new InventoryReservationRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                ServiceOrderId = seed.ServiceOrderId,
                CreatedByEmployeeId = seed.EmployeeId,
                CreatedAt = DateTime.UtcNow,
                Status = "ACTIVE"
            };
            var nextLine = new InventoryReservationLineRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                ServiceOrderId = seed.ServiceOrderId,
                ReservationId = 0,
                ServiceOrderItemId = seed.ServiceOrderItemId,
                ProductCatalogItemId = seed.ProductCatalogItemId,
                ShopInventoryId = seed.ShopInventoryId,
                SourceItemType = "PRODUCT",
                QuantityRequested = 3,
                QuantityReserved = 3
            };
            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                context.InventoryReservations.Add(nextReservation);
                await context.SaveChangesAsync();
                nextLine.ReservationId = nextReservation.Id;
                context.InventoryReservationLines.Add(nextLine);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                nextLine.QuantityConsumed = 2;
                var inventory = await context.ShopInventories.SingleAsync(item => item.Id == seed.ShopInventoryId);
                inventory.QuantityOnHand -= 2;
                context.InventoryMovements.Add(new InventoryMovementRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    ShopInventoryId = seed.ShopInventoryId,
                    InventoryReservationLineId = nextLine.Id,
                    QuantityDelta = -2,
                    MovementKind = "SERVICE_CONSUMPTION",
                    EmployeeId = seed.EmployeeId,
                    OccurredAt = DateTime.UtcNow,
                    Reason = "Reserved ServiceOrder part consumed"
                });
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            Assert.Equal(1, await ScalarIntAsync(context, "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(3, await ScalarIntAsync(context, "SELECT quantity_on_hand FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal("PARTIALLY_CONSUMED", await context.InventoryReservations
                .Where(item => item.Id == nextReservation.Id).Select(item => item.Status).SingleAsync());

            nextLine.QuantityReleased = 1;
            await context.SaveChangesAsync();
            Assert.Equal(0, await ScalarIntAsync(context, "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal("CONSUMED", await context.InventoryReservations
                .Where(item => item.Id == nextReservation.Id).Select(item => item.Status).SingleAsync());
            Assert.Equal(3, await ScalarIntAsync(context,
                "SELECT COALESCE(SUM(quantity_delta), 0) FROM inventory_movement WHERE shop_inventory_id = " + seed.ShopInventoryId));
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
    public async Task PartRequirement_CanBeUpdatedButCannotUnderstateCommittedStockOrCancelActiveReservations()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_part_requirement_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);

            var requirement = new ServicePartRequirementRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                ServiceOrderId = seed.ServiceOrderId,
                ServiceOrderItemId = seed.ServiceOrderItemId,
                ProductCatalogItemId = seed.ProductCatalogItemId,
                SourceItemType = "PRODUCT",
                RequiredQuantity = 4,
                BlocksWork = true,
                Status = "OPEN",
                CreatedByEmployeeId = seed.EmployeeId,
                CreatedAt = DateTime.UtcNow
            };
            context.ServicePartRequirements.Add(requirement);
            await context.SaveChangesAsync();

            requirement.RequiredQuantity = 6;
            requirement.BlocksWork = false;
            await context.SaveChangesAsync();

            await using var reservationTransaction = await context.Database.BeginTransactionAsync();
            var reservation = new InventoryReservationRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                ServiceOrderId = seed.ServiceOrderId,
                CreatedByEmployeeId = seed.EmployeeId,
                CreatedAt = DateTime.UtcNow,
                Status = "ACTIVE"
            };
            context.InventoryReservations.Add(reservation);
            await context.SaveChangesAsync();
            context.InventoryReservationLines.Add(new InventoryReservationLineRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                ServiceOrderId = seed.ServiceOrderId,
                ReservationId = reservation.Id,
                ServiceOrderItemId = seed.ServiceOrderItemId,
                ProductCatalogItemId = seed.ProductCatalogItemId,
                ShopInventoryId = seed.ShopInventoryId,
                SourceItemType = "PRODUCT",
                QuantityRequested = 5,
                QuantityReserved = 5
            });
            await context.SaveChangesAsync();
            await reservationTransaction.CommitAsync();

            requirement.RequiredQuantity = 4;
            var lowerThanCommitted = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal("ck_service_part_requirement_reserved_quantity",
                Assert.IsType<PostgresException>(lowerThanCommitted.InnerException).ConstraintName);
            context.ChangeTracker.Clear();
            requirement = await context.ServicePartRequirements.SingleAsync();
            requirement.Status = "CANCELLED";
            requirement.CancelledAt = DateTime.UtcNow;
            var activeReservation = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.Equal("ck_service_part_requirement_active_reservations",
                Assert.IsType<PostgresException>(activeReservation.InnerException).ConstraintName);
            context.ChangeTracker.Clear();

            var reservationLine = await context.InventoryReservationLines.SingleAsync();
            reservationLine.QuantityReleased = 5;
            await context.SaveChangesAsync();
            requirement = await context.ServicePartRequirements.SingleAsync();
            requirement.Status = "CANCELLED";
            requirement.CancelledAt = DateTime.UtcNow;
            await context.SaveChangesAsync();

            Assert.Equal("CANCELLED", await context.ServicePartRequirements
                .Select(item => item.Status).SingleAsync());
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
    public async Task ConcurrentReservationInserts_CannotOverReserveOneShopInventory()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_reservation_race_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);

            var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = TryConcurrentReserveAsync(connectionString, seed, start);
            var second = TryConcurrentReserveAsync(connectionString, seed, start);
            start.SetResult(true);
            var outcomes = await Task.WhenAll(first, second);

            Assert.Equal(1, outcomes.Count(outcome => outcome == "reserved"));
            Assert.Equal(1, outcomes.Count(outcome => outcome == "unavailable"));
            Assert.Equal(4, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(1, await context.InventoryReservations.CountAsync());
            Assert.Equal(1, await context.InventoryReservationLines.CountAsync());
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
    public async Task SaleReservation_UsesSharedLedgerEnforcesSaleItemQuantityAndReleasesWithoutStockMovement()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sale_reservation_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var customerId = await context.ServiceOrders
                .Where(order => order.Id == seed.ServiceOrderId)
                .Select(order => order.CustomerId)
                .SingleAsync();
            var now = DateTime.UtcNow;
            var sale = new SaleRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                CustomerId = customerId,
                CreatedByEmployeeId = seed.EmployeeId,
                Status = "OPEN",
                CurrencyCode = "EUR",
                Total = 20m,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.Sales.Add(sale);
            await context.SaveChangesAsync();
            var saleItem = new SaleItemRecord
            {
                CompanyId = seed.CompanyId,
                SaleId = sale.Id,
                CatalogItemId = seed.ProductCatalogItemId,
                ItemKindSnapshot = "PRODUCT",
                DescriptionSnapshot = "Memory",
                Quantity = 2,
                UnitPrice = 10m,
                LineTotal = 20m
            };
            context.SaleItems.Add(saleItem);
            await context.SaveChangesAsync();

            InventoryReservationRecord reservation;
            InventoryReservationLineRecord line;
            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                reservation = new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = sale.Id,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = now,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(reservation);
                await context.SaveChangesAsync();
                line = new InventoryReservationLineRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = sale.Id,
                    ReservationId = reservation.Id,
                    SaleItemId = saleItem.Id,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    ShopInventoryId = seed.ShopInventoryId,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 2,
                    QuantityReserved = 2
                };
                context.InventoryReservationLines.Add(line);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            Assert.Equal(2, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(5, await ScalarIntAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal("ACTIVE", await context.InventoryReservations
                .Where(item => item.Id == reservation.Id).Select(item => item.Status).SingleAsync());

            var sourceMutation = await Assert.ThrowsAsync<PostgresException>(() =>
                context.Database.ExecuteSqlRawAsync(
                    "UPDATE sale_item SET quantity = quantity + 1 WHERE id = {0}", saleItem.Id));
            Assert.Equal("55000", sourceMutation.SqlState);

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                var duplicate = new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = sale.Id,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = DateTime.UtcNow,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(duplicate);
                await context.SaveChangesAsync();
                context.InventoryReservationLines.Add(new InventoryReservationLineRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = sale.Id,
                    ReservationId = duplicate.Id,
                    SaleItemId = saleItem.Id,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    ShopInventoryId = seed.ShopInventoryId,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 1,
                    QuantityReserved = 1
                });
                var overCommit = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                Assert.Equal("ck_inventory_reservation_line_source_quantity",
                    Assert.IsType<PostgresException>(overCommit.InnerException).ConstraintName);
                await transaction.RollbackAsync();
            }

            context.ChangeTracker.Clear();
            line = await context.InventoryReservationLines.SingleAsync(item => item.Id == line.Id);
            line.QuantityReleased = 2;
            await context.SaveChangesAsync();

            Assert.Equal(0, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(5, await ScalarIntAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal("RELEASED", await context.InventoryReservations
                .Where(item => item.Id == reservation.Id).Select(item => item.Status).SingleAsync());
            Assert.Empty(await context.InventoryMovements
                .Where(movement => movement.MovementKind == "SALE_CONSUMPTION").ToListAsync());

            var protectedRollback = await Assert.ThrowsAsync<PostgresException>(() =>
                context.Database.MigrateAsync("20261215020000_AddSalesPersistence"));
            Assert.Contains("Cannot roll back Sale reservation extension while Sale reservations exist.", protectedRollback.Message);
            Assert.True(await context.InventoryReservations.AnyAsync(item => item.Id == reservation.Id));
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
    public async Task SaleReservation_RejectsCrossShopCancelledAndNonProductSources()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sale_reservation_scope_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var customerId = await context.ServiceOrders
                .Where(order => order.Id == seed.ServiceOrderId)
                .Select(order => order.CustomerId)
                .SingleAsync();
            var now = DateTime.UtcNow;
            var otherShop = new ShopRecord
            {
                CompanyId = seed.CompanyId,
                Code = "OTHER-RESERVE",
                Name = "Other Reservation Shop",
                IsActive = true
            };
            context.Shops.Add(otherShop);
            await context.SaveChangesAsync();

            var crossShopSale = new SaleRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = otherShop.Id,
                CustomerId = customerId,
                CreatedByEmployeeId = seed.EmployeeId,
                Status = "OPEN",
                CurrencyCode = "EUR",
                Total = 0m,
                CreatedAt = now,
                UpdatedAt = now
            };
            var cancelledSale = new SaleRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                CustomerId = customerId,
                CreatedByEmployeeId = seed.EmployeeId,
                Status = "CANCELLED",
                CurrencyCode = "EUR",
                Total = 0m,
                CreatedAt = now,
                UpdatedAt = now,
                CancelledAt = now,
                CancelledByEmployeeId = seed.EmployeeId
            };
            context.Sales.AddRange(crossShopSale, cancelledSale);
            await context.SaveChangesAsync();

            var foreignCompany = new CompanyRecord
            {
                Name = "Foreign Reservation Company",
                Address = "Test",
                ContactOne = "Test",
                IsActive = true
            };
            context.Companies.Add(foreignCompany);
            await context.SaveChangesAsync();
            var foreignShop = new ShopRecord
            {
                CompanyId = foreignCompany.Id,
                Code = "FOREIGN-RESERVE",
                Name = "Foreign Shop",
                IsActive = true
            };
            var foreignPerson = new PersonRecord
            {
                CompanyId = foreignCompany.Id,
                FirstName = "Foreign",
                LastName = "Customer",
                ContactNo = "+353000000002"
            };
            var foreignEmployee = new EmployeeRecord
            {
                CompanyId = foreignCompany.Id,
                EmployeeCode = "foreign-reserve-employee",
                PasswordHash = "unused",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.AddRange(foreignShop, foreignPerson, foreignEmployee);
            await context.SaveChangesAsync();
            var foreignCustomer = new CustomerRecord
            {
                CompanyId = foreignCompany.Id,
                PersonId = foreignPerson.Id,
                PhoneE164 = "+353000000002",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            var foreignCategory = new ProductCategoryRecord
            {
                CompanyId = foreignCompany.Id,
                Name = "Foreign Hardware",
                Code = "FOREIGN-HARDWARE",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.AddRange(foreignCustomer, foreignCategory);
            await context.SaveChangesAsync();
            var foreignProduct = new CatalogItemRecord
            {
                CompanyId = foreignCompany.Id,
                Kind = "PRODUCT",
                Name = "Foreign Memory",
                ListPrice = 10m,
                ProductCategoryId = foreignCategory.Id,
                InventoryTrackingMode = "QUANTITY",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.CatalogItems.Add(foreignProduct);
            await context.SaveChangesAsync();
            var crossCompanySale = new SaleRecord
            {
                CompanyId = foreignCompany.Id,
                ShopId = foreignShop.Id,
                CustomerId = foreignCustomer.Id,
                CreatedByEmployeeId = foreignEmployee.Id,
                Status = "OPEN",
                CurrencyCode = "EUR",
                Total = 10m,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.Sales.Add(crossCompanySale);
            await context.SaveChangesAsync();
            var foreignSaleItem = new SaleItemRecord
            {
                CompanyId = foreignCompany.Id,
                SaleId = crossCompanySale.Id,
                CatalogItemId = foreignProduct.Id,
                ItemKindSnapshot = "PRODUCT",
                DescriptionSnapshot = "Foreign product",
                Quantity = 1,
                UnitPrice = 10m,
                LineTotal = 10m
            };
            context.SaleItems.Add(foreignSaleItem);
            await context.SaveChangesAsync();

            async Task AssertOwnerRejectedAsync(long saleId)
            {
                await using var transaction = await context.Database.BeginTransactionAsync();
                context.InventoryReservations.Add(new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = saleId,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = DateTime.UtcNow,
                    Status = "ACTIVE"
                });
                var failure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                Assert.Equal("ck_inventory_reservation_order_shop",
                    Assert.IsType<PostgresException>(failure.InnerException).ConstraintName);
                await transaction.RollbackAsync();
                context.ChangeTracker.Clear();
            }

            await AssertOwnerRejectedAsync(crossShopSale.Id);
            await AssertOwnerRejectedAsync(cancelledSale.Id);
            await AssertOwnerRejectedAsync(crossCompanySale.Id);

            var activeSale = new SaleRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                CustomerId = customerId,
                CreatedByEmployeeId = seed.EmployeeId,
                Status = "OPEN",
                CurrencyCode = "EUR",
                Total = 10m,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.Sales.Add(activeSale);
            await context.SaveChangesAsync();
            var serviceSnapshot = new SaleItemRecord
            {
                CompanyId = seed.CompanyId,
                SaleId = activeSale.Id,
                CatalogItemId = seed.ProductCatalogItemId,
                ItemKindSnapshot = "SERVICE",
                DescriptionSnapshot = "Service line",
                Quantity = 1,
                UnitPrice = 10m,
                LineTotal = 10m
            };
            context.SaleItems.Add(serviceSnapshot);
            await context.SaveChangesAsync();

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                var reservation = new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = activeSale.Id,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = DateTime.UtcNow,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(reservation);
                await context.SaveChangesAsync();
                context.InventoryReservationLines.Add(new InventoryReservationLineRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = activeSale.Id,
                    ReservationId = reservation.Id,
                    SaleItemId = serviceSnapshot.Id,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    ShopInventoryId = seed.ShopInventoryId,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 1,
                    QuantityReserved = 1
                });
                var failure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                Assert.Equal("ck_inventory_reservation_line_source_active",
                    Assert.IsType<PostgresException>(failure.InnerException).ConstraintName);
                await transaction.RollbackAsync();
            }

            context.ChangeTracker.Clear();
            var productCategoryId = await context.CatalogItems
                .Where(item => item.Id == seed.ProductCatalogItemId)
                .Select(item => item.ProductCategoryId)
                .SingleAsync();
            var mismatchedProduct = new CatalogItemRecord
            {
                CompanyId = seed.CompanyId,
                Kind = "PRODUCT",
                Name = "Different Memory",
                ListPrice = 10m,
                ProductCategoryId = productCategoryId,
                InventoryTrackingMode = "QUANTITY",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.CatalogItems.Add(mismatchedProduct);
            await context.SaveChangesAsync();
            var mismatchedSaleItem = new SaleItemRecord
            {
                CompanyId = seed.CompanyId,
                SaleId = activeSale.Id,
                CatalogItemId = mismatchedProduct.Id,
                ItemKindSnapshot = "PRODUCT",
                DescriptionSnapshot = "Different catalogue product",
                Quantity = 1,
                UnitPrice = 10m,
                LineTotal = 10m
            };
            context.SaleItems.Add(mismatchedSaleItem);
            await context.SaveChangesAsync();

            async Task AssertSourceRejectedAsync(long saleItemId)
            {
                await using var transaction = await context.Database.BeginTransactionAsync();
                var reservation = new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = activeSale.Id,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = DateTime.UtcNow,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(reservation);
                await context.SaveChangesAsync();
                context.InventoryReservationLines.Add(new InventoryReservationLineRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = activeSale.Id,
                    ReservationId = reservation.Id,
                    SaleItemId = saleItemId,
                    ProductCatalogItemId = seed.ProductCatalogItemId,
                    ShopInventoryId = seed.ShopInventoryId,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 1,
                    QuantityReserved = 1
                });
                var failure = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
                Assert.Equal("ck_inventory_reservation_line_source_active",
                    Assert.IsType<PostgresException>(failure.InnerException).ConstraintName);
                await transaction.RollbackAsync();
                context.ChangeTracker.Clear();
            }

            await AssertSourceRejectedAsync(foreignSaleItem.Id);
            await AssertSourceRejectedAsync(mismatchedSaleItem.Id);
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
    public async Task ConcurrentSaleReservations_CannotOverreserveSaleItemOrShopInventory()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sale_reservation_race_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var customerId = await context.ServiceOrders
                .Where(order => order.Id == seed.ServiceOrderId)
                .Select(order => order.CustomerId)
                .SingleAsync();
            var now = DateTime.UtcNow;
            var sale = new SaleRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                CustomerId = customerId,
                CreatedByEmployeeId = seed.EmployeeId,
                Status = "OPEN",
                CurrencyCode = "EUR",
                Total = 120m,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.Sales.Add(sale);
            await context.SaveChangesAsync();

            var limitedItem = new SaleItemRecord
            {
                CompanyId = seed.CompanyId,
                SaleId = sale.Id,
                CatalogItemId = seed.ProductCatalogItemId,
                ItemKindSnapshot = "PRODUCT",
                DescriptionSnapshot = "Limited stock line",
                Quantity = 4,
                UnitPrice = 10m,
                LineTotal = 40m
            };
            var availableStockItem = new SaleItemRecord
            {
                CompanyId = seed.CompanyId,
                SaleId = sale.Id,
                CatalogItemId = seed.ProductCatalogItemId,
                ItemKindSnapshot = "PRODUCT",
                DescriptionSnapshot = "Shared inventory line",
                Quantity = 8,
                UnitPrice = 10m,
                LineTotal = 80m
            };
            context.SaleItems.AddRange(limitedItem, availableStockItem);
            await context.SaveChangesAsync();

            var sourceStart = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sourceFirst = TryConcurrentSaleReserveAsync(connectionString, seed, sale.Id, limitedItem.Id, 3, sourceStart);
            var sourceSecond = TryConcurrentSaleReserveAsync(connectionString, seed, sale.Id, limitedItem.Id, 3, sourceStart);
            sourceStart.SetResult(true);
            var sourceAttempts = await Task.WhenAll(sourceFirst, sourceSecond);

            Assert.Equal(1, sourceAttempts.Count(result => result == "reserved"));
            Assert.Equal(1, sourceAttempts.Count(result => result == "unavailable"));
            Assert.Equal(3, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));

            var stockStart = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var stockFirst = TryConcurrentSaleReserveAsync(connectionString, seed, sale.Id, availableStockItem.Id, 2, stockStart);
            var stockSecond = TryConcurrentSaleReserveAsync(connectionString, seed, sale.Id, availableStockItem.Id, 2, stockStart);
            stockStart.SetResult(true);
            var stockAttempts = await Task.WhenAll(stockFirst, stockSecond);

            Assert.Equal(1, stockAttempts.Count(result => result == "reserved"));
            Assert.Equal(1, stockAttempts.Count(result => result == "unavailable"));
            Assert.Equal(5, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(5, await ScalarIntAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
            Assert.Equal(2, await context.InventoryReservations.CountAsync());
            Assert.Equal(2, await context.InventoryReservationLines.CountAsync());
            Assert.Equal(1, await context.InventoryMovements.CountAsync());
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
    public async Task SaleReservationExtension_MigrationPreservesExistingServiceOrderReservations()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_reservation_upgrade_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            await context.Database.MigrateAsync("20261215020000_AddSalesPersistence");
            long reservationId;
            long reservationLineId;

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                var connection = (NpgsqlConnection)context.Database.GetDbConnection();
                var dbTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();
                await using var header = new NpgsqlCommand("""
                    INSERT INTO inventory_reservation
                        (company_id, shop_id, service_order_id, created_by_employee_id, created_at, status)
                    VALUES (@company_id, @shop_id, @service_order_id, @employee_id, now(), 'ACTIVE')
                    RETURNING id
                    """, connection, dbTransaction);
                header.Parameters.AddWithValue("company_id", seed.CompanyId);
                header.Parameters.AddWithValue("shop_id", seed.ShopId);
                header.Parameters.AddWithValue("service_order_id", seed.ServiceOrderId);
                header.Parameters.AddWithValue("employee_id", seed.EmployeeId);
                reservationId = (long)(await header.ExecuteScalarAsync())!;

                await using var line = new NpgsqlCommand("""
                    INSERT INTO inventory_reservation_line
                        (company_id, shop_id, service_order_id, reservation_id, service_order_item_id,
                         product_catalog_item_id, shop_inventory_id, source_item_type,
                         quantity_requested, quantity_reserved)
                    VALUES (@company_id, @shop_id, @service_order_id, @reservation_id, @item_id,
                            @product_id, @inventory_id, 'PRODUCT', 2, 2)
                    RETURNING id
                    """, connection, dbTransaction);
                line.Parameters.AddWithValue("company_id", seed.CompanyId);
                line.Parameters.AddWithValue("shop_id", seed.ShopId);
                line.Parameters.AddWithValue("service_order_id", seed.ServiceOrderId);
                line.Parameters.AddWithValue("reservation_id", reservationId);
                line.Parameters.AddWithValue("item_id", seed.ServiceOrderItemId);
                line.Parameters.AddWithValue("product_id", seed.ProductCatalogItemId);
                line.Parameters.AddWithValue("inventory_id", seed.ShopInventoryId);
                reservationLineId = (long)(await line.ExecuteScalarAsync())!;
                await transaction.CommitAsync();
            }

            await context.Database.MigrateAsync();

            Assert.Equal(seed.ServiceOrderId, await context.InventoryReservations
                .Where(item => item.Id == reservationId).Select(item => item.ServiceOrderId).SingleAsync());
            Assert.Null(await context.InventoryReservations
                .Where(item => item.Id == reservationId).Select(item => item.SaleId).SingleAsync());
            Assert.Equal(seed.ServiceOrderItemId, await context.InventoryReservationLines
                .Where(item => item.Id == reservationLineId).Select(item => item.ServiceOrderItemId).SingleAsync());
            Assert.Null(await context.InventoryReservationLines
                .Where(item => item.Id == reservationLineId).Select(item => item.SaleItemId).SingleAsync());
            Assert.Equal(2, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));

            await context.Database.MigrateAsync("20261215020000_AddSalesPersistence");

            Assert.Equal(1, await ScalarIntAsync(context,
                $"SELECT COUNT(*) FROM inventory_reservation WHERE id = {reservationId} AND service_order_id = {seed.ServiceOrderId}"));
            Assert.Equal(1, await ScalarIntAsync(context,
                $"SELECT COUNT(*) FROM inventory_reservation_line WHERE id = {reservationLineId} AND service_order_item_id = {seed.ServiceOrderItemId}"));
            Assert.Equal(2, await ScalarIntAsync(context,
                "SELECT quantity_reserved FROM shop_inventory WHERE id = " + seed.ShopInventoryId));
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
            Name = "Reservation Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord { CompanyId = company.Id, Code = "RESERVE", Name = "Reservation Shop", IsActive = true };
        var person = new PersonRecord { CompanyId = company.Id, FirstName = "Test", LastName = "Customer", ContactNo = "+353000000001" };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "reserve-employee",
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
        var device = new DeviceRecord { CompanyId = company.Id, Brand = "Test", Model = "Laptop", SerialNumber = "RESERVE-DEVICE", IsActive = true };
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
            await context.SaveChangesAsync();
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO inventory_movement
                    (company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                     quantity_delta, movement_kind, employee_id, occurred_at, reason)
                VALUES
                    ({company.Id}, {shop.Id}, {product.Id}, {inventory.Id},
                     5, 'RECEIPT', {employee.Id}, {now}, 'Initial test receipt')
                """);
            await transaction.CommitAsync();
        }

        return new Seed(company.Id, shop.Id, employee.Id, order.Id, orderItem.Id, product.Id, inventory.Id);
    }

    private static async Task<string> TryConcurrentSaleReserveAsync(
        string connectionString,
        Seed seed,
        long saleId,
        long saleItemId,
        int quantity,
        TaskCompletionSource<bool> start)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await start.Task;

        long reservationId;
        await using (var header = connection.CreateCommand())
        {
            header.Transaction = transaction;
            header.CommandText = """
                INSERT INTO inventory_reservation
                    (company_id, shop_id, sale_id, created_by_employee_id, created_at, status)
                VALUES (@company_id, @shop_id, @sale_id, @employee_id, now(), 'ACTIVE')
                RETURNING id
                """;
            header.Parameters.AddWithValue("company_id", seed.CompanyId);
            header.Parameters.AddWithValue("shop_id", seed.ShopId);
            header.Parameters.AddWithValue("sale_id", saleId);
            header.Parameters.AddWithValue("employee_id", seed.EmployeeId);
            reservationId = (long)(await header.ExecuteScalarAsync())!;
        }

        try
        {
            await using var line = connection.CreateCommand();
            line.Transaction = transaction;
            line.CommandText = """
                INSERT INTO inventory_reservation_line
                    (company_id, shop_id, sale_id, reservation_id, sale_item_id,
                     product_catalog_item_id, shop_inventory_id, source_item_type,
                     quantity_requested, quantity_reserved)
                VALUES (@company_id, @shop_id, @sale_id, @reservation_id, @item_id,
                        @product_id, @inventory_id, 'PRODUCT', @quantity, @quantity)
                """;
            line.Parameters.AddWithValue("company_id", seed.CompanyId);
            line.Parameters.AddWithValue("shop_id", seed.ShopId);
            line.Parameters.AddWithValue("sale_id", saleId);
            line.Parameters.AddWithValue("reservation_id", reservationId);
            line.Parameters.AddWithValue("item_id", saleItemId);
            line.Parameters.AddWithValue("product_id", seed.ProductCatalogItemId);
            line.Parameters.AddWithValue("inventory_id", seed.ShopInventoryId);
            line.Parameters.AddWithValue("quantity", quantity);
            await line.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
            return "reserved";
        }
        catch (PostgresException exception) when (
            exception.ConstraintName is "ck_inventory_reservation_line_source_quantity" or
                "ck_inventory_reservation_line_available")
        {
            await transaction.RollbackAsync();
            return "unavailable";
        }
    }

    private static async Task<string> TryConcurrentReserveAsync(
        string connectionString,
        Seed seed,
        TaskCompletionSource<bool> start)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await start.Task;

        long reservationId;
        await using (var header = connection.CreateCommand())
        {
            header.Transaction = transaction;
            header.CommandText = """
                INSERT INTO inventory_reservation
                    (company_id, shop_id, service_order_id, created_by_employee_id, created_at, status)
                VALUES (@company_id, @shop_id, @service_order_id, @employee_id, now(), 'ACTIVE')
                RETURNING id
                """;
            header.Parameters.AddWithValue("company_id", seed.CompanyId);
            header.Parameters.AddWithValue("shop_id", seed.ShopId);
            header.Parameters.AddWithValue("service_order_id", seed.ServiceOrderId);
            header.Parameters.AddWithValue("employee_id", seed.EmployeeId);
            reservationId = (long)(await header.ExecuteScalarAsync())!;
        }

        try
        {
            await using var line = connection.CreateCommand();
            line.Transaction = transaction;
            line.CommandText = """
                INSERT INTO inventory_reservation_line
                    (company_id, shop_id, service_order_id, reservation_id, service_order_item_id,
                     product_catalog_item_id, shop_inventory_id, source_item_type,
                     quantity_requested, quantity_reserved)
                VALUES (@company_id, @shop_id, @service_order_id, @reservation_id, @item_id,
                        @product_id, @inventory_id, 'PRODUCT', 4, 4)
                """;
            line.Parameters.AddWithValue("company_id", seed.CompanyId);
            line.Parameters.AddWithValue("shop_id", seed.ShopId);
            line.Parameters.AddWithValue("service_order_id", seed.ServiceOrderId);
            line.Parameters.AddWithValue("reservation_id", reservationId);
            line.Parameters.AddWithValue("item_id", seed.ServiceOrderItemId);
            line.Parameters.AddWithValue("product_id", seed.ProductCatalogItemId);
            line.Parameters.AddWithValue("inventory_id", seed.ShopInventoryId);
            await line.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
            return "reserved";
        }
        catch (PostgresException exception) when (exception.ConstraintName == "ck_inventory_reservation_line_available")
        {
            await transaction.RollbackAsync();
            return "unavailable";
        }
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

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long EmployeeId,
        long ServiceOrderId,
        long ServiceOrderItemId,
        long ProductCatalogItemId,
        long ShopInventoryId);
}
