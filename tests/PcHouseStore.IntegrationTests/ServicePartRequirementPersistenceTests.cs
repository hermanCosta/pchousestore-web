using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class ServicePartRequirementPersistenceTests
{
    [Fact]
    public void ServicePartRequirementModel_EnforcesProductOrderAndShopScope()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;
        using var context = new PcHouseStoreDbContext(options);

        var requirement = context.Model.FindEntityType(typeof(ServicePartRequirementRecord));
        Assert.NotNull(requirement);
        Assert.Equal("service_part_requirement", requirement!.GetTableName());
        Assert.Contains(requirement.GetKeys(), key =>
            key.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "Id", "ServiceOrderId", "ShopId", "CompanyId" }));
        Assert.Contains(requirement.GetIndexes(), index =>
            index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { "ServiceOrderItemId" }));
        Assert.Contains(requirement.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceOrderItemRecord) &&
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    "ServiceOrderItemId", "ServiceOrderId", "CompanyId", "ProductCatalogItemId", "SourceItemType"
                }));
        Assert.Contains(requirement.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ServiceOrderRecord));
        Assert.Contains(requirement.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ShopRecord));
        Assert.Contains(requirement.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(EmployeeRecord));
        Assert.Contains(context.Database.GetMigrations(), migration =>
            migration == "20261213030000_AddServicePartRequirements");
    }
}
