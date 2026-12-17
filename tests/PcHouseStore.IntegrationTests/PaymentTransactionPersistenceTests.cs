using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence.Repositories;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class PaymentTransactionPersistenceTests
{
    [Fact]
    public void Model_MapsCompanyAndShopScopedPaymentTransactionsAndTenderAllocations()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var transaction = context.Model.FindEntityType(typeof(PaymentTransactionRecord));
        var allocation = context.Model.FindEntityType(typeof(PaymentAllocationRecord));

        Assert.NotNull(transaction);
        Assert.NotNull(allocation);
        Assert.Equal("payment_transaction", transaction!.GetTableName());
        Assert.Equal("payment_allocation", allocation!.GetTableName());
        Assert.Equal("numeric(19,2)", transaction.FindProperty(nameof(PaymentTransactionRecord.AmountApplied))!.GetColumnType());
        Assert.Equal("numeric(19,2)", transaction.FindProperty(nameof(PaymentTransactionRecord.CashRoundingAdjustment))!.GetColumnType());
        Assert.Equal("numeric(19,2)", allocation.FindProperty(nameof(PaymentAllocationRecord.AmountApplied))!.GetColumnType());
        Assert.Equal("jsonb", allocation.FindProperty(nameof(PaymentAllocationRecord.MetadataJson))!.GetColumnType());

        Assert.Contains(transaction.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(PaymentTransactionRecord.Id), nameof(PaymentTransactionRecord.CompanyId)]));
        Assert.Contains(transaction.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SaleRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(PaymentTransactionRecord.SaleId), nameof(PaymentTransactionRecord.CompanyId)]));
        Assert.Contains(transaction.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(PaymentTransactionRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(PaymentTransactionRecord.OriginalTransactionId), nameof(PaymentTransactionRecord.CompanyId)]));
        Assert.Contains(allocation.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(PaymentAllocationRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(PaymentAllocationRecord.OriginalPaymentAllocationId), nameof(PaymentAllocationRecord.PaymentMethodId)]));
        Assert.All(transaction.GetForeignKeys(), foreignKey => Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior));
        Assert.All(allocation.GetForeignKeys(), foreignKey => Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior));
    }

    [PostgreSqlFact]
    public async Task Migration_PersistsPaymentLedgerAndValidatesAllocationTotalsAndTenderRules()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_payment_ledger_{Guid.NewGuid():N}";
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

            var transaction = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                SaleId = seed.SaleId,
                Kind = "PAYMENT",
                AmountApplied = 100m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var unitOfWork = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(transaction);
                await context.SaveChangesAsync();
                context.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = transaction.Id,
                    PaymentMethodId = seed.CashMethodId,
                    AmountApplied = 100m,
                    AmountTendered = 100m,
                    ChangeAmount = 0m
                });
                await context.SaveChangesAsync();
                await unitOfWork.CommitAsync();
            }

            var persisted = await context.PaymentTransactions.SingleAsync();
            var balanceProjection = new PaymentBalanceProjection(context);
            Assert.Equal(100m, await balanceProjection.GetSaleBalanceAsync(
                seed.CompanyId, seed.SaleId, 100m));
            Assert.Equal("PENDING", persisted.Status);
            Assert.Null(persisted.SettledAt);
            Assert.Equal(100m, await context.PaymentAllocations.SumAsync(row => row.AmountApplied));

            persisted.Status = "SETTLED";
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var settled = await context.PaymentTransactions.SingleAsync();
            Assert.Equal("SETTLED", settled.Status);
            Assert.NotNull(settled.SettledAt);
            Assert.Equal(seed.ShopId, settled.ShopId);
            Assert.Equal(seed.EmployeeId, settled.EmployeeId);
            Assert.Equal(0m, await balanceProjection.GetSaleBalanceAsync(
                seed.CompanyId, seed.SaleId, 100m));

            var invalid = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                SaleId = seed.SaleId,
                Kind = "PAYMENT",
                AmountApplied = 50m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var invalidUnitOfWork = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(invalid);
                await context.SaveChangesAsync();
                context.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = invalid.Id,
                    PaymentMethodId = seed.CashMethodId,
                    AmountApplied = 49m,
                    AmountTendered = 49m,
                    ChangeAmount = 0m
                });
                await context.SaveChangesAsync();
                var mismatch = await Assert.ThrowsAsync<PostgresException>(
                    () => invalidUnitOfWork.CommitAsync());
                Assert.Contains("payment_allocation_total_mismatch", mismatch.Message);
            }
            context.ChangeTracker.Clear();
            Assert.Equal(1, await context.PaymentTransactions.CountAsync());

            var disabledMethod = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                SaleId = seed.SaleId,
                Kind = "PAYMENT",
                AmountApplied = 25m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var disabledUnitOfWork = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(disabledMethod);
                await context.SaveChangesAsync();
                context.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = disabledMethod.Id,
                    PaymentMethodId = seed.CardMethodId,
                    AmountApplied = 25m
                });
                await context.SaveChangesAsync();
                var disabled = await Assert.ThrowsAsync<PostgresException>(
                    () => disabledUnitOfWork.CommitAsync());
                Assert.Contains("payment_method_not_enabled_for_shop", disabled.Message);
            }
            context.ChangeTracker.Clear();
            Assert.Equal(1, await context.PaymentTransactions.CountAsync());
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task Migration_EnforcesPhysicalCashRefundCapAndVoidReleasesPendingReservation()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_refund_capacity_{Guid.NewGuid():N}";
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
            var original = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                SaleId = seed.SaleId,
                Kind = "PAYMENT",
                AmountApplied = 100m,
                CurrencyCode = "EUR",
                CashRoundingAdjustment = -0.02m,
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var originalTransaction = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(original);
                await context.SaveChangesAsync();
                var originalAllocation = new PaymentAllocationRecord
                {
                    PaymentTransactionId = original.Id,
                    PaymentMethodId = seed.CashMethodId,
                    AmountApplied = 100m,
                    AmountTendered = 99.98m,
                    ChangeAmount = 0m
                };
                context.PaymentAllocations.Add(originalAllocation);
                await context.SaveChangesAsync();
                original.Status = "SETTLED";
                await context.SaveChangesAsync();
                await originalTransaction.CommitAsync();
            }
            context.ChangeTracker.Clear();

            var settledOriginal = await context.PaymentTransactions.SingleAsync();
            var originalTender = await context.PaymentAllocations.SingleAsync();
            Assert.Equal(99.98m, originalTender.AmountTendered - originalTender.ChangeAmount);

            var firstRefund = await CreatePendingRefundAsync(context, seed, settledOriginal, originalTender, 70m);
            await Assert.ThrowsAsync<PostgresException>(async () =>
                await CreatePendingRefundAsync(context, seed, settledOriginal, originalTender, 30m));
            context.ChangeTracker.Clear();

            var pending = await context.PaymentTransactions.SingleAsync(item => item.Id == firstRefund.Id);
            var payout = await context.PaymentAllocations.SingleAsync(item => item.PaymentTransactionId == pending.Id);
            payout.CashPaidOut = 70m;
            pending.Status = "SETTLED";
            pending.SettledAt = DateTime.UtcNow;
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var secondRefund = await CreatePendingRefundAsync(context, seed, settledOriginal, originalTender, 29.98m);
            var voided = await context.PaymentTransactions.SingleAsync(item => item.Id == secondRefund.Id);
            voided.Status = "VOIDED";
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var replacementRefund = await CreatePendingRefundAsync(context, seed, settledOriginal, originalTender, 29.98m);
            Assert.Equal("PENDING", replacementRefund.Status);
            Assert.Equal(70m, await context.PaymentTransactions
                .Where(item => item.Kind == "REFUND" && item.Status == "SETTLED")
                .SumAsync(item => item.AmountApplied));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task RefundRepository_CreatesSettlesVoidsAndReplaysOriginalTenderRefunds()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_refund_repository_{Guid.NewGuid():N}";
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
            var original = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                SaleId = seed.SaleId,
                Kind = "PAYMENT",
                AmountApplied = 100m,
                CurrencyCode = "EUR",
                CashRoundingAdjustment = -0.02m,
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var originalTransaction = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(original);
                await context.SaveChangesAsync();
                var originalAllocation = new PaymentAllocationRecord
                {
                    PaymentTransactionId = original.Id,
                    PaymentMethodId = seed.CashMethodId,
                    AmountApplied = 100m,
                    AmountTendered = 99.98m,
                    ChangeAmount = 0m
                };
                context.PaymentAllocations.Add(originalAllocation);
                await context.SaveChangesAsync();
                original.Status = "SETTLED";
                await context.SaveChangesAsync();
                await originalTransaction.CommitAsync();
            }
            context.ChangeTracker.Clear();

            var originalAllocationId = await context.PaymentAllocations
                .Where(item => item.PaymentTransactionId == original.Id)
                .Select(item => item.Id)
                .SingleAsync();
            var repository = new PaymentRefundRepository(
                context,
                new TestShopSession(seed.CompanyId, seed.ShopId),
                new NoOpServiceOrderHistoryRepository(),
                TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Refund Manager", "MANAGER");
            var createCommand = new CreatePaymentRefundCommand(
                "SALE",
                seed.SaleId,
                original.Id,
                [new PaymentRefundAllocationRequest(originalAllocationId, 70m)],
                "Customer returned part of the Sale.",
                null,
                Guid.NewGuid());

            var pending = await repository.CreatePendingAsync(createCommand, actor);
            var pendingReplay = await repository.CreatePendingAsync(createCommand, actor);
            Assert.Equal(pending.TransactionId, pendingReplay.TransactionId);
            Assert.Equal("PENDING", pending.Status);

            var overCapacity = await Assert.ThrowsAsync<PaymentRefundException>(() =>
                repository.CreatePendingAsync(
                    createCommand with
                    {
                        Allocations = [new PaymentRefundAllocationRequest(originalAllocationId, 30m)],
                        IdempotencyKey = Guid.NewGuid()
                    },
                    actor));
            Assert.Equal("refund_exceeds_original_allocation", overCapacity.Code);

            var settled = await repository.SettleAsync(new SettlePaymentRefundCommand(
                long.Parse(pending.TransactionId, System.Globalization.CultureInfo.InvariantCulture),
                [new SettlePaymentRefundAllocationRequest(
                    long.Parse(pending.Allocations[0].Id, System.Globalization.CultureInfo.InvariantCulture),
                    70m,
                    null,
                    null)],
                null,
                Guid.NewGuid()), actor);
            Assert.Equal("SETTLED", settled.Status);
            Assert.Equal(70m, settled.Allocations[0].CashPaidOut);

            var pendingForVoid = await repository.CreatePendingAsync(
                createCommand with
                {
                    Allocations = [new PaymentRefundAllocationRequest(originalAllocationId, 29.98m)],
                    IdempotencyKey = Guid.NewGuid()
                },
                actor);
            var voidCommand = new VoidPaymentRefundCommand(
                long.Parse(pendingForVoid.TransactionId, System.Globalization.CultureInfo.InvariantCulture),
                "External cash payout was not completed.",
                null,
                Guid.NewGuid());
            var voided = await repository.VoidPendingAsync(voidCommand, actor);
            var voidReplay = await repository.VoidPendingAsync(voidCommand, actor);
            Assert.Equal("VOIDED", voided.Status);
            Assert.Equal(voided.TransactionId, voidReplay.TransactionId);

            var replacement = await repository.CreatePendingAsync(
                createCommand with
                {
                    Allocations = [new PaymentRefundAllocationRequest(originalAllocationId, 29.98m)],
                    IdempotencyKey = Guid.NewGuid()
                },
                actor);
            Assert.Equal("PENDING", replacement.Status);
            Assert.Equal(3, await context.PaymentTransactions.CountAsync(item => item.Kind == "REFUND"));
            var refundEventTypes = await context.SaleEvents
                .Where(item => item.EventType.StartsWith("PAYMENT_REFUND"))
                .OrderBy(item => item.Id)
                .Select(item => item.EventType)
                .ToArrayAsync();
            Assert.Equal(
                new[]
                {
                    "PAYMENT_REFUND_PENDING",
                    "PAYMENT_REFUNDED",
                    "PAYMENT_REFUND_PENDING",
                    "PAYMENT_REFUND_VOIDED",
                    "PAYMENT_REFUND_PENDING"
                },
                refundEventTypes);
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task RefundRepository_SettlesMixedCashAndCardAllocationsToTheirOriginalTenders()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_mixed_tender_refund_{Guid.NewGuid():N}";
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
            context.ShopPaymentMethods.Add(new ShopPaymentMethodRecord
            {
                ShopId = seed.ShopId,
                PaymentMethodId = seed.CardMethodId,
                Enabled = true
            });
            await context.SaveChangesAsync();

            var original = new PaymentTransactionRecord
            {
                CompanyId = seed.CompanyId,
                ShopId = seed.ShopId,
                EmployeeId = seed.EmployeeId,
                SaleId = seed.SaleId,
                Kind = "PAYMENT",
                AmountApplied = 100m,
                CurrencyCode = "EUR",
                Status = "PENDING",
                CreatedAt = DateTime.UtcNow
            };
            await using (var originalPaymentTransaction = await context.Database.BeginTransactionAsync())
            {
                context.PaymentTransactions.Add(original);
                await context.SaveChangesAsync();

                var originalCash = new PaymentAllocationRecord
                {
                    PaymentTransactionId = original.Id,
                    PaymentMethodId = seed.CashMethodId,
                    AmountApplied = 40m,
                    AmountTendered = 40m,
                    ChangeAmount = 0m
                };
                var originalCard = new PaymentAllocationRecord
                {
                    PaymentTransactionId = original.Id,
                    PaymentMethodId = seed.CardMethodId,
                    AmountApplied = 60m,
                    ProviderReference = "terminal-sale-200"
                };
                context.PaymentAllocations.AddRange(originalCash, originalCard);
                await context.SaveChangesAsync();
                original.Status = "SETTLED";
                original.SettledAt = DateTime.UtcNow;
                await context.SaveChangesAsync();
                await originalPaymentTransaction.CommitAsync();
            }
            context.ChangeTracker.Clear();

            var originalAllocations = await context.PaymentAllocations
                .Where(item => item.PaymentTransactionId == original.Id)
                .OrderBy(item => item.Id)
                .ToArrayAsync();
            var repository = new PaymentRefundRepository(
                context,
                new TestShopSession(seed.CompanyId, seed.ShopId),
                new NoOpServiceOrderHistoryRepository(),
                TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Refund Manager", "MANAGER");
            var createCommand = new CreatePaymentRefundCommand(
                "SALE",
                seed.SaleId,
                original.Id,
                [
                    new PaymentRefundAllocationRequest(originalAllocations[0].Id, 10m),
                    new PaymentRefundAllocationRequest(originalAllocations[1].Id, 20m)
                ],
                "Customer returned items paid with cash and card.",
                null,
                Guid.NewGuid());

            var pending = await repository.CreatePendingAsync(createCommand, actor);
            Assert.Equal("PENDING", pending.Status);
            Assert.Equal(30m, pending.AmountApplied);
            Assert.Equal(new[] { "CASH", "CARD" }, pending.Allocations.Select(item => item.PaymentMethodCode));

            var refundAllocationIds = pending.Allocations
                .ToDictionary(item => item.PaymentMethodCode, item => long.Parse(
                    item.Id, System.Globalization.CultureInfo.InvariantCulture));
            var settleCommand = new SettlePaymentRefundCommand(
                long.Parse(pending.TransactionId, System.Globalization.CultureInfo.InvariantCulture),
                [
                    new SettlePaymentRefundAllocationRequest(refundAllocationIds["CASH"], 10m, null, null),
                    new SettlePaymentRefundAllocationRequest(refundAllocationIds["CARD"], null, 20m, " terminal-refund-200 ")
                ],
                null,
                Guid.NewGuid());

            var settled = await repository.SettleAsync(settleCommand, actor);
            var replay = await repository.SettleAsync(settleCommand, actor);

            Assert.Equal("SETTLED", settled.Status);
            Assert.Equal(settled.TransactionId, replay.TransactionId);
            var cashRefund = Assert.Single(settled.Allocations, item => item.PaymentMethodCode == "CASH");
            Assert.Equal(10m, cashRefund.CashPaidOut);
            Assert.Null(cashRefund.CardRefundedAmount);
            Assert.Null(cashRefund.ProviderReference);

            var cardRefund = Assert.Single(settled.Allocations, item => item.PaymentMethodCode == "CARD");
            Assert.Null(cardRefund.CashPaidOut);
            Assert.Equal(20m, cardRefund.CardRefundedAmount);
            Assert.Equal("terminal-refund-200", cardRefund.ProviderReference);

            var persistedRefund = await context.PaymentTransactions.SingleAsync(item =>
                item.Id == long.Parse(pending.TransactionId, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("SETTLED", persistedRefund.Status);
            Assert.Equal(30m, persistedRefund.AmountApplied);
            Assert.Equal(2, await context.PaymentAllocations.CountAsync(item =>
                item.PaymentTransactionId == persistedRefund.Id));
            Assert.Equal(2, await context.SaleEvents.CountAsync(item =>
                item.SaleId == seed.SaleId &&
                (item.EventType == "PAYMENT_REFUND_PENDING" || item.EventType == "PAYMENT_REFUNDED")));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    private static async Task<PaymentTransactionRecord> CreatePendingRefundAsync(
        PcHouseStoreDbContext context,
        Seed seed,
        PaymentTransactionRecord original,
        PaymentAllocationRecord originalAllocation,
        decimal amount)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var refund = new PaymentTransactionRecord
        {
            CompanyId = seed.CompanyId,
            ShopId = seed.ShopId,
            EmployeeId = seed.EmployeeId,
            SaleId = seed.SaleId,
            Kind = "REFUND",
            AmountApplied = amount,
            CurrencyCode = "EUR",
            OriginalTransactionId = original.Id,
            Status = "PENDING",
            Reason = "Documented customer refund.",
            CreatedAt = DateTime.UtcNow
        };
        context.PaymentTransactions.Add(refund);
        await context.SaveChangesAsync();
        context.PaymentAllocations.Add(new PaymentAllocationRecord
        {
            PaymentTransactionId = refund.Id,
            PaymentMethodId = originalAllocation.PaymentMethodId,
            AmountApplied = amount,
            OriginalPaymentAllocationId = originalAllocation.Id
        });
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        context.ChangeTracker.Clear();
        return await context.PaymentTransactions.SingleAsync(item => item.Id == refund.Id);
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Payment Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "PAY",
            Name = "Payment Shop",
            IsActive = true
        };
        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Payment",
            LastName = "Customer",
            ContactNo = "+353000000001"
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "pay001",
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
        context.Customers.Add(customer);
        await context.SaveChangesAsync();

        var sale = new SaleRecord
        {
            CompanyId = company.Id,
            ShopId = shop.Id,
            CustomerId = customer.Id,
            CreatedByEmployeeId = employee.Id,
            Status = "OPEN",
            CurrencyCode = "EUR",
            Total = 100m,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.Sales.Add(sale);
        await context.SaveChangesAsync();

        var cash = await context.PaymentMethods.SingleAsync(method => method.Code == "CASH");
        var card = await context.PaymentMethods.SingleAsync(method => method.Code == "CARD");
        context.ShopPaymentMethods.Add(new ShopPaymentMethodRecord
        {
            ShopId = shop.Id,
            PaymentMethodId = cash.Id,
            Enabled = true
        });
        await context.SaveChangesAsync();

        return new Seed(company.Id, shop.Id, employee.Id, sale.Id, cash.Id, card.Id);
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

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class NoOpServiceOrderHistoryRepository : IServiceOrderHistoryRepository
    {
        public Task<ServiceOrderHistoryReadPage> GetPageAsync(
            long serviceOrderId,
            long companyId,
            long activeShopId,
            ServiceOrderHistoryFilter? filters = null,
            string? cursor = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> IsOrderInActiveShopAsync(
            long serviceOrderId,
            long companyId,
            long shopId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void StageAppend(ServiceOrderHistoryAppendData entry) =>
            throw new NotSupportedException();
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long EmployeeId,
        long SaleId,
        long CashMethodId,
        long CardMethodId);
}
