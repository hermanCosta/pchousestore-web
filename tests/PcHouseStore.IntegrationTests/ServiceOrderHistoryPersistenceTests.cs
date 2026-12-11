using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderHistoryPersistenceTests
{
    [Fact]
    public void ServiceOrderHistoryModel_MapsCompanyScopedAppendOnlyShape()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var entity = context.Model.FindEntityType(typeof(ServiceOrderHistoryRecord));

        Assert.NotNull(entity);
        Assert.Equal("service_order_history", entity!.GetTableName());
        Assert.Equal("jsonb", entity.FindProperty(nameof(ServiceOrderHistoryRecord.MetadataJson))!.GetColumnType());
        Assert.Equal("timestamp with time zone", entity.FindProperty(nameof(ServiceOrderHistoryRecord.CreatedAt))!.GetColumnType());
        var designTimeEntity = context.GetService<IDesignTimeModel>().Model
            .FindEntityType(typeof(ServiceOrderHistoryRecord));
        Assert.NotNull(designTimeEntity);
        var checkConstraints = designTimeEntity!.GetCheckConstraints();
        Assert.Contains(checkConstraints, constraint =>
            constraint.Name == "ck_service_order_history_single_source" &&
            constraint.Sql.Contains("num_nonnulls", StringComparison.Ordinal));
        Assert.Contains(checkConstraints, constraint =>
            constraint.Name == "ck_service_order_history_not_self_correction" &&
            constraint.Sql.Contains("IS DISTINCT FROM id", StringComparison.Ordinal));

        var alternateKey = Assert.Single(entity.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.Id),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]));
        Assert.Equal("ak_service_order_history_id_order_company", alternateKey.GetName());

        AssertCompositeForeignKey<ServiceOrderEventRecord>(
            entity,
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderEventId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId),
                nameof(ServiceOrderHistoryRecord.ShopId)
            ],
            [
                nameof(ServiceOrderEventRecord.Id),
                nameof(ServiceOrderEventRecord.ServiceOrderId),
                nameof(ServiceOrderEventRecord.CompanyId),
                nameof(ServiceOrderEventRecord.ShopId)
            ]);

        AssertCompositeForeignKey<DepositApplicationRecord>(
            entity,
            [
                nameof(ServiceOrderHistoryRecord.DepositApplicationId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId),
                nameof(ServiceOrderHistoryRecord.ShopId)
            ],
            [
                nameof(DepositApplicationRecord.Id),
                nameof(DepositApplicationRecord.ServiceOrderId),
                nameof(DepositApplicationRecord.CompanyId),
                nameof(DepositApplicationRecord.ShopId)
            ]);

        AssertCompositeForeignKey<ServiceOrderTransferEventRecord>(
            entity,
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderTransferEventId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId),
                nameof(ServiceOrderHistoryRecord.ShopId)
            ],
            [
                nameof(ServiceOrderTransferEventRecord.Id),
                nameof(ServiceOrderTransferEventRecord.ServiceOrderId),
                nameof(ServiceOrderTransferEventRecord.CompanyId),
                nameof(ServiceOrderTransferEventRecord.ActorShopId)
            ]);

        AssertCompositeForeignKey<ServiceOrderRecord>(
            entity,
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ],
            [
                nameof(ServiceOrderRecord.Id),
                nameof(ServiceOrderRecord.CompanyId)
            ]);

        AssertCompositeForeignKey<ShopRecord>(
            entity,
            [
                nameof(ServiceOrderHistoryRecord.ShopId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ],
            [
                nameof(ShopRecord.Id),
                nameof(ShopRecord.CompanyId)
            ]);

        AssertCompositeForeignKey<EmployeeRecord>(
            entity,
            [
                nameof(ServiceOrderHistoryRecord.EmployeeId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ],
            [
                nameof(EmployeeRecord.Id),
                nameof(EmployeeRecord.CompanyId)
            ]);

        AssertCompositeForeignKey<ServiceOrderHistoryRecord>(
            entity,
            [
                nameof(ServiceOrderHistoryRecord.CorrectsHistoryEntryId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ],
            [
                nameof(ServiceOrderHistoryRecord.Id),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]);

        AssertIndex(entity,
            [nameof(ServiceOrderHistoryRecord.ServiceOrderId), nameof(ServiceOrderHistoryRecord.CreatedAt), nameof(ServiceOrderHistoryRecord.Id)],
            "corrects_history_entry_id IS NULL");
        AssertIndex(entity,
            [nameof(ServiceOrderHistoryRecord.CorrectsHistoryEntryId), nameof(ServiceOrderHistoryRecord.CreatedAt), nameof(ServiceOrderHistoryRecord.Id)],
            "corrects_history_entry_id IS NOT NULL");

        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderEventId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId),
                nameof(ServiceOrderHistoryRecord.ShopId)
            ]) &&
            index.IsUnique &&
            index.GetFilter() == "service_order_event_id IS NOT NULL");

        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.PaymentTransactionId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.ShopId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]) &&
            index.IsUnique &&
            index.GetFilter() == "payment_transaction_id IS NOT NULL" &&
            index.GetDatabaseName() == "uq_service_order_history_payment_transaction_source");

        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.DepositApplicationId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId),
                nameof(ServiceOrderHistoryRecord.ShopId)
            ]) &&
            index.IsUnique &&
            index.GetFilter() == "deposit_application_id IS NOT NULL");

        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderTransferEventId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId),
                nameof(ServiceOrderHistoryRecord.ShopId)
            ]) &&
            index.IsUnique &&
            index.GetFilter() == "service_order_transfer_event_id IS NOT NULL");

        Assert.Equal(4, entity.GetIndexes().Count(index => index.IsUnique));

        var correctionIndex = Assert.Single(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.CorrectsHistoryEntryId),
                nameof(ServiceOrderHistoryRecord.CreatedAt),
                nameof(ServiceOrderHistoryRecord.Id)
            ]));
        Assert.False(correctionIndex.IsUnique);
    }

    [Fact]
    public void SaveChanges_RejectsServiceOrderHistoryUpdates()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var history = new ServiceOrderHistoryRecord
        {
            Id = 1,
            CompanyId = 1,
            ServiceOrderId = 1,
            ShopId = 1,
            EmployeeId = 1,
            EmployeeNameSnapshot = "Employee",
            EntryType = "MANUAL_NOTE",
            Description = "Original entry",
            CreatedAt = DateTime.UtcNow
        };

        context.Attach(history);
        context.Entry(history).Property(item => item.Description).IsModified = true;

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SaveChanges_RejectsServiceOrderHistoryDeletes()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var history = new ServiceOrderHistoryRecord
        {
            Id = 1,
            CompanyId = 1,
            ServiceOrderId = 1,
            ShopId = 1,
            EmployeeId = 1,
            EmployeeNameSnapshot = "Employee",
            EntryType = "MANUAL_NOTE",
            Description = "Original entry",
            CreatedAt = DateTime.UtcNow
        };

        context.Attach(history);
        context.Remove(history);

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertCompositeForeignKey<TPrincipal>(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        string[] foreignKeyProperties,
        string[] principalKeyProperties)
    {
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(TPrincipal) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(foreignKeyProperties) &&
            foreignKey.PrincipalKey.Properties.Select(property => property.Name).SequenceEqual(principalKeyProperties) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }

    private static void AssertIndex(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        string[] properties,
        string filter)
    {
        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(properties) &&
            index.GetFilter() == filter);
    }
}
