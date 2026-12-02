using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class DepositApplicationPersistenceTests
{
    [Fact]
    public void DepositApplicationModel_MapsSameOrderReferences()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var deposit = context.Model.FindEntityType(typeof(ServiceDepositRecord));
        var application = context.Model.FindEntityType(typeof(DepositApplicationRecord));

        Assert.NotNull(deposit);
        Assert.NotNull(application);
        Assert.Equal("service_deposit", deposit!.GetTableName());
        Assert.Equal("deposit_application", application!.GetTableName());
        Assert.Equal("numeric(19,2)", application.FindProperty(nameof(DepositApplicationRecord.AmountApplied))!.GetColumnType());
        Assert.Equal("timestamp with time zone", application.FindProperty(nameof(DepositApplicationRecord.AppliedAt))!.GetColumnType());

        Assert.Contains(deposit.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceDepositRecord.Id),
                nameof(ServiceDepositRecord.ServiceOrderId)
            ]));

        Assert.Contains(application.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceDepositRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(DepositApplicationRecord.ServiceDepositId),
                nameof(DepositApplicationRecord.ServiceOrderId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(application.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceOrderItemRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(DepositApplicationRecord.ServiceOrderItemId),
                nameof(DepositApplicationRecord.ServiceOrderId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }

    [Fact]
    public void ServiceOrderHistory_ReferencesDepositApplicationWithinSameOrder()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var history = context.Model.FindEntityType(typeof(ServiceOrderHistoryRecord));

        Assert.NotNull(history);
        Assert.Contains(history!.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(DepositApplicationRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.DepositApplicationId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }
}
