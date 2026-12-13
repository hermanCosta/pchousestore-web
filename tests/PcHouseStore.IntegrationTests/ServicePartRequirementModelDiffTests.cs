using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Metadata;
using PcHouseStore.Infrastructure.Persistence;
using Xunit.Abstractions;

namespace PcHouseStore.IntegrationTests;

public sealed class ServicePartRequirementModelDiffTests(ITestOutputHelper output)
{
    [Fact]
    public void RuntimeModel_MatchesMigrationSnapshot()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;
        using var context = new PcHouseStoreDbContext(options);
        var migrationsAssembly = context.GetService<IMigrationsAssembly>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var runtimeModel = context.GetService<IDesignTimeModel>().Model;
        var snapshotModel = context.GetService<IModelRuntimeInitializer>()
            .Initialize(migrationsAssembly.ModelSnapshot!.Model, designTime: true);
        var differences = differ.GetDifferences(
            snapshotModel.GetRelationalModel(),
            runtimeModel.GetRelationalModel());

        foreach (var difference in differences)
            output.WriteLine($"{difference.GetType().Name}: {difference}");

        Assert.Empty(differences);
    }
}
