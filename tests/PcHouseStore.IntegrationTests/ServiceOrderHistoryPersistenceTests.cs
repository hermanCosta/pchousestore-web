using Microsoft.EntityFrameworkCore;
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

        var alternateKey = Assert.Single(entity.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.Id),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]));
        Assert.Equal("ak_service_order_history_id_order_company", alternateKey.GetName());

        Assert.Contains(entity.GetForeignKeys(), fk =>
            fk.PrincipalEntityType.ClrType == typeof(ServiceOrderEventRecord) &&
            fk.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderEventId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(entity.GetForeignKeys(), fk =>
            fk.PrincipalEntityType.ClrType == typeof(ServiceOrderRecord) &&
            fk.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(entity.GetForeignKeys(), fk =>
            fk.PrincipalEntityType.ClrType == typeof(ShopRecord) &&
            fk.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.ShopId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(entity.GetForeignKeys(), fk =>
            fk.PrincipalEntityType.ClrType == typeof(EmployeeRecord) &&
            fk.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.EmployeeId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(entity.GetForeignKeys(), fk =>
            fk.PrincipalEntityType.ClrType == typeof(ServiceOrderHistoryRecord) &&
            fk.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.CorrectsHistoryEntryId),
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CompanyId)
            ]) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.ServiceOrderId),
                nameof(ServiceOrderHistoryRecord.CreatedAt),
                nameof(ServiceOrderHistoryRecord.Id)
            ]) &&
            index.GetFilter() == "corrects_history_entry_id IS NULL");

        Assert.Contains(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderHistoryRecord.CorrectsHistoryEntryId),
                nameof(ServiceOrderHistoryRecord.CreatedAt),
                nameof(ServiceOrderHistoryRecord.Id)
            ]) &&
            index.GetFilter() == "corrects_history_entry_id IS NOT NULL");

        Assert.Equal(4, entity.GetIndexes().Count(index => index.IsUnique));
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
}
