using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.ServiceOrders.FinancialDetails;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderFinancialDetailsRepository(PcHouseStoreDbContext db)
    : IServiceOrderFinancialDetailsRepository
{
    public async Task<ServiceOrderFinancialDetailsDto?> GetAsync(
        long companyId,
        long shopId,
        long serviceOrderId,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));
        if (serviceOrderId <= 0) throw new ArgumentOutOfRangeException(nameof(serviceOrderId));

        var order = await db.ServiceOrders.AsNoTracking()
            .SingleOrDefaultAsync(item =>
                item.Id == serviceOrderId &&
                item.CompanyId == companyId &&
                item.ShopId == shopId,
                cancellationToken);
        if (order is null)
            return null;

        var deposits = await db.ServiceDeposits.AsNoTracking()
            .Where(item =>
                item.CompanyId == companyId &&
                item.ShopId == shopId &&
                item.ServiceOrderId == serviceOrderId)
            .OrderBy(item => item.Id)
            .ToArrayAsync(cancellationToken);
        var depositIds = deposits.Select(item => item.Id).ToArray();

        var transactions = await db.PaymentTransactions.AsNoTracking()
            .Where(item =>
                item.CompanyId == companyId &&
                item.ShopId == shopId &&
                (item.ServiceOrderId == serviceOrderId ||
                 (item.ServiceDepositId.HasValue && depositIds.Contains(item.ServiceDepositId.Value))))
            .OrderBy(item => item.CreatedAt)
            .ThenBy(item => item.Id)
            .ToArrayAsync(cancellationToken);
        var transactionIds = transactions.Select(item => item.Id).ToArray();

        var allocationRows = await (
            from allocation in db.PaymentAllocations.AsNoTracking()
            join method in db.PaymentMethods.AsNoTracking()
                on allocation.PaymentMethodId equals method.Id
            where transactionIds.Contains(allocation.PaymentTransactionId)
            orderby allocation.PaymentTransactionId, allocation.Id
            select new
            {
                allocation.Id,
                allocation.PaymentTransactionId,
                method.Code,
                allocation.AmountApplied,
                allocation.AmountTendered,
                allocation.ChangeAmount,
                allocation.CashPaidOut,
                allocation.CardRefundedAmount,
                allocation.OriginalPaymentAllocationId,
                allocation.ProviderReference
            }).ToArrayAsync(cancellationToken);

        var allocationsByTransaction = allocationRows
            .GroupBy(item => item.PaymentTransactionId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ServiceOrderFinancialAllocationDto>)group.Select(item =>
                    new ServiceOrderFinancialAllocationDto(
                        item.Id.ToString(CultureInfo.InvariantCulture),
                        item.Code,
                        item.AmountApplied,
                        item.AmountTendered,
                        item.ChangeAmount,
                        item.CashPaidOut,
                        item.CardRefundedAmount,
                        item.OriginalPaymentAllocationId?.ToString(CultureInfo.InvariantCulture),
                        item.ProviderReference)).ToArray());

        var applications = depositIds.Length == 0
            ? []
            : await db.DepositApplications.AsNoTracking()
                .Where(item =>
                    item.CompanyId == companyId &&
                    item.ShopId == shopId &&
                    item.ServiceOrderId == serviceOrderId &&
                    depositIds.Contains(item.ServiceDepositId))
                .ToArrayAsync(cancellationToken);

        var forfeitures = depositIds.Length == 0
            ? []
            : await db.ServiceDepositEvents.AsNoTracking()
                .Where(item =>
                    item.CompanyId == companyId &&
                    item.ShopId == shopId &&
                    depositIds.Contains(item.ServiceDepositId) &&
                    item.EventType == "FORFEITED")
                .ToArrayAsync(cancellationToken);

        var transactionsByDeposit = transactions
            .Where(item => item.ServiceDepositId.HasValue)
            .GroupBy(item => item.ServiceDepositId!.Value)
            .ToDictionary(group => group.Key, group => group.ToArray());

        var depositDtos = deposits.Select(deposit =>
        {
            var depositTransactions = transactionsByDeposit.GetValueOrDefault(deposit.Id) ?? [];
            var depositApplications = applications.Where(item => item.ServiceDepositId == deposit.Id);
            var depositForfeitures = forfeitures.Where(item => item.ServiceDepositId == deposit.Id);
            return new ServiceOrderDepositFinancialDto(
                deposit.Id.ToString(CultureInfo.InvariantCulture),
                deposit.Purpose,
                deposit.Status,
                deposit.TargetAmount,
                deposit.AvailableHeld,
                depositTransactions.Where(item => item.Kind == "DEPOSIT_RECEIPT" && item.Status == "SETTLED")
                    .Sum(item => item.AmountApplied),
                depositApplications.Sum(item => item.AmountApplied),
                depositTransactions.Where(item => item.Kind == "DEPOSIT_REFUND" && item.Status == "SETTLED")
                    .Sum(item => item.AmountApplied),
                depositForfeitures.Sum(item => item.Amount),
                deposit.CurrencyCode);
        }).ToArray();

        var transactionDtos = transactions.Select(payment => new ServiceOrderFinancialTransactionDto(
            payment.Id.ToString(CultureInfo.InvariantCulture),
            payment.ServiceDepositId.HasValue ? "SERVICE_DEPOSIT" : "SERVICE_ORDER",
            payment.Kind,
            payment.Status,
            payment.AmountApplied,
            payment.CurrencyCode,
            payment.CreatedAt,
            payment.SettledAt,
            payment.OriginalTransactionId?.ToString(CultureInfo.InvariantCulture),
            payment.Reason,
            allocationsByTransaction.GetValueOrDefault(payment.Id) ?? Array.Empty<ServiceOrderFinancialAllocationDto>())).ToArray();

        return new ServiceOrderFinancialDetailsDto(
            order.Id.ToString(CultureInfo.InvariantCulture),
            order.CurrencyCode,
            order.Total,
            order.BalanceDue,
            transactions.Where(item =>
                    item.ServiceOrderId == serviceOrderId &&
                    item.Kind == "PAYMENT" &&
                    item.Status == "SETTLED")
                .Sum(item => item.AmountApplied),
            applications.Sum(item => item.AmountApplied),
            transactions.Where(item =>
                    item.Kind is "REFUND" or "DEPOSIT_REFUND" &&
                    item.Status == "SETTLED")
                .Sum(item => item.AmountApplied),
            transactionDtos,
            depositDtos);
    }
}
