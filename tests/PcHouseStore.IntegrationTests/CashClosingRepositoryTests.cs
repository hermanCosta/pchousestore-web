using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Finance.CashClosing;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class CashClosingRepositoryTests
{
    [PostgreSqlFact]
    public async Task DailyCashFlow_ReconcilesMovementsAndReplaysClosedSnapshot()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_cash_closing_{Guid.NewGuid():N}";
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
            var repository = new CashClosingRepository(
                context,
                new TestShopSession(seed.CompanyId, seed.ShopId),
                TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Cash Manager", "MANAGER");

            var openCommand = new OpenDailyClosingCommand(100m, null, Guid.NewGuid());
            var opened = await repository.OpenAsync(openCommand, actor);
            var openingReplay = await repository.OpenAsync(openCommand, actor);
            Assert.Equal(opened.Id, openingReplay.Id);
            Assert.Equal("OPEN", opened.Status);
            Assert.Equal(100m, opened.OpeningFloat);

            var cashInCommand = new RecordCashMovementCommand(
                "CASH_IN", 20m, "Float top-up", null, Guid.NewGuid());
            var cashIn = await repository.RecordMovementAsync(cashInCommand, actor);
            var cashInReplay = await repository.RecordMovementAsync(cashInCommand, actor);
            Assert.Equal(cashIn.Id, cashInReplay.Id);

            await repository.RecordMovementAsync(
                new RecordCashMovementCommand("SAFE_DROP", 10m, "Safe deposit", null, Guid.NewGuid()),
                actor);

            var closeCommand = new CloseDailyClosingCommand(
                [new CashCountDenomination(10m, 11)],
                null,
                null,
                Guid.NewGuid());
            var closed = await repository.CloseAsync(closeCommand, actor);
            var closeReplay = await repository.CloseAsync(closeCommand, actor);

            Assert.Equal(closed.Id, closeReplay.Id);
            Assert.Equal("CLOSED", closed.Status);
            Assert.Equal(110m, closed.ExpectedCash);
            Assert.Equal(110m, closed.CountedCash);
            Assert.Equal(0m, closed.CashVariance);
            Assert.Null(closed.VarianceReason);
            Assert.Single(closed.CashCount);
            Assert.Equal(11, closed.CashCount[0].Quantity);
            Assert.Equal(110m, closed.CashCount[0].Subtotal);
            Assert.Equal(2, await context.CashMovements.CountAsync());
            Assert.Equal(1, await context.DailyClosingCashCounts.CountAsync());

            var correctionCommand = new CreateDailyClosingCorrectionCommand(
                long.Parse(closed.Id, System.Globalization.CultureInfo.InvariantCulture),
                -2m,
                "Manager documented a counting correction.",
                null,
                Guid.NewGuid());
            var correction = await repository.CreateCorrectionAsync(correctionCommand, actor);
            var correctionReplay = await repository.CreateCorrectionAsync(correctionCommand, actor);
            Assert.Equal(correction.Id, correctionReplay.Id);
            Assert.Equal(-2m, correction.SignedAmount);
            Assert.Equal("Manager documented a counting correction.", correction.Reason);

            var closedSnapshot = await repository.GetCurrentAsync();
            Assert.NotNull(closedSnapshot);
            Assert.Equal(110m, closedSnapshot.ExpectedCash);
            Assert.Equal(110m, closedSnapshot.CountedCash);
            Assert.Equal(0m, closedSnapshot.CashVariance);
            Assert.Single(closedSnapshot.Corrections);
            Assert.Equal(-2m, closedSnapshot.Corrections[0].SignedAmount);
            Assert.Equal(1, await context.DailyClosingCorrections.CountAsync());

            var afterClose = await Assert.ThrowsAsync<CashClosingException>(() =>
                repository.RecordMovementAsync(
                    new RecordCashMovementCommand("CASH_IN", 1m, "Late movement", null, Guid.NewGuid()),
                    actor));
            Assert.Equal(409, afterClose.StatusCode);
            Assert.Equal("daily_closing_already_closed", afterClose.Code);
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task CashClosing_CanClosePreviousBusinessDateAfterMidnightBeforeOpeningNextDay()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_cash_closing_rollover_{Guid.NewGuid():N}";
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
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 16, 23, 55, 0, TimeSpan.Zero));
            var repository = new CashClosingRepository(
                context,
                new TestShopSession(seed.CompanyId, seed.ShopId),
                clock);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Verified Cash Manager", "MANAGER");

            var opened = await repository.OpenAsync(
                new OpenDailyClosingCommand(100m, null, Guid.NewGuid()),
                actor);
            Assert.Equal("2026-12-16", opened.BusinessDate);

            await repository.RecordMovementAsync(
                new RecordCashMovementCommand("CASH_IN", 20m, "Late float top-up", null, Guid.NewGuid()),
                actor);

            clock.Advance(TimeSpan.FromMinutes(10));
            var current = await repository.GetCurrentAsync();
            Assert.NotNull(current);
            Assert.Equal("2026-12-16", current.BusinessDate);
            Assert.Equal("OPEN", current.Status);

            var movementError = await Assert.ThrowsAsync<CashClosingException>(() =>
                repository.RecordMovementAsync(
                    new RecordCashMovementCommand("CASH_IN", 5m, "Next day movement", null, Guid.NewGuid()),
                    actor));
            Assert.Equal("previous_business_day_still_open", movementError.Code);

            var closed = await repository.CloseAsync(
                new CloseDailyClosingCommand(
                    [new CashCountDenomination(10m, 12)],
                    null,
                    null,
                    Guid.NewGuid()),
                actor);
            Assert.Equal("CLOSED", closed.Status);
            Assert.Equal(120m, closed.ExpectedCash);
            Assert.Equal(120m, closed.CountedCash);

            var correction = await repository.CreateCorrectionAsync(
                new CreateDailyClosingCorrectionCommand(
                    long.Parse(closed.Id, System.Globalization.CultureInfo.InvariantCulture),
                    1m,
                    "Documented previous-day cash adjustment.",
                    null,
                    Guid.NewGuid()),
                actor);
            Assert.Equal(1m, correction.SignedAmount);
            var latestClosing = await repository.GetCurrentAsync();
            Assert.NotNull(latestClosing);
            Assert.Equal("2026-12-16", latestClosing.BusinessDate);
            Assert.Single(latestClosing.Corrections);

            var nextDay = await repository.OpenAsync(
                new OpenDailyClosingCommand(50m, null, Guid.NewGuid()),
                actor);
            Assert.Equal("2026-12-17", nextDay.BusinessDate);
            Assert.Equal("OPEN", nextDay.Status);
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
            Name = "Cash Closing Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "CASH",
            Name = "Cash Shop",
            TimeZone = "Europe/Dublin",
            IsActive = true
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "manager",
            PasswordHash = "unused",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(shop, employee);
        await context.SaveChangesAsync();
        return new Seed(company.Id, shop.Id, employee.Id);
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

    private sealed record Seed(long CompanyId, long ShopId, long EmployeeId);

    private sealed class FixedTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset currentUtc = initialUtc;

        public override DateTimeOffset GetUtcNow() => currentUtc;

        public void Advance(TimeSpan duration) => currentUtc = currentUtc.Add(duration);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
