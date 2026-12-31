using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Stock.Reporting;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockInventoryBalancesRepositoryTests
{
    [PostgreSqlFact]
    public async Task ListAsync_IsShopScopedAndSeparatesNegativeOnHandFromReservationDeficit()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_balances_{Guid.NewGuid():N}";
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
                Name = "Stock Balances Test",
                Address = "Test",
                ContactOne = "Test",
                IsActive = true
            };
            context.Companies.Add(company);
            await context.SaveChangesAsync();

            var shop = new ShopRecord { CompanyId = company.Id, Code = "BALANCE", Name = "Balance Shop", IsActive = true };
            var otherShop = new ShopRecord { CompanyId = company.Id, Code = "OTHER", Name = "Other Shop", IsActive = true };
            var employee = new EmployeeRecord
            {
                CompanyId = company.Id,
                EmployeeCode = "balance-employee",
                PasswordHash = "unused",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            var person = new PersonRecord
            {
                CompanyId = company.Id,
                FirstName = "Balance",
                LastName = "Customer",
                ContactNo = "+353000000004"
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
            context.AddRange(shop, otherShop, employee, person, category);
            await context.SaveChangesAsync();

            var negativeProduct = Product(company.Id, category.Id, "Negative stock", "SKU-00000001", now);
            var reservedProduct = Product(company.Id, category.Id, "Reserved stock", "SKU-00000002", now);
            var serializedProduct = new CatalogItemRecord
            {
                CompanyId = company.Id,
                Kind = "PRODUCT",
                Name = "Serialized refurbished unit",
                Sku = "SKU-00000003",
                ListPrice = 100m,
                ProductCategoryId = category.Id,
                InventoryTrackingMode = "SERIALIZED_UNIT",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            context.CatalogItems.AddRange(negativeProduct, reservedProduct, serializedProduct);
            await context.SaveChangesAsync();

            var customer = new CustomerRecord
            {
                CompanyId = company.Id,
                PersonId = person.Id,
                PhoneE164 = "+353000000004",
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            var device = new DeviceRecord
            {
                CompanyId = company.Id,
                Brand = "Test",
                Model = "Laptop",
                SerialNumber = "BALANCE-DEVICE",
                IsActive = true
            };
            context.AddRange(customer, device);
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
                Subtotal = 10m,
                TaxTotal = 0m,
                Total = 10m,
                BalanceDue = 10m
            };
            context.ServiceOrders.Add(order);
            await context.SaveChangesAsync();

            var orderItem = new ServiceOrderItemRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = order.Id,
                CatalogItemId = reservedProduct.Id,
                ItemType = "PRODUCT",
                NameSnapshot = reservedProduct.Name,
                Quantity = 5,
                UnitPrice = 10m,
                Discount = 0m,
                TaxableAmount = 50m,
                TaxAmount = 0m,
                LineTotal = 50m
            };
            var negativeInventory = Inventory(company.Id, shop.Id, negativeProduct.Id, 0, 0);
            var reservedInventory = Inventory(company.Id, shop.Id, reservedProduct.Id, 0, 0);
            var otherShopInventory = Inventory(company.Id, otherShop.Id, reservedProduct.Id, 0, 0);
            context.AddRange(orderItem, negativeInventory, reservedInventory, otherShopInventory);
            await context.SaveChangesAsync();

            reservedInventory.QuantityOnHand = 5;
            context.InventoryMovements.Add(Movement(
                company.Id, shop.Id, reservedProduct.Id, reservedInventory.Id, 5,
                "RECEIPT", employee.Id, now, "Initial reservation stock"));
            await context.SaveChangesAsync();

            await using (var reservationTransaction = await context.Database.BeginTransactionAsync())
            {
                var reservation = new InventoryReservationRecord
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
                context.InventoryReservationLines.Add(new InventoryReservationLineRecord
                {
                    CompanyId = company.Id,
                    ShopId = shop.Id,
                    ServiceOrderId = order.Id,
                    ReservationId = reservation.Id,
                    ServiceOrderItemId = orderItem.Id,
                    ProductCatalogItemId = reservedProduct.Id,
                    ShopInventoryId = reservedInventory.Id,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = 5,
                    QuantityReserved = 5
                });
                await context.SaveChangesAsync();
                await reservationTransaction.CommitAsync();
            }

            negativeInventory.QuantityOnHand = -2;
            reservedInventory.QuantityOnHand = 3;
            otherShopInventory.QuantityOnHand = 7;
            context.InventoryMovements.AddRange(
                Movement(company.Id, shop.Id, negativeProduct.Id, negativeInventory.Id, -2, "ADJUSTMENT_OUT", employee.Id, now, "Negative stock test"),
                Movement(company.Id, shop.Id, reservedProduct.Id, reservedInventory.Id, -2, "ADJUSTMENT_OUT", employee.Id, now, "Reserved stock adjustment"),
                Movement(company.Id, otherShop.Id, reservedProduct.Id, otherShopInventory.Id, 7, "RECEIPT", employee.Id, now, "Other Shop stock test"));
            await context.SaveChangesAsync();

            var repository = new StockInventoryBalancesRepository(context);
            var result = await repository.ListAsync(company.Id, shop.Id, new StockInventoryBalancesQuery());
            Assert.Equal(2, result.Items.Count);

            var negative = Assert.Single(result.Items, item => item.ProductId == negativeProduct.Id.ToString());
            Assert.Equal(-2, negative.QuantityOnHand);
            Assert.Equal(0, negative.QuantityReserved);
            Assert.Equal(-2, negative.QuantityAvailable);
            Assert.Equal(0, negative.ReservationDeficit);

            var reserved = Assert.Single(result.Items, item => item.ProductId == reservedProduct.Id.ToString());
            Assert.Equal(3, reserved.QuantityOnHand);
            Assert.Equal(5, reserved.QuantityReserved);
            Assert.Equal(-2, reserved.QuantityAvailable);
            Assert.Equal(2, reserved.ReservationDeficit);

            var search = await repository.ListAsync(company.Id, shop.Id, new StockInventoryBalancesQuery("SKU-00000002"));
            var searched = Assert.Single(search.Items);
            Assert.Equal(reservedProduct.Id.ToString(), searched.ProductId);
            Assert.Equal(3, searched.QuantityOnHand);
            Assert.Equal(5, searched.QuantityReserved);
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

    private static CatalogItemRecord Product(long companyId, long categoryId, string name, string sku, DateTime now) =>
        new()
        {
            CompanyId = companyId,
            Kind = "PRODUCT",
            Name = name,
            Sku = sku,
            ListPrice = 10m,
            ProductCategoryId = categoryId,
            InventoryTrackingMode = "QUANTITY",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

    private static ShopInventoryRecord Inventory(long companyId, long shopId, long productId, int onHand, int reserved) =>
        new()
        {
            CompanyId = companyId,
            ShopId = shopId,
            ProductCatalogItemId = productId,
            IsQuantityTrackedProduct = true,
            QuantityOnHand = onHand,
            QuantityReserved = reserved
        };

    private static InventoryMovementRecord Movement(
        long companyId, long shopId, long productId, long inventoryId, int delta,
        string kind, long employeeId, DateTime occurredAt, string reason) =>
        new()
        {
            CompanyId = companyId,
            ShopId = shopId,
            ProductCatalogItemId = productId,
            ShopInventoryId = inventoryId,
            QuantityDelta = delta,
            MovementKind = kind,
            EmployeeId = employeeId,
            OccurredAt = occurredAt,
            Reason = reason
        };
}
