using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderTransferEventPersistenceTests
{
    [Fact]
    public void TransferEventModel_MapsActorShopAndAcceptedFinancialEvidence()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var transferEvent = context.Model.FindEntityType(typeof(ServiceOrderTransferEventRecord));
        var financialEvent = context.Model.FindEntityType(typeof(ServiceOrderTransferFinancialEventRecord));

        Assert.NotNull(transferEvent);
        Assert.NotNull(financialEvent);
        Assert.Equal("service_order_transfer_event", transferEvent!.GetTableName());
        Assert.Equal("service_order_transfer_financial_event", financialEvent!.GetTableName());
        Assert.Equal("jsonb", transferEvent.FindProperty(nameof(ServiceOrderTransferEventRecord.PayloadJson))!.GetColumnType());
        Assert.Equal("timestamp with time zone", transferEvent.FindProperty(nameof(ServiceOrderTransferEventRecord.OccurredAt))!.GetColumnType());

        Assert.Contains(transferEvent.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferEventRecord.Id),
                nameof(ServiceOrderTransferEventRecord.ServiceOrderId),
                nameof(ServiceOrderTransferEventRecord.CompanyId),
                nameof(ServiceOrderTransferEventRecord.ActorShopId)
            ]));

        Assert.Contains(transferEvent.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceOrderTransferRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferEventRecord.ServiceOrderTransferId),
                nameof(ServiceOrderTransferEventRecord.ServiceOrderId),
                nameof(ServiceOrderTransferEventRecord.SourceShopId),
                nameof(ServiceOrderTransferEventRecord.DestinationShopId),
                nameof(ServiceOrderTransferEventRecord.CompanyId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(transferEvent.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ShopRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferEventRecord.ActorShopId),
                nameof(ServiceOrderTransferEventRecord.CompanyId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(transferEvent.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceOrderTransferFinancialEventRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferEventRecord.FinancialEventId),
                nameof(ServiceOrderTransferEventRecord.ServiceOrderTransferId),
                nameof(ServiceOrderTransferEventRecord.ServiceOrderId),
                nameof(ServiceOrderTransferEventRecord.CompanyId)
            ]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(transferEvent.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferEventRecord.ServiceOrderTransferId)
            ]) &&
            index.IsUnique &&
            index.GetFilter() == "event_type = 'TRANSFER_RECEIVED'");

        Assert.Contains(transferEvent.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferEventRecord.ServiceOrderId),
                nameof(ServiceOrderTransferEventRecord.EventType)
            ]));

        Assert.Contains(financialEvent.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderTransferFinancialEventRecord.ServiceOrderTransferId)
            ]) &&
            index.IsUnique);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveChanges_RejectsTransferEventUpdatesAndDeletes(bool delete)
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var auditEvent = new ServiceOrderTransferEventRecord
        {
            Id = 1,
            CompanyId = 1,
            ServiceOrderTransferId = 1,
            ServiceOrderId = 1,
            SourceShopId = 1,
            DestinationShopId = 2,
            ActorShopId = 1,
            EventType = "TRANSFER_DISPATCHED",
            EmployeeId = 1,
            EmployeeNameSnapshot = "Employee",
            OccurredAt = DateTime.UtcNow
        };

        context.Attach(auditEvent);
        if (delete)
        {
            context.Remove(auditEvent);
        }
        else
        {
            context.Entry(auditEvent).Property(item => item.Reason).IsModified = true;
        }

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Contains("append-only", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
