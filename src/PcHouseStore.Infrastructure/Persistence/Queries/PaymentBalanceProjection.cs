using Microsoft.EntityFrameworkCore;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Queries;

/// <summary>
/// Calculates receivable balances from settled financial ledger entries.
/// Refunds and un-applied deposit receipts are deliberately excluded: refunds are
/// cash outflows, while a deposit reduces an order balance only after application.
/// </summary>
public sealed class PaymentBalanceProjection(PcHouseStoreDbContext db)
{
    public async Task<decimal> GetSaleBalanceAsync(
        long companyId,
        long saleId,
        decimal saleTotal,
        CancellationToken cancellationToken = default)
    {
        var settledPayments = await db.PaymentTransactions.AsNoTracking()
            .Where(payment => payment.CompanyId == companyId &&
                              payment.SaleId == saleId &&
                              payment.Kind == "PAYMENT" &&
                              payment.Status == "SETTLED")
            .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;

        return saleTotal - settledPayments;
    }

    public async Task<IReadOnlyDictionary<long, decimal>> GetServiceOrderBalancesAsync(
        long companyId,
        IReadOnlyCollection<long> serviceOrderIds,
        CancellationToken cancellationToken = default)
    {
        if (serviceOrderIds.Count == 0)
            return new Dictionary<long, decimal>();

        var payments = await db.PaymentTransactions.AsNoTracking()
            .Where(payment => payment.CompanyId == companyId &&
                              payment.ServiceOrderId != null &&
                              serviceOrderIds.Contains(payment.ServiceOrderId.Value) &&
                              payment.Kind == "PAYMENT" &&
                              payment.Status == "SETTLED")
            .GroupBy(payment => payment.ServiceOrderId!.Value)
            .Select(group => new { ServiceOrderId = group.Key, Amount = group.Sum(payment => payment.AmountApplied) })
            .ToDictionaryAsync(row => row.ServiceOrderId, row => row.Amount, cancellationToken);

        var applications = await db.DepositApplications.AsNoTracking()
            .Where(application => application.CompanyId == companyId &&
                                  serviceOrderIds.Contains(application.ServiceOrderId))
            .GroupBy(application => application.ServiceOrderId)
            .Select(group => new { ServiceOrderId = group.Key, Amount = group.Sum(application => application.AmountApplied) })
            .ToDictionaryAsync(row => row.ServiceOrderId, row => row.Amount, cancellationToken);

        var totals = await db.ServiceOrders.AsNoTracking()
            .Where(order => order.CompanyId == companyId && serviceOrderIds.Contains(order.Id))
            .Select(order => new { order.Id, order.Total })
            .ToDictionaryAsync(row => row.Id, row => row.Total, cancellationToken);

        return totals.ToDictionary(
            pair => pair.Key,
            pair => pair.Value - payments.GetValueOrDefault(pair.Key) - applications.GetValueOrDefault(pair.Key));
    }
}
