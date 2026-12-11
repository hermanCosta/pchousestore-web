using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderHistoryRepositoryUnitTests
{
    [Fact]
    public void StageAppendOnlyTracksHistoryAndDoesNotSaveOrBeginTransaction()
    {
        var saveChanges = new SaveChangesCounter();
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=not_used;Username=test;Password=test;Timeout=1")
            .AddInterceptors(saveChanges)
            .Options;
        using var context = new PcHouseStoreDbContext(options);
        var repository = new ServiceOrderHistoryRepository(context, new ServiceOrderHistoryCursor(new PassThroughProtectionProvider()));

        repository.StageAppend(new ServiceOrderHistoryAppendData(
            1, 2, 3, 4, "Employee", "MANUAL_NOTE", "note", DateTime.SpecifyKind(new DateTime(2026, 12, 8), DateTimeKind.Utc)));

        var staged = Assert.Single(context.ChangeTracker.Entries<ServiceOrderHistoryRecord>());
        Assert.Equal(EntityState.Added, staged.State);
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Equal(0, saveChanges.Count);
    }

    private sealed class SaveChangesCounter : SaveChangesInterceptor
    {
        public int Count { get; private set; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Count++;
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class PassThroughProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => new PassThroughProtector();
    }

    private sealed class PassThroughProtector : IDataProtector
    {
        public IDataProtector CreateProtector(string purpose) => this;
        public byte[] Protect(byte[] plaintext) => plaintext;
        public byte[] Unprotect(byte[] protectedData) => protectedData;
    }
}
