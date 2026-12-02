using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class DepositApplicationPersistenceTests
{
    [Fact]
    public void DepositApplicationModel_MapsCompanyAndProcessingShopAttribution()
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
                nameof(ServiceDepositRecord.ServiceOrderId),
                nameof(ServiceDepositRecord.CompanyId)
            ]));

        Assert.Contains(application.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(DepositApplicationRecord.Id),
                nameof(DepositApplicationRecord.ServiceOrderId),
                nameof(DepositApplicationRecord.CompanyId),
                nameof(DepositApplicationRecord.ShopId)
            ]));

        AssertCompanyScopedForeignKey<ServiceDepositRecord>(
            application,
            nameof(DepositApplicationRecord.ServiceDepositId),
            nameof(DepositApplicationRecord.ServiceOrderId),
            nameof(DepositApplicationRecord.CompanyId));

        AssertCompanyScopedForeignKey<ServiceOrderRecord>(
            application,
            nameof(DepositApplicationRecord.ServiceOrderId),
            nameof(DepositApplicationRecord.CompanyId));

        AssertCompanyScopedForeignKey<ShopRecord>(
            application,
            nameof(DepositApplicationRecord.ShopId),
            nameof(DepositApplicationRecord.CompanyId));

        AssertCompanyScopedForeignKey<EmployeeRecord>(
            application,
            nameof(DepositApplicationRecord.EmployeeId),
            nameof(DepositApplicationRecord.CompanyId));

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
    public void ServiceOrderHistory_ReferencesDepositApplicationWithImmutableShopScope()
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
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId),
                nameof(ServiceOrderHistoryRecord.ShopId)
            ]) &&
            foreignKey.PrincipalKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(DepositApplicationRecord.Id),
                nameof(DepositApplicationRecord.ServiceOrderId),
                nameof(DepositApplicationRecord.CompanyId),
                nameof(DepositApplicationRecord.ShopId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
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
