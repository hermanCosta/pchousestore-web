using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.IntegrationTests;

public sealed class StockReturnPersistenceModelTests
{
    [Fact]
    public void StockReturnModel_MapsShopScopedTargetAndFinancialReference()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test").Options;
        using var context = new PcHouseStoreDbContext(options);
        var model = context.GetService<IDesignTimeModel>().Model;
        var entity = model.FindEntityType("PcHouseStore.Infrastructure.Persistence.Entities.StockReturnRecord");
        Assert.NotNull(entity);
        Assert.Equal("stock_return", entity!.GetTableName());
        Assert.Contains(entity.GetCheckConstraints(), item => item.Name == "ck_stock_return_target_xor");
        Assert.Contains(entity.GetForeignKeys(), item => item.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "SaleId", "ShopId", "CompanyId" }));
        Assert.Contains(entity.GetForeignKeys(), item => item.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "RefundPaymentTransactionId", "CompanyId" }));
    }

    [Fact]
    public void InventoryMovementModel_MapsReturnInToExactInspectedLine()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test").Options;
        using var context = new PcHouseStoreDbContext(options);
        var entity = context.GetService<IDesignTimeModel>().Model
            .FindEntityType("PcHouseStore.Infrastructure.Persistence.Entities.InventoryMovementRecord");

        Assert.NotNull(entity);
        Assert.Contains(entity!.GetCheckConstraints(), item => item.Name == "ck_inventory_movement_stock_return_source");
        Assert.Contains(entity.GetIndexes(), item => item.GetDatabaseName() == "uq_inventory_movement_stock_return_line" && item.IsUnique);
        Assert.Contains(entity.GetForeignKeys(), item => item.Properties.Select(property => property.Name)
            .SequenceEqual(new[] { "StockReturnLineId", "ShopId", "CompanyId", "ProductCatalogItemId" }));
    }

    [Fact]
    public void StockReturnLineModel_MapsSourceAndInspectionDisposition()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test").Options;
        using var context = new PcHouseStoreDbContext(options);
        var entity = context.GetService<IDesignTimeModel>().Model
            .FindEntityType("PcHouseStore.Infrastructure.Persistence.Entities.StockReturnLineRecord");

        Assert.NotNull(entity);
        Assert.Equal("stock_return_line", entity!.GetTableName());
        Assert.Contains(entity.GetCheckConstraints(), item => item.Name == "ck_stock_return_line_source_xor");
        Assert.Contains(entity.GetCheckConstraints(), item => item.Name == "ck_stock_return_line_inspection");
        Assert.Contains(entity.GetKeys(), item => item.Properties.Select(property => property.Name)
            .SequenceEqual(new[] { "Id", "ShopId", "CompanyId", "ProductCatalogItemId" }));
        Assert.Contains(entity.GetForeignKeys(), item => item.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "SaleItemId", "SaleId", "CompanyId", "ProductCatalogItemId", "SourceItemType" }));
        Assert.Contains(entity.GetForeignKeys(), item => item.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "ServiceOrderItemId", "ServiceOrderId", "CompanyId", "ProductCatalogItemId", "SourceItemType" }));
    }
}
