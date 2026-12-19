using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class FinancialReconciliationSalesStockTests
{
    [PostgreSqlFact]
    public async Task RunReconciliation_ValidatesSaleConsumptionAgainstSettlementAndSaleItemQuantities()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_financial_sales_stock_{Guid.NewGuid():N}";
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

            var company = new CompanyRecord { Name = "Financial Sales Stock Test", Address = "Test", ContactOne = "Test", IsActive = true };
            context.Companies.Add(company);
            await context.SaveChangesAsync();
            var shop = new ShopRecord { CompanyId = company.Id, Code = "FIN-STOCK", Name = "Financial Stock Shop", TimeZone = "Europe/Dublin", IsActive = true };
            var person = new PersonRecord { CompanyId = company.Id, FirstName = "Test", LastName = "Customer", ContactNo = "+353000000091" };
            var employee = new EmployeeRecord { CompanyId = company.Id, EmployeeCode = "fin-stock-employee", PasswordHash = "unused", IsActive = true, CreatedAt = now, UpdatedAt = now };
            context.AddRange(shop, person, employee);
            await context.SaveChangesAsync();

            var customer = new CustomerRecord { CompanyId = company.Id, PersonId = person.Id, PhoneE164 = "+353000000091", IsActive = true, CreatedAt = now, UpdatedAt = now };
            var category = new ProductCategoryRecord { CompanyId = company.Id, Name = "Reconciliation Hardware", Code = "RECON-HARDWARE", IsActive = true, CreatedAt = now, UpdatedAt = now };
            context.AddRange(customer, category);
            await context.SaveChangesAsync();

            var product = new CatalogItemRecord
            {
                CompanyId = company.Id,
                Kind = "PRODUCT",
                Name = "Reconciliation Memory",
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
                DescriptionSnapshot = "Reconciliation Memory",
                Quantity = 5,
                UnitPrice = 10m,
                LineTotal = 50m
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
            context.AddRange(saleItem, inventory);
            await context.SaveChangesAsync();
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
                Reason = "Initial reconciliation test stock receipt."
            });
            inventory.QuantityOnHand = 5;
            await context.SaveChangesAsync();

            var cashMethod = await context.PaymentMethods.SingleAsync(method => method.Code == "CASH");
            context.ShopPaymentMethods.Add(new ShopPaymentMethodRecord { ShopId = shop.Id, PaymentMethodId = cashMethod.Id, Enabled = true });
            await context.SaveChangesAsync();

            var actor = new ValidatedEmployee(employee.Id, "Reconciliation Manager", "MANAGER");
            var repository = new FinancialReconciliationRepository(context, new TestShopSession(company.Id, shop.Id), TimeProvider.System);

            await AddSettledCashPaymentAsync(context, company.Id, shop.Id, employee.Id, sale.Id, cashMethod.Id, 20m, now);
            var partialRun = await repository.RunServiceOrderBalanceCheckAsync(actor);
            Assert.Equal("PASSED", partialRun.Status);
            Assert.DoesNotContain(partialRun.Findings, finding => finding.CheckCode == "SALE_SETTLEMENT_STOCK_MISMATCH");

            await AddSettledCashPaymentAsync(context, company.Id, shop.Id, employee.Id, sale.Id, cashMethod.Id, 30m, now.AddMinutes(1));
            context.ChangeTracker.Clear();
            var missingRun = await repository.RunServiceOrderBalanceCheckAsync(actor);
            Assert.Equal("FAILED", missingRun.Status);
            var missing = Assert.Single(missingRun.Findings, finding => finding.CheckCode == "SALE_SETTLEMENT_STOCK_MISMATCH");
            Assert.Equal(saleItem.Id.ToString(), missing.AggregateId);
            Assert.Null(missing.ExpectedAmount);
            Assert.Null(missing.ObservedAmount);
            Assert.Equal(5L, missing.ExpectedQuantity);
            Assert.Equal(0L, missing.ObservedQuantity);
            Assert.Null(missing.CurrencyCode);

            context.InventoryMovements.Add(new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = inventory.Id,
                QuantityDelta = -5,
                MovementKind = "SALE_CONSUMPTION",
                EmployeeId = employee.Id,
                OccurredAt = now.AddMinutes(1),
                Reason = $"Sale {sale.Id} full settlement.",
                SaleId = sale.Id,
                SaleItemId = saleItem.Id
            });
            var reconciledInventory = await context.ShopInventories
                .SingleAsync(item => item.Id == inventory.Id);
            reconciledInventory.QuantityOnHand = 0;
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var reconciledRun = await repository.RunServiceOrderBalanceCheckAsync(actor);
            Assert.Equal("PASSED", reconciledRun.Status);
            Assert.DoesNotContain(reconciledRun.Findings, finding => finding.CheckCode == "SALE_SETTLEMENT_STOCK_MISMATCH");

            context.InventoryMovements.Add(new InventoryMovementRecord
            {
                CompanyId = company.Id,
                ShopId = shop.Id,
                ProductCatalogItemId = product.Id,
                ShopInventoryId = inventory.Id,
                QuantityDelta = -1,
                MovementKind = "SALE_CONSUMPTION",
                EmployeeId = employee.Id,
                OccurredAt = now.AddMinutes(2),
                Reason = $"Duplicate Sale {sale.Id} consumption.",
                SaleId = sale.Id,
                SaleItemId = saleItem.Id
            });
            var persistedInventory = await context.ShopInventories
                .SingleAsync(item => item.Id == inventory.Id);
            persistedInventory.QuantityOnHand = -1;
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var duplicateRun = await repository.RunServiceOrderBalanceCheckAsync(actor);
            Assert.Equal("FAILED", duplicateRun.Status);
            var duplicate = Assert.Single(duplicateRun.Findings, finding => finding.CheckCode == "SALE_SETTLEMENT_STOCK_MISMATCH");
            Assert.Equal(5L, duplicate.ExpectedQuantity);
            Assert.Equal(6L, duplicate.ObservedQuantity);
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

    private static async Task AddSettledCashPaymentAsync(
        PcHouseStoreDbContext context, long companyId, long shopId, long employeeId,
        long saleId, long paymentMethodId, decimal amount, DateTime createdAt)
    {
        var payment = new PaymentTransactionRecord
        {
            CompanyId = companyId,
            ShopId = shopId,
            EmployeeId = employeeId,
            SaleId = saleId,
            Kind = "PAYMENT",
            AmountApplied = amount,
            CurrencyCode = "EUR",
            Status = "PENDING",
            CreatedAt = createdAt
        };
        await using var transaction = await context.Database.BeginTransactionAsync();
        context.PaymentTransactions.Add(payment);
        await context.SaveChangesAsync();
        context.PaymentAllocations.Add(new PaymentAllocationRecord
        {
            PaymentTransactionId = payment.Id,
            PaymentMethodId = paymentMethodId,
            AmountApplied = amount,
            AmountTendered = amount,
            ChangeAmount = 0m
        });
        await context.SaveChangesAsync();
        payment.Status = "SETTLED";
        payment.SettledAt = createdAt;
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
