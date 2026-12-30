using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.UnitTests;

public sealed class RefurbishedUnitImageImmutabilityTests
{
    [Fact]
    public void SaveChanges_RejectsStoredImageContentMutation()
    {
        using var context = CreateContext();
        var image = new StoredImageRecord
        {
            Id = 1,
            CompanyId = 1,
            ContentType = "image/png",
            Content = [1, 2, 3],
            Sha256 = new byte[32],
            LengthBytes = 3,
            UploadedByEmployeeId = 1,
            UploadedAt = DateTime.UtcNow
        };
        context.Attach(image);
        image.Content = [4, 5, 6];

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        Assert.Contains("evidence are immutable", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveChangesAsync_RejectsStoredImageDeletion()
    {
        await using var context = CreateContext();
        context.Entry(new StoredImageRecord { Id = 1, CompanyId = 1 }).State = EntityState.Deleted;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.SaveChangesAsync());

        Assert.Contains("evidence are immutable", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveChanges_RejectsImageOwnershipMutation()
    {
        using var context = CreateContext();
        var image = new RefurbishedUnitImageRecord
        {
            Id = 1,
            CompanyId = 1,
            RefurbishedUnitId = 2,
            OriginalStoredImageId = 3,
            ProcessedStoredImageId = 4,
            DisplayOrder = 0,
            AddedAt = DateTime.UtcNow
        };
        context.Attach(image);
        image.DisplayOrder = 1;

        var exception = Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        Assert.Contains("evidence are immutable", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveChangesAsync_RejectsImageOwnershipDeletion()
    {
        await using var context = CreateContext();
        context.Entry(new RefurbishedUnitImageRecord { Id = 1, CompanyId = 1 }).State = EntityState.Deleted;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.SaveChangesAsync());

        Assert.Contains("evidence are immutable", exception.Message, StringComparison.Ordinal);
    }

    private static PcHouseStoreDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_immutability_tests;Username=test;Password=test")
            .Options;
        return new PcHouseStoreDbContext(options);
    }
}
