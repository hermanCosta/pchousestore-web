using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Stock.Reporting;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockReservationsRepositoryTests
{
    [PostgreSqlFact]
    public async Task ListAsync_ReturnsShopScopedReservationLifecycleAndRemainingReservedQuantity()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_reservations_{Guid.NewGuid():N}";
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
            var now = DateTime.UtcNow;

            var company = new CompanyRecord
            {
                Name = "Stock Reservations Test",
                Address = "Test",
                ContactOne = "Test",
                IsActive = true
            };
            context.Companies.Add(company);
            await context.SaveChangesAsync();

            var shop = new ShopRecord { CompanyId = company.Id, Code = "RESERVE", Name = "Reservation Shop", IsActive = true };
            var employee = new EmployeeRecord
            {
                CompanyId = company.Id,
                EmployeeCode = "reservation-employee",
                PasswordHash = "unused",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            var person = new PersonRecord
            {
                CompanyId = company.Id,
                FirstName = "Test",
                LastName = "Customer",
                ContactNo = "+353000000003"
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
            context.AddRange(shop, employee, person, category);
            await context.SaveChangesAsync();

            var customer = new CustomerRecord
            {
                CompanyId = company.Id,
                PersonId = person.Id,
                PhoneE164 = "+353000000003",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            var device = new DeviceRecord
            {
                CompanyId = company.Id,
                Brand = "Test",
                Model = "Laptop",
                SerialNumber = "RESERVATION-DEVICE",
                IsActive = true
            };
            var product = new CatalogItemRecord
            {
                CompanyId = company.Id,
                Kind = "PRODUCT",
                Name = "Reserved Memory",
                Sku = "SKU-00000004",
                ListPrice = 20m,
                ProductCategoryId = category.Id,
                InventoryTrackingMode = "QUANTITY",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.AddRange(customer, device, product);
            await context.SaveChangesAsync();

            var order = new ServiceOrderRecord
            {
                CompanyId = company.Id,
                OriginShopId = shop.Id,
                ShopId = shop.Id,
                DisplayNumber = 42,
                CustomerId = customer.Id,
                DeviceId = device.Id,
                CreatedAt = now,
                CreatedByEmployeeId = employee.Id,
                Status = "CREATED",
                CurrencyCode = "EUR",
                Subtotal = 20m,
                TaxTotal = 0m,
                Total = 20m,
                BalanceDue = 20m
            };
            context.ServiceOrders.Add(order);
            await context.SaveChangesAsync();

            var orderItem = new ServiceOrderItemRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = order.Id,
                CatalogItemId = product.Id,
                ItemType = "PRODUCT",
                NameSnapshot = product.Name,
                Quantity = 5,
                UnitPrice = 20m,
                Discount = 0m,
                TaxableAmount = 100m,
                TaxAmount = 0m,
                LineTotal = 100m
            };
            var inventory = new ShopInventoryRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                IsQuantityTrackedProduct = true,
                QuantityOnHand = 0,
                QuantityReserved = 0
            };
            context.AddRange(orderItem, inventory);
            await context.SaveChangesAsync();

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
                Reason = "Initial reservation test stock"
            });
            await context.SaveChangesAsync();

            InventoryReservationRecord reservation;
            await using (var reservationTransaction = await context.Database.BeginTransactionAsync())
            {
                reservation = new InventoryReservationRecord
                {
                    CompanyId = company.Id,
                    ShopId = shop.Id,
                    ServiceOrderId = order.Id,
                    CreatedByEmployeeId = employee.Id,
                    CreatedAt = now,
                    Status = "ACTIVE"
                };
                context.InventoryReservations.Add(reservation);
                await context.SaveChangesAsync();

                var reservationLine = new InventoryReservationLineRecord
                {
                    CompanyId = company.Id,
                    ShopId = shop.Id,
                    ServiceOrderId = order.Id,
                    ReservationId = reservation.Id,
                    ServiceOrderItemId = orderItem.Id,
                    ProductCatalogItemId = product.Id,
                    ShopInventoryId = inventory.Id,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 5,
                    QuantityReserved = 4
                };
                context.InventoryReservationLines.Add(reservationLine);
                await context.SaveChangesAsync();

                reservationLine.QuantityConsumed = 2;
                inventory.QuantityOnHand = 3;
                var consumptionMovement = new InventoryMovementRecord
                {
                    CompanyId = company.Id,
                    ShopId = shop.Id,
                    ProductCatalogItemId = product.Id,
                    ShopInventoryId = inventory.Id,
                    InventoryReservationLineId = reservationLine.Id,
                    QuantityDelta = -2,
                    MovementKind = "SERVICE_CONSUMPTION",
                    EmployeeId = employee.Id,
                    OccurredAt = now.AddSeconds(1),
                    Reason = "Reservation consumption"
                };
                context.InventoryMovements.Add(consumptionMovement);
                await context.SaveChangesAsync();

                reservationLine.QuantityReversed = 1;
                reservationLine.QuantityReleased = 1;
                inventory.QuantityOnHand = 4;
                context.InventoryMovements.Add(new InventoryMovementRecord
                {
                    CompanyId = company.Id,
                    ShopId = shop.Id,
                    ProductCatalogItemId = product.Id,
                    ShopInventoryId = inventory.Id,
                    InventoryReservationLineId = reservationLine.Id,
                    ReversalOfInventoryMovementId = consumptionMovement.Id,
                    QuantityDelta = 1,
                    MovementKind = "SERVICE_CONSUMPTION_REVERSAL",
                    EmployeeId = employee.Id,
                    OccurredAt = now.AddSeconds(2),
                    Reason = "Reservation consumption reversal"
                });
                await context.SaveChangesAsync();
                await reservationTransaction.CommitAsync();
            }

            var repository = new StockReservationsRepository(context);
            var result = await repository.ListAsync(company.Id, shop.Id);

            var line = Assert.Single(result.Items);
            Assert.Equal(product.Id.ToString(), line.ProductId);
            Assert.Equal("Reserved Memory", line.ProductName);
            Assert.Equal("SKU-00000004", line.Sku);
            Assert.Equal("SERVICE_ORDER", line.SourceType);
            Assert.Equal("SO-42", line.SourceReference);
            Assert.Equal("PARTIALLY_CONSUMED", line.ReservationStatus);
            Assert.Equal(5, line.QuantityRequested);
            Assert.Equal(4, line.QuantityReserved);
            Assert.Equal(2, line.QuantityConsumed);
            Assert.Equal(1, line.QuantityReversed);
            Assert.Equal(1, line.QuantityReleased);
            Assert.Equal(2, line.RemainingReserved);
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
}
