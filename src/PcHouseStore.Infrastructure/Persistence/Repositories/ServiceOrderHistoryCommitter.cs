using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

/// <summary>Commits append-only History rows staged by an Application command in the shared scoped DbContext.</summary>
public sealed class ServiceOrderHistoryCommitter(PcHouseStoreDbContext dbContext) : IServiceOrderHistoryCommitter
{
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
