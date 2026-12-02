using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderEventPersistenceTests
{
    [Fact]
    public void ServiceOrderEventModel_MapsCompanyAndShopScopedAuditShape()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var entity = context.Model.FindEntityType(typeof(ServiceOrderEventRecord));

        Assert.NotNull(entity);
        Assert.Equal("service_order_event", entity!.GetTableName());
        Assert.Equal("jsonb", entity.FindProperty(nameof(ServiceOrderEventRecord.PayloadJson))!.GetColumnType());
        Assert.Equal("timestamp with time zone", entity.FindProperty(nameof(ServiceOrderEventRecord.OccurredAt))!.GetColumnType());

        var candidateKey = Assert.Single(entity.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
            [
                nameof(ServiceOrderEventRecord.Id),
                nameof(ServiceOrderEventRecord.ServiceOrderId),
                nameof(ServiceOrderEventRecord.CompanyId),
                nameof(ServiceOrderEventRecord.ShopId)
            ]));
        Assert.Equal("ak_service_order_event_id_order_company_shop", candidateKey.GetName());

        AssertCompanyScopedForeignKey<ServiceOrderRecord>(
            entity,
            nameof(ServiceOrderEventRecord.ServiceOrderId),
            nameof(ServiceOrderEventRecord.CompanyId));

        AssertCompanyScopedForeignKey<ShopRecord>(
            entity,
            nameof(ServiceOrderEventRecord.ShopId),
            nameof(ServiceOrderEventRecord.CompanyId));

        AssertCompanyScopedForeignKey<EmployeeRecord>(
            entity,
            nameof(ServiceOrderEventRecord.EmployeeId),
            nameof(ServiceOrderEventRecord.CompanyId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveChanges_RejectsServiceOrderEventUpdatesAndDeletes(bool delete)
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var auditEvent = new ServiceOrderEventRecord
        {
            Id = 1,
            CompanyId = 1,
            ServiceOrderId = 1,
            ShopId = 1,
            EmployeeId = 1,
            EventType = "SERVICE_ORDER_CREATED",
            Description = "Service order created",
            OccurredAt = DateTime.UtcNow
        };

        context.Attach(auditEvent);
        if (delete)
        {
            context.Remove(auditEvent);
        }
        else
        {
            context.Entry(auditEvent).Property(item => item.Description).IsModified = true;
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
