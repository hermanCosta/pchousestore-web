using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceDepositEventPersistenceTests
{
    [Fact]
    public void ServiceDepositEventModel_MapsImmutableSourceAndShopScope()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var deposit = context.Model.FindEntityType(typeof(ServiceDepositRecord));
        var eventEntity = context.Model.FindEntityType(typeof(ServiceDepositEventRecord));

        Assert.NotNull(deposit);
        Assert.NotNull(eventEntity);
        Assert.Equal("numeric(19,2)", deposit!.FindProperty(nameof(ServiceDepositRecord.AvailableHeld))!.GetColumnType());
        Assert.Equal("timestamp with time zone", deposit.FindProperty(nameof(ServiceDepositRecord.ValidUntil))!.GetColumnType());
        Assert.False(deposit.FindProperty(nameof(ServiceDepositRecord.TermsSnapshot))!.IsNullable);
        Assert.Equal("service_deposit_event", eventEntity!.GetTableName());
        Assert.Equal("numeric(19,2)", eventEntity.FindProperty(nameof(ServiceDepositEventRecord.Amount))!.GetColumnType());

        AssertCompanyScopedForeignKey<ServiceDepositRecord>(
            eventEntity,
            nameof(ServiceDepositEventRecord.ServiceDepositId),
            nameof(ServiceDepositEventRecord.ServiceOrderId),
            nameof(ServiceDepositEventRecord.CompanyId));

        AssertCompanyScopedForeignKey<ServiceOrderRecord>(
            eventEntity,
            nameof(ServiceDepositEventRecord.ServiceOrderId),
            nameof(ServiceDepositEventRecord.CompanyId));

        AssertCompanyScopedForeignKey<ShopRecord>(
            eventEntity,
            nameof(ServiceDepositEventRecord.ShopId),
            nameof(ServiceDepositEventRecord.CompanyId));

        AssertCompanyScopedForeignKey<EmployeeRecord>(
            eventEntity,
            nameof(ServiceDepositEventRecord.EmployeeId),
            nameof(ServiceDepositEventRecord.CompanyId));

        AssertCompanyScopedForeignKey<PaymentTransactionRecord>(
            eventEntity,
            nameof(ServiceDepositEventRecord.PaymentTransactionId),
            nameof(ServiceDepositEventRecord.CompanyId));

        Assert.Contains(eventEntity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(DepositApplicationRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceDepositEventRecord.DepositApplicationId),
                nameof(ServiceDepositEventRecord.ServiceDepositId),
                nameof(ServiceDepositEventRecord.ServiceOrderId),
                nameof(ServiceDepositEventRecord.CompanyId),
                nameof(ServiceDepositEventRecord.ShopId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveChanges_RejectsServiceDepositEventUpdatesAndDeletes(bool delete)
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var depositEvent = new ServiceDepositEventRecord
        {
            Id = 1,
            CompanyId = 1,
            ServiceDepositId = 1,
            ServiceOrderId = 1,
            ShopId = 1,
            EmployeeId = 1,
            EventType = "RELEASED",
            Amount = 0m,
            OccurredAt = DateTime.UtcNow
        };

        context.Attach(depositEvent);
        if (delete)
        {
            context.Remove(depositEvent);
        }
        else
        {
            context.Entry(depositEvent).Property(item => item.Amount).IsModified = true;
        }

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertCompanyScopedForeignKey<TPrincipal>(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        params string[] propertyNames)
    {
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(TPrincipal) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(propertyNames) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }
}
