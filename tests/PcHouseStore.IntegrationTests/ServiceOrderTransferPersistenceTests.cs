using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderTransferPersistenceTests
{
    [Fact]
    public void ServiceOrderTransferModel_MapsCompanyScopedAggregate()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ServiceOrderTransferRecord));

        Assert.NotNull(entity);
        Assert.Equal("service_order_transfer", entity!.GetTableName());
        Assert.Equal("bigint", entity.FindProperty(nameof(ServiceOrderTransferRecord.Version))!.GetColumnType());
        Assert.Equal("numeric(19,2)", entity.FindProperty(nameof(ServiceOrderTransferRecord.OpenBalanceTransferred))!.GetColumnType());
        Assert.Equal("numeric(19,2)", entity.FindProperty(nameof(ServiceOrderTransferRecord.HeldDepositLiabilityTransferred))!.GetColumnType());
        Assert.True(entity.FindProperty(nameof(ServiceOrderTransferRecord.Version))!.IsConcurrencyToken);
        Assert.Equal(1L, entity.FindProperty(nameof(ServiceOrderTransferRecord.Version))!.GetDefaultValue());

        var candidateKey = Assert.Single(entity.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferRecord.Id),
                nameof(ServiceOrderTransferRecord.ServiceOrderId),
                nameof(ServiceOrderTransferRecord.SourceShopId),
                nameof(ServiceOrderTransferRecord.DestinationShopId),
                nameof(ServiceOrderTransferRecord.CompanyId)
            ]));
        Assert.Equal("ak_service_order_transfer_id_order_shops_company", candidateKey.GetName());

        AssertCompositeForeignKey<ServiceOrderRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.ServiceOrderId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<ShopRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.SourceShopId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<ShopRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.DestinationShopId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.CreatedByEmployeeId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.DispatchedByEmployeeId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.ReceivedByEmployeeId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.RejectedByEmployeeId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.ReturnDispatchedByEmployeeId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.ReturnedToSourceByEmployeeId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderTransferRecord.CancelledByEmployeeId),
            nameof(ServiceOrderTransferRecord.CompanyId));

        var checks = entity.GetCheckConstraints().ToDictionary(
            check => check.Name!,
            check => check.Sql);
        Assert.Contains("source_shop_id <> destination_shop_id", checks["ck_service_order_transfer_distinct_shops"]);
        Assert.Contains("version > 0", checks["ck_service_order_transfer_version"]);
        Assert.Contains("RETURNED_TO_SOURCE", checks["ck_service_order_transfer_status"]);
        Assert.Contains("received_by_employee_id", checks["ck_service_order_transfer_received_actor_timestamp"]);
    }

    private static void AssertCompositeForeignKey<TPrincipal>(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        params string[] propertyNames)
    {
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(TPrincipal) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(propertyNames) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }
}
