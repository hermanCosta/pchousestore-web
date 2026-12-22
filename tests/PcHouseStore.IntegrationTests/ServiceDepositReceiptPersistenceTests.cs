using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Finance.CashClosing;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceDepositReceiptPersistenceTests
{
    [PostgreSqlFact]
    public async Task RecordReceiptAsync_PersistsSharedLedgerHeldBalanceHistoryAndIdempotentReplay()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_deposit_receipt_{Guid.NewGuid():N}";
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
            var balanceProjection = new PaymentBalanceProjection(context);
            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var history = new ServiceOrderHistoryRepository(
                context,
                new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var stockConsumer = new CapturingServiceOrderSettlementStockConsumer();
            var repository = new ServiceDepositRepository(
                context, session, history, stockConsumer, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Deposit Actor", "EMPLOYEE");
            var key = Guid.NewGuid();
            var command = new RecordServiceDepositReceiptCommand(
                seed.ServiceOrderId,
                seed.ServiceDepositId,
                [new PaymentReceiptAllocation("CASH", 20m, 20m, 0m)],
                new EmployeeCredentialChallenge("employee", "secret"),
                key);

            var first = await repository.RecordReceiptAsync(command, actor);
            var replay = await repository.RecordReceiptAsync(command, actor);

            Assert.Equal(first.PaymentTransactionId, replay.PaymentTransactionId);
            Assert.Equal(20m, first.AmountApplied);
            Assert.Equal(20m, first.AvailableHeld);
            Assert.Equal("PARTIALLY_FUNDED", first.DepositStatus);
            Assert.Equal(1, await context.PaymentTransactions.CountAsync());
            Assert.Equal(1, await context.PaymentAllocations.CountAsync());
            Assert.Equal(1, await context.ServiceDepositEvents.CountAsync());
            Assert.Equal(1, await context.ServiceOrderHistory.CountAsync());

            var payment = await context.PaymentTransactions.SingleAsync();
            Assert.Equal("DEPOSIT_RECEIPT", payment.Kind);
            Assert.Equal("SETTLED", payment.Status);
            Assert.Equal(seed.ServiceDepositId, payment.ServiceDepositId);
            Assert.Null(payment.ServiceOrderId);
            Assert.Equal(seed.ShopId, payment.ShopId);
            Assert.Equal(seed.EmployeeId, payment.EmployeeId);

            var allocation = await context.PaymentAllocations.SingleAsync();
            Assert.Equal(20m, allocation.AmountApplied);
            Assert.Equal(20m, allocation.AmountTendered);
            Assert.Equal(0m, allocation.ChangeAmount);

            var deposit = await context.ServiceDeposits.SingleAsync();
            Assert.Equal(20m, deposit.AvailableHeld);
            Assert.Equal("PARTIALLY_FUNDED", deposit.Status);

            var depositEvent = await context.ServiceDepositEvents.SingleAsync();
            Assert.Equal("RECEIVED", depositEvent.EventType);
            Assert.Equal(payment.Id, depositEvent.PaymentTransactionId);
            Assert.Equal(seed.ServiceDepositId, depositEvent.ServiceDepositId);
            Assert.Equal(20m, depositEvent.Amount);

            var historyEntry = await context.ServiceOrderHistory.SingleAsync();
            Assert.Equal("DEPOSIT_RECEIVED", historyEntry.EntryType);
            Assert.Equal(payment.Id, historyEntry.PaymentTransactionId);
            Assert.Equal("Verified Deposit Actor", historyEntry.EmployeeNameSnapshot);

            var second = await repository.RecordReceiptAsync(
                command with
                {
                    Allocations = [new PaymentReceiptAllocation("CARD", 30m, ProviderReference: "terminal-approval-2")],
                    IdempotencyKey = Guid.NewGuid()
                },
                actor);
            Assert.Equal(30m, second.AmountApplied);
            Assert.Equal(50m, second.AvailableHeld);
            Assert.Equal("HELD", second.DepositStatus);
            Assert.Equal(2, await context.PaymentTransactions.CountAsync());
            Assert.Equal(2, await context.PaymentAllocations.CountAsync());
            Assert.Equal("terminal-approval-2", await context.PaymentAllocations
                .Where(item => item.PaymentTransactionId != payment.Id)
                .Select(item => item.ProviderReference)
                .SingleAsync());
            Assert.Equal(100m, await context.ServiceOrders.Select(order => order.BalanceDue).SingleAsync());
            Assert.Equal(100m, (await balanceProjection.GetServiceOrderBalancesAsync(
                seed.CompanyId, [seed.ServiceOrderId]))[seed.ServiceOrderId]);
            Assert.Equal(2, await context.ServiceDepositEvents.CountAsync());
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync());

            var applicationKey = Guid.NewGuid();
            var applicationCommand = new ApplyServiceDepositCommand(
                seed.ServiceOrderId,
                seed.ServiceDepositId,
                null,
                30m,
                new EmployeeCredentialChallenge("employee", "secret"),
                applicationKey);
            var application = await repository.ApplyAsync(applicationCommand, actor);
            var applicationReplay = await repository.ApplyAsync(applicationCommand, actor);

            Assert.Equal(application.Id, applicationReplay.Id);
            Assert.Equal(30m, application.AmountApplied);
            Assert.Equal(20m, application.AvailableHeld);
            Assert.Equal("PARTIALLY_DISPOSED", application.DepositStatus);
            Assert.Equal(70m, application.BalanceDue);
            Assert.Equal(1, await context.DepositApplications.CountAsync());
            Assert.Equal(3, await context.ServiceDepositEvents.CountAsync());
            Assert.Equal(3, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(20m, await context.ServiceDeposits.Select(item => item.AvailableHeld).SingleAsync());
            Assert.Equal(70m, await context.ServiceOrders.Select(order => order.BalanceDue).SingleAsync());
            Assert.Equal(70m, (await balanceProjection.GetServiceOrderBalancesAsync(
                seed.CompanyId, [seed.ServiceOrderId]))[seed.ServiceOrderId]);
            var appliedEvent = await context.ServiceDepositEvents.SingleAsync(item => item.EventType == "APPLIED");
            Assert.Equal(30m, appliedEvent.Amount);
            Assert.Equal(await context.DepositApplications.Select(item => item.Id).SingleAsync(),
                appliedEvent.DepositApplicationId);
            var applicationHistory = await context.ServiceOrderHistory.SingleAsync(item => item.EntryType == "DEPOSIT_APPLIED");
            Assert.Equal(appliedEvent.DepositApplicationId, applicationHistory.DepositApplicationId);

            var manager = new ValidatedEmployee(seed.EmployeeId, "Verified Deposit Manager", "MANAGER");
            var forfeitureCommand = new ForfeitServiceDepositCommand(
                seed.ServiceOrderId,
                seed.ServiceDepositId,
                10m,
                "Customer accepted the disclosed non-recoverable supplier cost.",
                "supplier-invoice:INV-100",
                new EmployeeCredentialChallenge("manager", "secret"),
                Guid.NewGuid());
            var forfeiture = await repository.ForfeitAsync(forfeitureCommand, manager);
            var forfeitureReplay = await repository.ForfeitAsync(forfeitureCommand, manager);

            Assert.Equal(forfeiture.EventId, forfeitureReplay.EventId);
            Assert.Equal(10m, forfeiture.Amount);
            Assert.Equal(10m, forfeiture.AvailableHeld);
            Assert.Equal("PARTIALLY_DISPOSED", forfeiture.DepositStatus);
            Assert.Equal(4, await context.ServiceDepositEvents.CountAsync());
            Assert.Equal(4, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(10m, await context.ServiceDeposits.Select(item => item.AvailableHeld).SingleAsync());
            Assert.Equal(70m, await context.ServiceOrders.Select(order => order.BalanceDue).SingleAsync());
            var forfeitedEvent = await context.ServiceDepositEvents.SingleAsync(item => item.EventType == "FORFEITED");
            Assert.Equal(10m, forfeitedEvent.Amount);
            Assert.Equal("supplier-invoice:INV-100", forfeitedEvent.EvidenceReference);
            Assert.Equal("Customer accepted the booking advance terms.", forfeitedEvent.TermsSnapshot);
            Assert.Equal("Customer accepted the disclosed non-recoverable supplier cost.", forfeitedEvent.Reason);
            var forfeitureHistory = await context.ServiceOrderHistory.SingleAsync(item => item.EntryType == "DEPOSIT_FORFEITED");
            Assert.NotNull(forfeitureHistory.ServiceOrderEventId);

            var overTarget = await Assert.ThrowsAsync<ServiceDepositException>(() =>
                repository.RecordReceiptAsync(
                    command with
                    {
                        Allocations = [new PaymentReceiptAllocation("CASH", 1m, 1m, 0m)],
                        IdempotencyKey = Guid.NewGuid()
                    },
                    actor));
            Assert.Equal(422, overTarget.StatusCode);
            Assert.Equal("deposit_target_exceeded", overTarget.Code);
            Assert.Equal(2, await context.PaymentTransactions.CountAsync());
            Assert.Equal(10m, await context.ServiceDeposits.Select(item => item.AvailableHeld).SingleAsync());

            var originalCashReceipt = await context.PaymentTransactions
                .Where(item => item.ServiceDepositId == seed.ServiceDepositId &&
                               item.Kind == "DEPOSIT_RECEIPT" &&
                               item.Status == "SETTLED")
                .OrderBy(item => item.Id)
                .FirstAsync();
            var originalCashAllocation = await (
                from originalAllocationRow in context.PaymentAllocations
                join method in context.PaymentMethods
                    on originalAllocationRow.PaymentMethodId equals method.Id
                where originalAllocationRow.PaymentTransactionId == originalCashReceipt.Id &&
                      method.Code == "CASH"
                select originalAllocationRow).SingleAsync();
            var refundRepository = new PaymentRefundRepository(
                context, session, history, TimeProvider.System);
            var pendingRefund = await refundRepository.CreatePendingAsync(
                new CreatePaymentRefundCommand(
                    "SERVICE_DEPOSIT",
                    seed.ServiceDepositId,
                    originalCashReceipt.Id,
                    [new PaymentRefundAllocationRequest(originalCashAllocation.Id, 10m)],
                    "Customer requested a partial deposit refund.",
                    null,
                    Guid.NewGuid()),
                actor);
            Assert.Equal("PENDING", pendingRefund.Status);
            var pendingRefundHistory = await context.ServiceOrderHistory
                .SingleAsync(item => item.ServiceOrderId == seed.ServiceOrderId &&
                                     item.EntryType == "DEPOSIT_REFUND_PENDING");
            Assert.NotNull(pendingRefundHistory.ServiceOrderEventId);
            Assert.Null(pendingRefundHistory.PaymentTransactionId);
            Assert.Equal(
                "DEPOSIT_REFUND_PENDING",
                (await context.ServiceOrderEvents.SingleAsync(
                    item => item.Id == pendingRefundHistory.ServiceOrderEventId)).EventType);
            Assert.Equal(1, await context.ServiceOrderHistory.CountAsync(
                item => item.ServiceOrderId == seed.ServiceOrderId &&
                        item.EntryType == "DEPOSIT_REFUND_PENDING"));
            var voidedRefund = await refundRepository.VoidPendingAsync(
                new VoidPaymentRefundCommand(
                    long.Parse(pendingRefund.TransactionId),
                    "Customer withdrew the deposit refund request.",
                    null,
                    Guid.NewGuid()),
                actor);
            Assert.Equal("VOIDED", voidedRefund.Status);
            var voidedRefundHistory = await context.ServiceOrderHistory
                .SingleAsync(item => item.ServiceOrderId == seed.ServiceOrderId &&
                                     item.EntryType == "DEPOSIT_REFUND_VOIDED");
            Assert.Equal(long.Parse(voidedRefund.TransactionId), voidedRefundHistory.PaymentTransactionId);
            Assert.Null(voidedRefundHistory.ServiceOrderEventId);

            var replacementPendingRefund = await refundRepository.CreatePendingAsync(
                new CreatePaymentRefundCommand(
                    "SERVICE_DEPOSIT",
                    seed.ServiceDepositId,
                    originalCashReceipt.Id,
                    [new PaymentRefundAllocationRequest(originalCashAllocation.Id, 10m)],
                    "Customer confirmed the deposit refund request.",
                    null,
                    Guid.NewGuid()),
                actor);
            Assert.Equal("PENDING", replacementPendingRefund.Status);
            var settledRefund = await refundRepository.SettleAsync(
                new SettlePaymentRefundCommand(
                    long.Parse(replacementPendingRefund.TransactionId),
                    [new SettlePaymentRefundAllocationRequest(
                        long.Parse(Assert.Single(replacementPendingRefund.Allocations).Id),
                        10m,
                        null,
                        null)],
                    null,
                    Guid.NewGuid()),
                actor);
            Assert.Equal("SETTLED", settledRefund.Status);
            var settledRefundHistory = await context.ServiceOrderHistory
                .SingleAsync(item => item.ServiceOrderId == seed.ServiceOrderId &&
                                     item.EntryType == "DEPOSIT_REFUNDED");
            Assert.Equal(long.Parse(settledRefund.TransactionId), settledRefundHistory.PaymentTransactionId);
            Assert.Null(settledRefundHistory.ServiceOrderEventId);
            Assert.Equal(1, await context.ServiceOrderHistory.CountAsync(
                item => item.ServiceOrderId == seed.ServiceOrderId &&
                        item.EntryType == "DEPOSIT_REFUNDED"));
            Assert.Equal(0m, await context.ServiceDeposits
                .Select(item => item.AvailableHeld)
                .SingleAsync());
            Assert.Equal("CLOSED", await context.ServiceDeposits
                .Select(item => item.Status)
                .SingleAsync());
            Assert.Contains(await context.ServiceDepositEvents
                .Where(item => item.ServiceDepositId == seed.ServiceDepositId)
                .ToListAsync(), item => item.EventType == "REFUNDED" && item.Amount == 10m);

            var order = await context.ServiceOrders.SingleAsync();
            order.Status = "FIXED";
            await context.SaveChangesAsync();

            var finalDeposit = await repository.CreateAsync(
                new CreateServiceDepositCommand(
                    seed.ServiceOrderId,
                    "BOOKING_ADVANCE",
                    70m,
                    "Customer accepted the final settlement deposit terms.",
                    null,
                    null,
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid()),
                actor);
            var finalReceipt = await repository.RecordReceiptAsync(
                new RecordServiceDepositReceiptCommand(
                    seed.ServiceOrderId,
                    long.Parse(finalDeposit.Id),
                    [new PaymentReceiptAllocation("CASH", 70m, 70m, 0m)],
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid()),
                actor);
            Assert.Equal(70m, finalReceipt.AvailableHeld);

            var finalApplication = await repository.ApplyAsync(
                new ApplyServiceDepositCommand(
                    seed.ServiceOrderId,
                    long.Parse(finalDeposit.Id),
                    null,
                    70m,
                    new EmployeeCredentialChallenge("employee", "secret"),
                    Guid.NewGuid()),
                actor);

            Assert.Equal(0m, finalApplication.BalanceDue);
            Assert.Equal(1, stockConsumer.Calls);
            Assert.Equal(seed.ServiceOrderId, stockConsumer.ServiceOrderId);
            Assert.Equal(seed.CompanyId, stockConsumer.CompanyId);
            Assert.Equal(seed.ShopId, stockConsumer.ShopId);
            Assert.Equal(seed.EmployeeId, stockConsumer.EmployeeId);
            var stockHistory = await context.ServiceOrderHistory.SingleAsync(
                item => item.EntryType == "STOCK_CONSUMPTION");
            Assert.Equal("Consumed 2 reserved Product unit(s) for ServiceOrder 1 after full financial settlement.",
                stockHistory.Description);
            Assert.NotNull(stockHistory.ServiceOrderEventId);
            var stockEvent = await context.ServiceOrderEvents.SingleAsync(
                item => item.EventType == "SERVICE_ORDER_PARTS_CONSUMED_ON_SETTLEMENT");
            Assert.Equal(stockEvent.Id, stockHistory.ServiceOrderEventId);
            Assert.Contains("\"totalQuantity\":2", stockEvent.PayloadJson);

            var cashClosingRepository = new CashClosingRepository(context, session, TimeProvider.System);
            var openedClosing = await cashClosingRepository.OpenAsync(
                new OpenDailyClosingCommand(0m, null, Guid.NewGuid()),
                new ValidatedEmployee(seed.EmployeeId, "Verified Cash Manager", "MANAGER"));
            var cardSummary = Assert.Single(openedClosing.ElectronicTenderSummary);
            Assert.Equal("CARD", cardSummary.PaymentMethodCode);
            Assert.Equal(30m, cardSummary.AmountReceived);
            Assert.Equal(0m, cardSummary.AmountRefunded);
            Assert.Equal(30m, cardSummary.NetAmount);
            Assert.Equal(1, cardSummary.ReceiptTransactionCount);
            Assert.Equal(0, cardSummary.RefundTransactionCount);
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task RecordServiceOrderPaymentAsync_PersistsSettledCashCardPaymentsAndCanonicalReplay()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_service_order_payment_{Guid.NewGuid():N}";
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
            var balanceProjection = new PaymentBalanceProjection(context);
            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var history = new ServiceOrderHistoryRepository(
                context,
                new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var repository = new PaymentReceiptRepository(
                context,
                session,
                history,
                new ServiceOrderSettlementStockConsumer(context),
                new SaleSettlementStockConsumer(context),
                TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Payment Actor", "EMPLOYEE");

            var cashCommand = new RecordServiceOrderPaymentCommand(
                seed.ServiceOrderId,
                [new PaymentReceiptAllocation("CASH", 40m, 40m, 0m)],
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid());
            var cash = await repository.RecordServiceOrderPaymentAsync(cashCommand, actor);
            var cashReplay = await repository.RecordServiceOrderPaymentAsync(cashCommand, actor);

            Assert.Equal(cash.Id, cashReplay.Id);
            Assert.Equal(40m, cash.AmountApplied);
            Assert.Equal(60m, cash.BalanceDue);
            Assert.Equal(1, await context.PaymentTransactions.CountAsync());
            Assert.Equal(1, await context.PaymentAllocations.CountAsync());
            Assert.Equal(1, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(60m, (await balanceProjection.GetServiceOrderBalancesAsync(
                seed.CompanyId, [seed.ServiceOrderId]))[seed.ServiceOrderId]);

            var cardCommand = new RecordServiceOrderPaymentCommand(
                seed.ServiceOrderId,
                [new PaymentReceiptAllocation("CARD", 60m, ProviderReference: "terminal-payment-100")],
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid());
            var card = await repository.RecordServiceOrderPaymentAsync(cardCommand, actor);
            var cardReplay = await repository.RecordServiceOrderPaymentAsync(cardCommand, actor);

            Assert.Equal(card.Id, cardReplay.Id);
            Assert.Equal(60m, card.AmountApplied);
            Assert.Equal(0m, card.BalanceDue);
            Assert.Equal(2, await context.PaymentTransactions.CountAsync());
            Assert.Equal(2, await context.PaymentAllocations.CountAsync());
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync());
            Assert.Equal(0m, await context.ServiceOrders.Select(order => order.BalanceDue).SingleAsync());
            Assert.Equal(0m, (await balanceProjection.GetServiceOrderBalancesAsync(
                seed.CompanyId, [seed.ServiceOrderId]))[seed.ServiceOrderId]);

            var persistedPayments = await context.PaymentTransactions.OrderBy(payment => payment.Id).ToListAsync();
            Assert.All(persistedPayments, payment =>
            {
                Assert.Equal("PAYMENT", payment.Kind);
                Assert.Equal("SETTLED", payment.Status);
                Assert.Equal(seed.ServiceOrderId, payment.ServiceOrderId);
                Assert.Equal(seed.EmployeeId, payment.EmployeeId);
                Assert.Null(payment.ServiceDepositId);
            });
            Assert.Equal("terminal-payment-100", await context.PaymentAllocations
                .Where(allocation => allocation.PaymentTransactionId == persistedPayments[1].Id)
                .Select(allocation => allocation.ProviderReference)
                .SingleAsync());
            Assert.Equal(2, await context.ServiceOrderHistory.CountAsync(entry => entry.EntryType == "PAYMENT_RECEIVED"));

            var order = await context.ServiceOrders.SingleAsync();
            order.Status = "NOT_FIXED";
            order.TechnicalOutcome = "NOT_FIXED";
            await context.SaveChangesAsync();

            var originalCashReceipt = await context.PaymentTransactions
                .SingleAsync(item => item.Id == long.Parse(cash.Id));
            var originalCashAllocation = await (
                from allocation in context.PaymentAllocations
                join method in context.PaymentMethods on allocation.PaymentMethodId equals method.Id
                where allocation.PaymentTransactionId == originalCashReceipt.Id &&
                      method.Code == "CASH"
                select allocation).SingleAsync();
            var refundRepository = new PaymentRefundRepository(context, session, history, TimeProvider.System);
            var manager = new ValidatedEmployee(seed.EmployeeId, "Verified Refund Manager", "MANAGER");
            var pendingRefund = await refundRepository.CreatePendingAsync(
                new CreatePaymentRefundCommand(
                    "SERVICE_ORDER",
                    seed.ServiceOrderId,
                    originalCashReceipt.Id,
                    [new PaymentRefundAllocationRequest(originalCashAllocation.Id, 10m)],
                    "Customer requested a partial service-order refund.",
                    null,
                    Guid.NewGuid()),
                manager);

            Assert.Equal("PENDING", pendingRefund.Status);
            var pendingHistory = await context.ServiceOrderHistory
                .SingleAsync(entry => entry.EntryType == "PAYMENT_REFUND_PENDING");
            Assert.NotNull(pendingHistory.ServiceOrderEventId);
            Assert.Null(pendingHistory.PaymentTransactionId);

            var settledRefund = await refundRepository.SettleAsync(
                new SettlePaymentRefundCommand(
                    long.Parse(pendingRefund.TransactionId),
                    [new SettlePaymentRefundAllocationRequest(
                        long.Parse(Assert.Single(pendingRefund.Allocations).Id),
                        10m,
                        null,
                        null)],
                    null,
                    Guid.NewGuid()),
                manager);

            Assert.Equal("SETTLED", settledRefund.Status);
            var settledHistory = await context.ServiceOrderHistory
                .SingleAsync(entry => entry.EntryType == "PAYMENT_REFUNDED");
            Assert.NotNull(settledHistory.PaymentTransactionId);
            Assert.Null(settledHistory.ServiceOrderEventId);
            Assert.Equal(4, await context.ServiceOrderHistory.CountAsync());

            var pendingVoidRefund = await refundRepository.CreatePendingAsync(
                new CreatePaymentRefundCommand(
                    "SERVICE_ORDER",
                    seed.ServiceOrderId,
                    originalCashReceipt.Id,
                    [new PaymentRefundAllocationRequest(originalCashAllocation.Id, 5m)],
                    "Customer changed the refund request.",
                    null,
                    Guid.NewGuid()),
                manager);
            var voidedRefund = await refundRepository.VoidPendingAsync(
                new VoidPaymentRefundCommand(
                    long.Parse(pendingVoidRefund.TransactionId),
                    "Customer withdrew the refund request.",
                    null,
                    Guid.NewGuid()),
                manager);

            Assert.Equal("VOIDED", voidedRefund.Status);
            var voidedHistory = await context.ServiceOrderHistory
                .SingleAsync(entry => entry.EntryType == "PAYMENT_REFUND_VOIDED");
            Assert.Equal(long.Parse(voidedRefund.TransactionId), voidedHistory.PaymentTransactionId);
            Assert.Null(voidedHistory.ServiceOrderEventId);
            Assert.Equal(6, await context.ServiceOrderHistory.CountAsync());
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
            Name = "Deposit Receipt Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "DEPOSIT",
            Name = "Deposit Shop",
            IsActive = true
        };
        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Deposit",
            LastName = "Customer",
            ContactNo = "+353000000002"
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
        context.AddRange(shop, person, employee);
        await context.SaveChangesAsync();

        var customer = new CustomerRecord
        {
            CompanyId = company.Id,
            PersonId = person.Id,
            PhoneE164 = "+353000000002",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var device = new DeviceRecord
        {
            CompanyId = company.Id,
            Brand = "Test",
            Model = "Laptop",
            SerialNumber = "DEPOSIT-DEVICE",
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
            Subtotal = 100m,
            TaxTotal = 0m,
            Total = 100m,
            BalanceDue = 100m
        };
        context.ServiceOrders.Add(order);
        await context.SaveChangesAsync();

        var deposit = new ServiceDepositRecord
        {
            CompanyId = company.Id,
            OriginShopId = shop.Id,
            ShopId = shop.Id,
            ServiceOrderId = order.Id,
            Purpose = "BOOKING_ADVANCE",
            CurrencyCode = "EUR",
            TargetAmount = 50m,
            AvailableHeld = 0m,
            Status = "OPEN",
            TermsSnapshot = "Customer accepted the booking advance terms.",
            CreatedByEmployeeId = employee.Id
        };
        context.ServiceDeposits.Add(deposit);
        await context.SaveChangesAsync();

        var cash = await context.PaymentMethods.SingleAsync(method => method.Code == "CASH");
        var card = await context.PaymentMethods.SingleAsync(method => method.Code == "CARD");
        context.ShopPaymentMethods.AddRange(
            new ShopPaymentMethodRecord
            {
                ShopId = shop.Id,
                PaymentMethodId = cash.Id,
                Enabled = true
            },
            new ShopPaymentMethodRecord
            {
                ShopId = shop.Id,
                PaymentMethodId = card.Id,
                Enabled = true
            });
        await context.SaveChangesAsync();

        return new Seed(company.Id, shop.Id, employee.Id, order.Id, deposit.Id);
    }

    private static async Task CreateSchemaAsync(string connectionString, string schema)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE SCHEMA \"{schema}\"";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropSchemaAsync(string connectionString, string schema)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
        await command.ExecuteNonQueryAsync();
    }

    private sealed class CapturingServiceOrderSettlementStockConsumer
        : IServiceOrderSettlementStockConsumer
    {
        public int Calls { get; private set; }
        public long ServiceOrderId { get; private set; }
        public long CompanyId { get; private set; }
        public long ShopId { get; private set; }
        public long EmployeeId { get; private set; }

        public Task<ServiceOrderSettlementStockConsumptionResult> ConsumeFixedServiceOrderReservationsAsync(
            long serviceOrderId,
            long companyId,
            long shopId,
            long employeeId,
            long displayNumber,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            ServiceOrderId = serviceOrderId;
            CompanyId = companyId;
            ShopId = shopId;
            EmployeeId = employeeId;
            return Task.FromResult(new ServiceOrderSettlementStockConsumptionResult(
            [
                new ServiceOrderSettlementStockConsumptionLine(123, 456, 2)
            ]));
        }
    }

    private sealed record Seed(long CompanyId, long ShopId, long EmployeeId, long ServiceOrderId, long ServiceDepositId);

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
