using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Finance.CashClosing;
using Npgsql;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class FinancialReconciliationPersistenceTests
{
    [PostgreSqlFact]
    public async Task RunServiceOrderBalanceCheck_PersistsMismatchAndArrayOfSourceReferences()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_financial_reconciliation_{Guid.NewGuid():N}";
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
            var history = new ServiceOrderHistoryRepository(
                context,
                new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var creation = new ServiceOrderCreationRepository(context, history, session, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Reconciliation Manager", "MANAGER");
            var command = new CreateServiceOrderCommand(
                seed.CustomerId,
                seed.DeviceId,
                null,
                [seed.FaultId],
                [new ServiceOrderCreationLine(seed.CatalogItemId, 1)],
                null,
                null,
                null,
                Guid.NewGuid());

            var created = await creation.CreateAsync(command, actor);
            var serviceOrderId = long.Parse(created.Resource.Id, System.Globalization.CultureInfo.InvariantCulture);

            var otherShop = new ShopRecord
            {
                CompanyId = seed.CompanyId,
                Code = "OTHER",
                Name = "Other Shop",
                TimeZone = "Europe/Dublin",
                IsActive = true
            };
            context.Shops.Add(otherShop);
            await context.SaveChangesAsync();
            var otherShopCreation = new ServiceOrderCreationRepository(
                context, history, new TestShopSession(seed.CompanyId, otherShop.Id), TimeProvider.System);
            var otherShopOrder = await otherShopCreation.CreateAsync(
                command with { IdempotencyKey = Guid.NewGuid() }, actor);
            var otherShopOrderId = long.Parse(
                otherShopOrder.Resource.Id, System.Globalization.CultureInfo.InvariantCulture);
            await context.ServiceOrders
                .Where(order => order.Id == otherShopOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(order => order.BalanceDue, 0m));

            var destinationShop = new ShopRecord
            {
                CompanyId = seed.CompanyId,
                Code = "DEST",
                Name = "Destination Shop",
                TimeZone = "Europe/Dublin",
                IsActive = true
            };
            context.Shops.Add(destinationShop);
            await context.SaveChangesAsync();

            var cashMethod = await context.PaymentMethods.SingleAsync(method => method.Code == "CASH");
            context.ShopPaymentMethods.Add(new ShopPaymentMethodRecord
            {
                ShopId = seed.ShopId,
                PaymentMethodId = cashMethod.Id,
                Enabled = true
            });
            await context.SaveChangesAsync();

            var payment = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                ServiceOrderId = serviceOrderId,
                Kind = "PAYMENT",
                AmountApplied = 10m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var paymentTransaction = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(payment);
                await context.SaveChangesAsync();
                context.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = payment.Id,
                    PaymentMethodId = cashMethod.Id,
                    AmountApplied = 10m,
                    AmountTendered = 10m,
                    ChangeAmount = 0m
                });
                await context.SaveChangesAsync();
                payment.Status = "SETTLED";
                payment.SettledAt = DateTime.UtcNow;
                await context.SaveChangesAsync();
                await paymentTransaction.CommitAsync();
            }
            context.ChangeTracker.Clear();

            var depositRepository = new ServiceDepositRepository(
                context,
                session,
                history,
                new ServiceOrderSettlementStockConsumer(context),
                TimeProvider.System);
            var deposit = await depositRepository.CreateAsync(
                new CreateServiceDepositCommand(
                    serviceOrderId,
                    "BOOKING_ADVANCE",
                    20m,
                    "Reconciliation test deposit terms.",
                    null,
                    null,
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid()),
                actor);
            await depositRepository.RecordReceiptAsync(
                new RecordServiceDepositReceiptCommand(
                    serviceOrderId,
                    long.Parse(deposit.Id, System.Globalization.CultureInfo.InvariantCulture),
                    [new PaymentReceiptAllocation("CASH", 15m, 15m, 0m)],
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid()),
                actor);
            await context.ServiceOrders
                .Where(order => order.Id == serviceOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(
                    order => order.BalanceDue,
                    order => order.Total - 10m));
            context.ChangeTracker.Clear();
            var application = await depositRepository.ApplyAsync(
                new ApplyServiceDepositCommand(
                    serviceOrderId,
                    long.Parse(deposit.Id, System.Globalization.CultureInfo.InvariantCulture),
                    null,
                    5m,
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid()),
                actor);
            var depositApplicationId = long.Parse(
                application.Id, System.Globalization.CultureInfo.InvariantCulture);
            context.ChangeTracker.Clear();

            await context.ServiceOrders
                .Where(order => order.Id == serviceOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(order => order.ShopId, destinationShop.Id));
            await context.ServiceDeposits
                .Where(item => item.ServiceOrderId == serviceOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.ShopId, destinationShop.Id));
            context.ChangeTracker.Clear();
            await context.ServiceDeposits
                .Where(item => item.ServiceOrderId == serviceOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.AvailableHeld, 9m));
            context.ChangeTracker.Clear();

            var orderTotal = await context.ServiceOrders
                .Where(order => order.Id == serviceOrderId)
                .Select(order => order.Total)
                .SingleAsync();
            var expectedBalance = orderTotal - 10m - 5m;
            var observedBalance = expectedBalance - 10m;
            await context.ServiceOrders
                .Where(order => order.Id == serviceOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(order => order.BalanceDue, observedBalance));

            var destinationSession = new TestShopSession(seed.CompanyId, destinationShop.Id);
            var repository = new FinancialReconciliationRepository(context, destinationSession, TimeProvider.System);
            var result = await repository.RunServiceOrderBalanceCheckAsync(actor);

            Assert.Equal("FAILED", result.Status);
            Assert.Equal(2, result.ErrorCount);
            Assert.DoesNotContain(result.Findings, item =>
                item.CheckCode == "PAYMENT_TRANSACTION_INTEGRITY_MISMATCH");
            Assert.DoesNotContain(result.Findings, item =>
                item.CheckCode == "PAYMENT_REFUND_CAPACITY_EXCEEDED");
            var finding = Assert.Single(result.Findings, item =>
                item.CheckCode == "SERVICE_ORDER_BALANCE_MISMATCH");
            var depositFinding = Assert.Single(result.Findings, item =>
                item.CheckCode == "SERVICE_DEPOSIT_LIABILITY_MISMATCH");
            Assert.Equal(10m, depositFinding.ExpectedAmount);
            Assert.Equal(9m, depositFinding.ObservedAmount);
            Assert.Equal("SERVICE_ORDER", finding.AggregateType);
            Assert.Equal(serviceOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture), finding.AggregateId);
            Assert.NotEqual(otherShopOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture), finding.AggregateId);
            Assert.Equal(expectedBalance, finding.ExpectedAmount);
            Assert.Equal(observedBalance, finding.ObservedAmount);
            Assert.Equal(observedBalance, await context.ServiceOrders
                .Where(order => order.Id == serviceOrderId)
                .Select(order => order.BalanceDue)
                .SingleAsync());

            var persistedRun = await context.FinancialReconciliationRuns.SingleAsync();
            Assert.Equal("FAILED", persistedRun.Status);
            Assert.Equal(seed.CompanyId, persistedRun.CompanyId);
            Assert.Equal(destinationShop.Id, persistedRun.ShopId);
            Assert.Equal(seed.EmployeeId, persistedRun.InitiatedByEmployeeId);
            Assert.Equal("FIN-01-V5", persistedRun.CheckSetVersion);
            Assert.Equal(2, persistedRun.ErrorCount);

            var persistedFinding = await context.FinancialReconciliationFindings
                .SingleAsync(item => item.CheckCode == "SERVICE_ORDER_BALANCE_MISMATCH");
            using var sourceReferences = JsonDocument.Parse(persistedFinding.SourceReferencesJson);
            Assert.Equal(JsonValueKind.Array, sourceReferences.RootElement.ValueKind);
            var sourceEntries = sourceReferences.RootElement.EnumerateArray().ToArray();
            Assert.Equal(3, sourceEntries.Length);
            Assert.Contains(sourceEntries, source =>
                source.GetProperty("sourceType").GetString() == "SERVICE_ORDER" &&
                source.GetProperty("sourceId").GetInt64() == serviceOrderId);
            Assert.Contains(sourceEntries, source =>
                source.GetProperty("sourceType").GetString() == "PAYMENT_TRANSACTION" &&
                source.GetProperty("sourceId").GetInt64() == payment.Id);
            Assert.Contains(sourceEntries, source =>
                source.GetProperty("sourceType").GetString() == "DEPOSIT_APPLICATION" &&
                source.GetProperty("sourceId").GetInt64() == depositApplicationId);

            await context.ServiceOrders
                .Where(order => order.Id == serviceOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(order => order.BalanceDue, expectedBalance));
            await context.ServiceDeposits
                .Where(item => item.ServiceOrderId == serviceOrderId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.AvailableHeld, 10m));
            var passed = await repository.RunServiceOrderBalanceCheckAsync(actor);
            Assert.Equal("PASSED", passed.Status);
            Assert.Equal(0, passed.ErrorCount);
            Assert.Empty(passed.Findings);
            Assert.Equal(2, await context.FinancialReconciliationRuns.CountAsync());
            Assert.Equal(2, await context.FinancialReconciliationFindings.CountAsync());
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
    public async Task RunServiceOrderBalanceCheck_PersistsDailyCashClosingMismatchWithoutMutatingClosedSnapshot()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_cash_reconciliation_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connection)
                .Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context);
            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Reconciliation Manager", "MANAGER");
            var cashClosing = new CashClosingRepository(context, session, TimeProvider.System);

            await cashClosing.OpenAsync(
                new OpenDailyClosingCommand(100m, null, Guid.NewGuid()),
                actor);
            var closed = await cashClosing.CloseAsync(
                new CloseDailyClosingCommand(
                    [new CashCountDenomination(10m, 10)],
                    null,
                    null,
                    Guid.NewGuid()),
                actor);
            var closingId = long.Parse(
                closed.Id,
                System.Globalization.CultureInfo.InvariantCulture);

            Assert.Equal("CLOSED", closed.Status);
            Assert.Equal(100m, closed.ExpectedCash);
            Assert.Equal(100m, closed.CountedCash);

            var history = new ServiceOrderHistoryRepository(
                context,
                new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var creation = new ServiceOrderCreationRepository(
                context,
                history,
                session,
                TimeProvider.System);
            var createdOrder = await creation.CreateAsync(
                new CreateServiceOrderCommand(
                    seed.CustomerId,
                    seed.DeviceId,
                    null,
                    [seed.FaultId],
                    [new ServiceOrderCreationLine(seed.CatalogItemId, 1)],
                    null,
                    null,
                    null,
                    Guid.NewGuid()),
                actor);
            var serviceOrderId = long.Parse(
                createdOrder.Resource.Id,
                System.Globalization.CultureInfo.InvariantCulture);

            var cashMethod = await context.PaymentMethods.SingleAsync(method => method.Code == "CASH");
            context.ShopPaymentMethods.Add(new ShopPaymentMethodRecord
            {
                ShopId = seed.ShopId,
                PaymentMethodId = cashMethod.Id,
                Enabled = true
            });
            await context.SaveChangesAsync();

            var businessDate = DateOnly.Parse(
                closed.BusinessDate,
                System.Globalization.CultureInfo.InvariantCulture);
            var settledAt = TimeZoneInfo.ConvertTimeToUtc(
                businessDate.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Unspecified),
                TimeZoneInfo.FindSystemTimeZoneById("Europe/Dublin"));
            var payment = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                ServiceOrderId = serviceOrderId,
                Kind = "PAYMENT",
                AmountApplied = 20m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = settledAt
            };
            await using (var paymentTransaction = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(payment);
                await context.SaveChangesAsync();
                context.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = payment.Id,
                    PaymentMethodId = cashMethod.Id,
                    AmountApplied = 20m,
                    AmountTendered = 20m,
                    ChangeAmount = 0m
                });
                await context.SaveChangesAsync();
                payment.Status = "SETTLED";
                payment.SettledAt = settledAt;
                await context.SaveChangesAsync();
                await paymentTransaction.CommitAsync();
            }
            context.ChangeTracker.Clear();

            var reconciliation = new FinancialReconciliationRepository(
                context,
                session,
                TimeProvider.System);
            var result = await reconciliation.RunServiceOrderBalanceCheckAsync(actor);

            Assert.Equal("FAILED", result.Status);
            var finding = Assert.Single(
                result.Findings,
                item => item.CheckCode == "DAILY_CASH_CLOSING_MISMATCH");
            Assert.Equal("DAILY_CLOSING", finding.AggregateType);
            Assert.Equal(
                closingId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                finding.AggregateId);
            Assert.Equal(120m, finding.ExpectedAmount);
            Assert.Equal(100m, finding.ObservedAmount);

            var persistedClosing = await context.DailyClosings
                .AsNoTracking()
                .SingleAsync(item => item.Id == closingId);
            Assert.Equal("CLOSED", persistedClosing.Status);
            Assert.Equal(100m, persistedClosing.ExpectedCash);
            Assert.Equal(100m, persistedClosing.CountedCash);
            Assert.Equal(0m, persistedClosing.CashVariance);
            Assert.Null(persistedClosing.VarianceReason);

            var persistedFinding = await context.FinancialReconciliationFindings
                .SingleAsync(item => item.CheckCode == "DAILY_CASH_CLOSING_MISMATCH");
            using var sourceReferences = JsonDocument.Parse(persistedFinding.SourceReferencesJson);
            var sources = sourceReferences.RootElement.EnumerateArray().ToArray();
            Assert.Contains(sources, source =>
                source.GetProperty("sourceType").GetString() == "DAILY_CLOSING" &&
                source.GetProperty("sourceId").GetInt64() == closingId);
            Assert.Contains(sources, source =>
                source.GetProperty("sourceType").GetString() == "PAYMENT_TRANSACTION" &&
                source.GetProperty("sourceId").GetInt64() == payment.Id);
            Assert.Contains(sources, source =>
                source.GetProperty("sourceType").GetString() == "PAYMENT_ALLOCATION");
            Assert.Contains(sources, source =>
                source.GetProperty("sourceType").GetString() == "DAILY_CLOSING_CASH_COUNT");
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
            Name = "Reconciliation Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "RECON",
            Name = "Reconciliation Shop",
            TimeZone = "Europe/Dublin",
            IsActive = true
        };
        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Test",
            LastName = "Customer",
            ContactNo = "+353000000099"
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "recon001",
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
            PhoneE164 = "+353000000099",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var device = new DeviceRecord
        {
            CompanyId = company.Id,
            Brand = "Test",
            Model = "Laptop",
            SerialNumber = "RECON-DEVICE",
            IsActive = true
        };
        var fault = new FaultRecord
        {
            CompanyId = company.Id,
            SequenceNumber = 1,
            Code = "RECON",
            Description = "Test fault",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var service = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "SERVICE",
            Name = "Repair",
            ListPrice = 50m,
            ServiceDescription = "Repair service",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(customer, device, fault, service);
        await context.SaveChangesAsync();

        return new Seed(company.Id, shop.Id, customer.Id, device.Id, fault.Id, service.Id, employee.Id);
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long CustomerId,
        long DeviceId,
        long FaultId,
        long CatalogItemId,
        long EmployeeId);

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
