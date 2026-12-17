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
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType("PcHouseStore.Infrastructure.Persistence.Entities.StockReturnRecord");
        Assert.NotNull(entity);
        Assert.Equal("stock_return", entity!.GetTableName());
        Assert.Contains(entity.GetCheckConstraints(), item => item.Name == "ck_stock_return_target_xor");
        Assert.Contains(entity.GetForeignKeys(), item => item.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "SaleId", "ShopId", "CompanyId" }));
        Assert.Contains(entity.GetForeignKeys(), item => item.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "RefundPaymentTransactionId", "CompanyId" }));
    }
}
