using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Sales.Stock;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Sales.Cancellation;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class SaleStockReservationPersistenceTests
{
    [PostgreSqlFact]
    public async Task SaleReservationAndRelease_UseSharedReservedCounterAndAreIdempotent()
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
            var shopSession = new TestShopSession(seed.CompanyId, seed.ShopId);
            var repository = new SaleStockReservationRepository(
                context, shopSession, TimeProvider.System);
            var detailsRepository = new SaleListRepository(context, shopSession);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Sale Employee", "EMPLOYEE");

            var reserveCommand = new ReserveSaleStockCommand(
                seed.SaleId, seed.SaleItemId, 4, null, Guid.NewGuid());
            var reserved = await repository.ReserveAsync(reserveCommand, actor);

            Assert.Equal(seed.SaleId.ToString(), reserved.SaleId);
            Assert.Equal(3, reserved.ReservedQuantity);
            Assert.Equal(3, reserved.ActiveReservedQuantity);
            Assert.Equal(0, reserved.AvailableQuantity);
            Assert.NotNull(reserved.ReservationId);
            Assert.NotNull(reserved.ReservationLineId);
            Assert.Equal(reserved, await repository.ReserveAsync(reserveCommand, actor));
            Assert.Equal(1, await context.InventoryReservations.CountAsync());
            Assert.Equal(1, await context.InventoryReservationLines.CountAsync());
            Assert.Equal(3, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(3, await ScalarIntAsync(context,
                $"SELECT quantity_on_hand FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(1, await context.InventoryMovements.CountAsync());

            var detailsAfterReserve = await detailsRepository.GetDetailsAsync(seed.SaleId);
            Assert.NotNull(detailsAfterReserve);
            Assert.Single(detailsAfterReserve.Lines);
            Assert.True(detailsAfterReserve.Lines[0].CanReserveStock);
            Assert.Equal(3, detailsAfterReserve.Lines[0].ActiveReservedQuantity);
            Assert.Equal(0, detailsAfterReserve.Lines[0].AvailableStock);

            var releaseCommand = new ReleaseSaleStockCommand(
                seed.SaleId, seed.SaleItemId, 2, null, Guid.NewGuid());
            var released = await repository.ReleaseAsync(releaseCommand, actor);
            Assert.Equal(2, released.ReleasedQuantity);
            Assert.Equal(1, released.ActiveReservedQuantity);
            Assert.Equal(released, await repository.ReleaseAsync(releaseCommand, actor));
            Assert.Equal(1, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(3, await ScalarIntAsync(context,
                $"SELECT quantity_on_hand FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(1, await context.InventoryMovements.CountAsync());
            Assert.Equal(2, await context.SaleEvents.CountAsync());
            Assert.Equal(2, await context.IdempotencyRecords.CountAsync());

            var detailsAfterRelease = await detailsRepository.GetDetailsAsync(seed.SaleId);
            Assert.NotNull(detailsAfterRelease);
            Assert.Equal(1, detailsAfterRelease.Lines[0].ActiveReservedQuantity);
            Assert.Equal(2, detailsAfterRelease.Lines[0].AvailableStock);

            var overRelease = await Assert.ThrowsAsync<SaleStockReservationException>(() =>
                repository.ReleaseAsync(releaseCommand with
                {
                    Quantity = 3,
                    IdempotencyKey = Guid.NewGuid()
                }, actor));
            Assert.Equal("release_exceeds_active_reservation", overRelease.Code);
            Assert.Equal(422, overRelease.StatusCode);
            Assert.Equal(1, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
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
    public async Task SalePaymentReceipt_PartialThenFullSettlementConsumesStockOnceAndReplaysCanonicalResponse()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sale_payment_{Guid.NewGuid():N}";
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
            var cash = await context.PaymentMethods.SingleAsync(method => method.Code == "CASH");
            context.ShopPaymentMethods.Add(new ShopPaymentMethodRecord
            {
                ShopId = seed.ShopId,
                PaymentMethodId = cash.Id,
                Enabled = true
            });
            await context.SaveChangesAsync();

            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var repository = new PaymentReceiptRepository(
                context,
                session,
                null!,
                new ServiceOrderSettlementStockConsumer(context),
                new SaleSettlementStockConsumer(context),
                TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Sale Payment Employee", "EMPLOYEE");
            var partialCommand = new RecordSalePaymentCommand(
                seed.SaleId,
                [new PaymentReceiptAllocation("CASH", 20m, 20m, 0m)],
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid());

            var partial = await repository.RecordSalePaymentAsync(partialCommand, actor);
            Assert.Equal(30m, partial.BalanceDue);
            var paidSaleCancellation = new SaleCancellationRepository(
                context, session, new SaleCancellationStockConsumer(context), TimeProvider.System);
            var cancellationBlocked = await Assert.ThrowsAsync<SaleCancellationException>(() =>
                paidSaleCancellation.CancelAsync(
                    new CancelSaleCommand(seed.SaleId, "Customer changed mind", null, Guid.NewGuid()), actor));
            Assert.Equal("sale_refund_required", cancellationBlocked.Code);
            Assert.Empty(await context.InventoryMovements
                .Where(movement => movement.MovementKind == "SALE_CONSUMPTION").ToListAsync());

            var deliveryCommand = new RecordSaleDeliveryCommand(
                seed.SaleId,
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid());
            var deliveryRepository = new SaleDeliveryRepository(context, session, TimeProvider.System);
            var partialDelivery = await Assert.ThrowsAsync<SaleDeliveryException>(() =>
                deliveryRepository.DeliverAsync(deliveryCommand, actor));
            Assert.Equal("sale_balance_due", partialDelivery.Code);
            Assert.Equal(409, partialDelivery.StatusCode);

            var finalCommand = new RecordSalePaymentCommand(
                seed.SaleId,
                [new PaymentReceiptAllocation("CASH", 30m, 30m, 0m)],
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid());
            var settled = await repository.RecordSalePaymentAsync(finalCommand, actor);
            Assert.Equal(0m, settled.BalanceDue);
            Assert.Equal("SETTLED", settled.Status);
            Assert.Equal(-2, await ScalarIntAsync(context,
                $"SELECT quantity_on_hand FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(1, await context.InventoryMovements
                .CountAsync(movement => movement.MovementKind == "SALE_CONSUMPTION"));
            var saleMovement = await context.InventoryMovements
                .SingleAsync(movement => movement.MovementKind == "SALE_CONSUMPTION");
            Assert.Equal(seed.SaleId, saleMovement.SaleId);
            Assert.Equal(seed.SaleItemId, saleMovement.SaleItemId);
            Assert.Equal(-5, await context.InventoryMovements
                .Where(movement => movement.MovementKind == "SALE_CONSUMPTION")
                .SumAsync(movement => movement.QuantityDelta));

            var saleDetails = await new SaleListRepository(context, session)
                .GetDetailsAsync(seed.SaleId);
            Assert.NotNull(saleDetails);
            Assert.Equal(50m, saleDetails.AmountPaid);
            Assert.Equal(0m, saleDetails.BalanceDue);
            Assert.Equal(0, saleDetails.Lines.Single().ActiveReservedQuantity);
            Assert.False(saleDetails.Lines.Single().CanReserveStock);

            var stockRepository = new SaleStockReservationRepository(
                context, session, TimeProvider.System);
            var reserveAfterSettlement = await Assert.ThrowsAsync<SaleStockReservationException>(() =>
                stockRepository.ReserveAsync(
                    new ReserveSaleStockCommand(seed.SaleId, seed.SaleItemId, 1, null, Guid.NewGuid()), actor));
            Assert.Equal("sale_already_settled", reserveAfterSettlement.Code);
            Assert.Equal(409, reserveAfterSettlement.StatusCode);

            var deliveryConnectionString = context.Database.GetConnectionString()!;
            var deliveryOptions = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(deliveryConnectionString)
                .Options;
            await using var deliveryContextOne = new PcHouseStoreDbContext(deliveryOptions);
            await using var deliveryContextTwo = new PcHouseStoreDbContext(deliveryOptions);
            var deliveryRepositoryOne = new SaleDeliveryRepository(
                deliveryContextOne, session, TimeProvider.System);
            var deliveryRepositoryTwo = new SaleDeliveryRepository(
                deliveryContextTwo, session, TimeProvider.System);
            var concurrentDeliveries = await Task.WhenAll(
                deliveryRepositoryOne.DeliverAsync(deliveryCommand, actor),
                deliveryRepositoryTwo.DeliverAsync(deliveryCommand, actor));
            var delivered = concurrentDeliveries[0];
            Assert.Equal(delivered, concurrentDeliveries[1]);
            Assert.Equal(seed.SaleId.ToString(), delivered.SaleId);
            Assert.Equal("DELIVERED", delivered.Status);
            Assert.Equal(actor.EmployeeId, delivered.DeliveredByEmployeeId);

            context.ChangeTracker.Clear();
            var persistedSale = await context.Sales.SingleAsync(sale => sale.Id == seed.SaleId);
            Assert.Equal("DELIVERED", persistedSale.Status);
            Assert.Equal(actor.EmployeeId, persistedSale.DeliveredByEmployeeId);
            Assert.NotNull(persistedSale.DeliveredAt);
            Assert.True(
                (delivered.DeliveredAtUtc - persistedSale.DeliveredAt.Value).Duration() <
                TimeSpan.FromMilliseconds(1));
            Assert.Equal(3, await context.SaleEvents.CountAsync());
            var deliveredDetails = await new SaleListRepository(context, session)
                .GetDetailsAsync(seed.SaleId);
            Assert.NotNull(deliveredDetails);
            Assert.Equal("DELIVERED", deliveredDetails.Status);
            Assert.Equal("Sale Payment Employee", deliveredDetails.DeliveredByEmployeeNameSnapshot);
            Assert.NotNull(deliveredDetails.DeliveredAtUtc);
            Assert.True(
                (delivered.DeliveredAtUtc - deliveredDetails.DeliveredAtUtc!.Value).Duration() <
                TimeSpan.FromMilliseconds(1));
            var deliveryEvent = await context.SaleEvents
                .SingleAsync(saleEvent => saleEvent.EventType == "SALE_DELIVERED");
            Assert.Equal(actor.EmployeeId, deliveryEvent.EmployeeId);
            Assert.True(
                (delivered.DeliveredAtUtc - deliveryEvent.OccurredAt).Duration() <
                TimeSpan.FromMilliseconds(1));

            var deliveryReplay = await deliveryRepositoryOne.DeliverAsync(deliveryCommand, actor);
            Assert.Equal(delivered, deliveryReplay);
            Assert.Equal(3, await context.SaleEvents.CountAsync());

            var replay = await repository.RecordSalePaymentAsync(finalCommand, actor);
            Assert.Equal(settled.Id, replay.Id);
            Assert.Equal(settled.TargetType, replay.TargetType);
            Assert.Equal(settled.TargetId, replay.TargetId);
            Assert.Equal(settled.AmountApplied, replay.AmountApplied);
            Assert.Equal(settled.BalanceDue, replay.BalanceDue);
            Assert.Equal(settled.Allocations.Count, replay.Allocations.Count);
            Assert.Equal(settled.Allocations[0], replay.Allocations[0]);
            Assert.Equal(2, await context.PaymentTransactions.CountAsync());
            Assert.Equal(1, await context.InventoryMovements
                .CountAsync(movement => movement.MovementKind == "SALE_CONSUMPTION"));
            Assert.Equal(3, await context.SaleEvents.CountAsync());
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
    public async Task FullSaleSettlementConsumption_ConsumesActiveReservationsFirstAndRecordsUnreservedDeficit()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sale_settlement_{Guid.NewGuid():N}";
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

            InventoryReservationRecord reservation;
            InventoryReservationLineRecord line;
            await using (var reservationTransaction = await context.Database.BeginTransactionAsync())
            {
                reservation = new InventoryReservationRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = seed.SaleId,
                    CreatedByEmployeeId = seed.EmployeeId,
                    CreatedAt = DateTime.UtcNow,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(reservation);
                await context.SaveChangesAsync();

                line = new InventoryReservationLineRecord
                {
                    CompanyId = seed.CompanyId,
                    ShopId = seed.ShopId,
                    SaleId = seed.SaleId,
                    ReservationId = reservation.Id,
                    SaleItemId = seed.SaleItemId,
                    ProductCatalogItemId = await context.SaleItems
                        .Where(item => item.Id == seed.SaleItemId)
                        .Select(item => item.CatalogItemId)
                        .SingleAsync(),
                    ShopInventoryId = seed.ShopInventoryId,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 2,
                    QuantityReserved = 2
                };
                context.InventoryReservationLines.Add(line);
                await context.SaveChangesAsync();
                await reservationTransaction.CommitAsync();
            }

            var consumer = new SaleSettlementStockConsumer(context);
            await consumer.ConsumeSaleProductsAsync(
                seed.SaleId, seed.CompanyId, seed.ShopId, seed.EmployeeId, DateTime.UtcNow);
            await context.SaveChangesAsync();

            context.ChangeTracker.Clear();
            Assert.Equal(0, await ScalarIntAsync(context,
                $"SELECT quantity_reserved FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(-2, await ScalarIntAsync(context,
                $"SELECT quantity_on_hand FROM shop_inventory WHERE id = {seed.ShopInventoryId}"));
            Assert.Equal(2, await ScalarIntAsync(context,
                $"SELECT quantity_consumed FROM inventory_reservation_line WHERE id = {line.Id}"));
            Assert.Equal(2, await context.InventoryMovements.CountAsync(x => x.MovementKind == "SALE_CONSUMPTION"));
            Assert.Equal(-5, await context.InventoryMovements
                .Where(x => x.MovementKind == "SALE_CONSUMPTION")
                .SumAsync(x => x.QuantityDelta));
            Assert.Equal(1, await context.InventoryMovements
                .CountAsync(x => x.MovementKind == "SALE_CONSUMPTION" && x.InventoryReservationLineId != null));
            Assert.Equal(1, await context.InventoryMovements
                .CountAsync(x => x.MovementKind == "SALE_CONSUMPTION" && x.InventoryReservationLineId == null));
            Assert.All(await context.InventoryMovements
                .Where(x => x.MovementKind == "SALE_CONSUMPTION").ToListAsync(), movement =>
                {
                    Assert.Equal(seed.SaleId, movement.SaleId);
                    Assert.Equal(seed.SaleItemId, movement.SaleItemId);
                });
            Assert.Equal("CONSUMED", await context.InventoryReservations
                .Where(x => x.Id == reservation.Id).Select(x => x.Status).SingleAsync());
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
    public async Task SaleCancellation_ReleasesActiveReservationsWithoutStockMovementAndReplays()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sale_cancellation_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);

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
            var actor = new ValidatedEmployee(seed.EmployeeId, "Cancellation Employee", "EMPLOYEE");
            var stockRepository = new SaleStockReservationRepository(
                context, session, TimeProvider.System);
            var reservation = await stockRepository.ReserveAsync(
                new ReserveSaleStockCommand(
                    seed.SaleId, seed.SaleItemId, 2, null, Guid.NewGuid()),
                actor);
            Assert.Equal(2, reservation.ReservedQuantity);
            var movementCountBeforeCancellation = await context.InventoryMovements.CountAsync();

            var command = new CancelSaleCommand(
                seed.SaleId, "Customer changed mind", null, Guid.NewGuid());
            var cancellationRepository = new SaleCancellationRepository(
                context, session, new SaleCancellationStockConsumer(context), TimeProvider.System);
            var cancelled = await cancellationRepository.CancelAsync(command, actor);

            Assert.Equal(seed.SaleId.ToString(), cancelled.SaleId);
            Assert.Equal("CANCELLED", cancelled.Status);
            Assert.Equal(actor.EmployeeId, cancelled.CancelledByEmployeeId);
            Assert.Equal("Customer changed mind", cancelled.Reason);
            Assert.Equal(2, cancelled.ReleasedReservationQuantity);

            var sale = await context.Sales.SingleAsync(row => row.Id == seed.SaleId);
            Assert.Equal("CANCELLED", sale.Status);
            Assert.Equal(actor.EmployeeId, sale.CancelledByEmployeeId);
            Assert.NotNull(sale.CancelledAt);
            var reservationLine = await context.InventoryReservationLines.SingleAsync(
                line => line.SaleId == seed.SaleId);
            Assert.Equal(2, reservationLine.QuantityReserved);
            Assert.Equal(2, reservationLine.QuantityReleased);
            Assert.Equal(0, reservationLine.QuantityConsumed);
            var inventory = await context.ShopInventories.SingleAsync(
                row => row.Id == seed.ShopInventoryId);
            Assert.Equal(0, inventory.QuantityReserved);
            Assert.Equal(3, inventory.QuantityOnHand);
            Assert.Equal(movementCountBeforeCancellation, await context.InventoryMovements.CountAsync());

            Assert.Equal(2, await context.SaleEvents.CountAsync());
            var cancellationEvent = await context.SaleEvents.SingleAsync(
                saleEvent => saleEvent.EventType == "SALE_CANCELLED");
            Assert.Equal(actor.EmployeeId, cancellationEvent.EmployeeId);
            using var payload = JsonDocument.Parse(cancellationEvent.PayloadJson);
            Assert.Equal("Customer changed mind",
                payload.RootElement.GetProperty("reason").GetString());
            Assert.Equal(2,
                payload.RootElement.GetProperty("releasedReservationQuantity").GetInt32());

            var cancelledDetails = await new SaleListRepository(context, session)
                .GetDetailsAsync(seed.SaleId);
            Assert.NotNull(cancelledDetails);
            Assert.Equal("CANCELLED", cancelledDetails.Status);
            Assert.Equal("Customer changed mind", cancelledDetails.CancellationReason);
            Assert.Equal("Cancellation Employee", cancelledDetails.CancelledByEmployeeNameSnapshot);
            Assert.Equal(2, cancelledDetails.ReleasedReservationQuantity);
            Assert.NotNull(cancelledDetails.CancelledAtUtc);

            var replay = await cancellationRepository.CancelAsync(command, actor);
            Assert.Equal(cancelled, replay);
            Assert.Equal(2, await context.SaleEvents.CountAsync());

            var duplicate = await Assert.ThrowsAsync<SaleCancellationException>(() =>
                cancellationRepository.CancelAsync(
                    command with { IdempotencyKey = Guid.NewGuid() }, actor));
            Assert.Equal("sale_not_cancellable", duplicate.Code);
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Sale Reservation Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "SALE-RESERVE",
            Name = "Sale Reservation Shop",
            IsActive = true
        };
        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Sale",
            LastName = "Customer",
            ContactNo = "+353000000009"
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "sale-reservation-employee",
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
            PhoneE164 = "+353000000009",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var category = new ProductCategoryRecord
        {
            CompanyId = company.Id,
            Name = "Sale Hardware",
            Code = "SALE-HARDWARE",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(customer, category);
        await context.SaveChangesAsync();

        var product = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "PRODUCT",
            Name = "Sale Memory",
            ListPrice = 10m,
            ProductCategoryId = category.Id,
            InventoryTrackingMode = "QUANTITY",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.CatalogItems.Add(product);
        await context.SaveChangesAsync();

        var sale = new SaleRecord
        {
            CompanyId = company.Id,
            ShopId = shop.Id,
            CustomerId = customer.Id,
            CreatedByEmployeeId = employee.Id,
            Status = "OPEN",
            CurrencyCode = "EUR",
            Total = 50m,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.Sales.Add(sale);
        await context.SaveChangesAsync();

        var saleItem = new SaleItemRecord
        {
            CompanyId = company.Id,
            SaleId = sale.Id,
            CatalogItemId = product.Id,
            ItemKindSnapshot = "PRODUCT",
            DescriptionSnapshot = "Sale Memory",
            Quantity = 5,
            UnitPrice = 10m,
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

        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            inventory.QuantityOnHand = 3;
            context.InventoryMovements.Add(new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = inventory.Id,
                QuantityDelta = 3,
                MovementKind = "RECEIPT",
                EmployeeId = employee.Id,
                OccurredAt = now,
                Reason = "Initial Sale reservation test receipt"
            });
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        return new Seed(company.Id, shop.Id, employee.Id, sale.Id, saleItem.Id, inventory.Id);
    }

    private static async Task<int> ScalarIntAsync(PcHouseStoreDbContext context, string sql)
    {
        await context.Database.OpenConnectionAsync();
        try
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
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


    private static async Task CreateSchemaAsync(string baseConnectionString, string schema)
    {
        await using var connection = new NpgsqlConnection(baseConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $\"CREATE SCHEMA \\\"{schema}\\\"\";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropSchemaAsync(string baseConnectionString, string schema)
    {
        await using var connection = new NpgsqlConnection(baseConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $\"DROP SCHEMA IF EXISTS \\\"{schema}\\\" CASCADE\";
        await command.ExecuteNonQueryAsync();
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long EmployeeId,
        long SaleId,
        long SaleItemId,
        long ShopInventoryId);
}
