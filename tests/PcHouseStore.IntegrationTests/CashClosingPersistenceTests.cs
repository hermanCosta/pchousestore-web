using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class CashClosingPersistenceTests
{
    [Fact]
    public void CashClosingModel_MapsShopBusinessDateAndImmutableCountSources()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var closing = context.Model.FindEntityType(typeof(DailyClosingRecord));
        var count = context.Model.FindEntityType(typeof(DailyClosingCashCountRecord));
        var movement = context.Model.FindEntityType(typeof(CashMovementRecord));
        var correction = context.Model.FindEntityType(typeof(DailyClosingCorrectionRecord));

        Assert.NotNull(closing);
        Assert.NotNull(count);
        Assert.NotNull(movement);
        Assert.NotNull(correction);
        Assert.Equal("daily_closing", closing!.GetTableName());
        Assert.Equal("date", closing.FindProperty(nameof(DailyClosingRecord.BusinessDate))!.GetColumnType());
        Assert.Equal("numeric(19,2)", closing.FindProperty(nameof(DailyClosingRecord.OpeningFloat))!.GetColumnType());
        Assert.Equal("daily_closing_cash_count", count!.GetTableName());
        Assert.Equal("numeric(5,2)", count.FindProperty(nameof(DailyClosingCashCountRecord.Denomination))!.GetColumnType());
        Assert.Equal("cash_movement", movement!.GetTableName());
        Assert.Equal("numeric(19,2)", movement.FindProperty(nameof(CashMovementRecord.Amount))!.GetColumnType());
        Assert.Equal("daily_closing_correction", correction!.GetTableName());

        Assert.Contains(closing.GetIndexes(), index =>
            index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(DailyClosingRecord.ShopId), nameof(DailyClosingRecord.BusinessDate)]));

        Assert.Contains(count.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(DailyClosingRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
                [
                    nameof(DailyClosingCashCountRecord.DailyClosingId),
                    nameof(DailyClosingCashCountRecord.ShopId),
                    nameof(DailyClosingCashCountRecord.CompanyId)
                ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveChanges_RejectsCashAuditRecordMutation(bool delete)
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var movement = new CashMovementRecord
        {
            Id = 1,
            CompanyId = 1,
            ShopId = 1,
            DailyClosingId = 1,
            EmployeeId = 1,
            MovementType = "CASH_IN",
            Amount = 10m,
            Reason = "Test",
            OccurredAt = DateTime.UtcNow
        };

        context.Attach(movement);
        if (delete)
            context.Remove(movement);
        else
            context.Entry(movement).Property(item => item.Amount).IsModified = true;

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SaveChanges_RejectsDailyClosingReopenOrIdentityMutation()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var closing = new DailyClosingRecord
        {
            Id = 1,
            CompanyId = 1,
            ShopId = 1,
            BusinessDate = new DateOnly(2026, 12, 16),
            Status = "OPEN",
            OpeningFloat = 100m,
            OpenedByEmployeeId = 1,
            OpenedAt = DateTime.UtcNow
        };

        context.Attach(closing);
        closing.OpeningFloat = 200m;

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Contains("transition only once", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
