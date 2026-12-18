using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Finance.Reconciliation;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class FinancialReconciliationRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IFinancialReconciliationRepository
{
    private sealed record ReconciliationSource(long Id, long ServiceOrderId, decimal AmountApplied);
    private sealed record ReconciliationReference(string SourceType, long SourceId);
    private const string CheckSetVersion = "FIN-01-V1";

    public async Task<FinancialReconciliationRunDto> RunServiceOrderBalanceCheckAsync(
        ValidatedEmployee actor, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        var companyId = shopSession.CompanyId;
        var shopId = shopSession.ShopId;
        var shop = await db.Shops.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == shopId && item.CompanyId == companyId, cancellationToken);
        if (shop is null)
            throw new FinancialReconciliationException(
                "shop_session_invalid", "The active ShopSession does not resolve to a Shop in this Company.", 401);

        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(shop.TimeZone);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new FinancialReconciliationException(
                "shop_timezone_invalid", "The Shop timezone is not configured with a valid system timezone.", 422, exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new FinancialReconciliationException(
                "shop_timezone_invalid", "The Shop timezone configuration is invalid.", 422, exception);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var businessDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, timeZone));
        var orders = await db.ServiceOrders.AsNoTracking()
            .Where(order => order.CompanyId == companyId && order.ShopId == shopId)
            .Select(order => new
            {
                order.Id,
                order.DisplayNumber,
                order.Total,
                order.BalanceDue,
                order.CurrencyCode
            })
            .OrderBy(order => order.Id)
            .ToListAsync(cancellationToken);

        var orderIds = orders.Select(order => order.Id).ToArray();
        var payments = orderIds.Length == 0
            ? new List<ReconciliationSource>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(payment =>
                    payment.CompanyId == companyId &&
                    payment.ShopId == shopId &&
                    payment.ServiceOrderId.HasValue &&
                    orderIds.Contains(payment.ServiceOrderId.Value) &&
                    payment.Kind == "PAYMENT" &&
                    payment.Status == "SETTLED")
                .Select(payment => new ReconciliationSource(
                    payment.Id, payment.ServiceOrderId!.Value, payment.AmountApplied))
                .ToListAsync(cancellationToken);

        var depositApplications = orderIds.Length == 0
            ? new List<ReconciliationSource>()
            : await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      application.ShopId == shopId &&
                                      orderIds.Contains(application.ServiceOrderId))
                .Select(application => new ReconciliationSource(
                    application.Id, application.ServiceOrderId, application.AmountApplied))
                .ToListAsync(cancellationToken);

        var paymentsByOrder = payments.GroupBy(item => item.ServiceOrderId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var depositsByOrder = depositApplications.GroupBy(item => item.ServiceOrderId)
            .ToDictionary(group => group.Key, group => group.ToArray());

        var findings = new List<FinancialReconciliationFindingRecord>();
        foreach (var order in orders)
        {
            var orderPayments = paymentsByOrder.GetValueOrDefault(order.Id) ?? [];
            var orderDeposits = depositsByOrder.GetValueOrDefault(order.Id) ?? [];
            var expected = decimal.Round(
                order.Total - orderPayments.Sum(item => item.AmountApplied) -
                orderDeposits.Sum(item => item.AmountApplied), 2);
            var observed = decimal.Round(order.BalanceDue, 2);
            if (expected == observed)
                continue;

            findings.Add(new FinancialReconciliationFindingRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                CheckCode = "SERVICE_ORDER_BALANCE_MISMATCH",
                Severity = "ERROR",
                AggregateType = "SERVICE_ORDER",
                AggregateId = order.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ExpectedAmount = expected,
                ObservedAmount = observed,
                CurrencyCode = order.CurrencyCode,
                Message = $"Service Order #{order.DisplayNumber} has BalanceDue {observed:0.00} EUR; the ledger-derived balance is {expected:0.00} EUR.",
                SourceReferencesJson = JsonSerializer.Serialize(
                    new[] { new ReconciliationReference("SERVICE_ORDER", order.Id) }
                        .Concat(orderPayments.Select(item =>
                            new ReconciliationReference("PAYMENT_TRANSACTION", item.Id)))
                        .Concat(orderDeposits.Select(item =>
                            new ReconciliationReference("DEPOSIT_APPLICATION", item.Id))),
                    JsonSerializerOptions.Web),
                CreatedAt = now
            });
        }

        var run = new FinancialReconciliationRunRecord
        {
            CompanyId = companyId,
            ShopId = shopId,
            BusinessDate = businessDate,
            Trigger = "MANUAL",
            InitiatorType = "EMPLOYEE",
            InitiatedByEmployeeId = actor.EmployeeId,
            CheckSetVersion = CheckSetVersion,
            Status = "RUNNING",
            StartedAt = now,
            ScopeJson = JsonSerializer.Serialize(new
            {
                aggregateType = "SERVICE_ORDER",
                checkCode = "SERVICE_ORDER_BALANCE_MISMATCH"
            })
        };
        db.FinancialReconciliationRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var finding in findings)
            finding.RunId = run.Id;
        db.FinancialReconciliationFindings.AddRange(findings);

        var completedAt = timeProvider.GetUtcNow().UtcDateTime;
        run.Status = findings.Count == 0 ? "PASSED" : "FAILED";
        run.CompletedAt = completedAt;
        run.ErrorCount = findings.Count;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new FinancialReconciliationRunDto(
            run.Id, run.BusinessDate, run.Trigger, run.Status, run.StartedAt, completedAt,
            run.ErrorCount,
            findings.Select(finding => new FinancialReconciliationFindingDto(
                finding.CheckCode, finding.Severity, finding.AggregateType, finding.AggregateId,
                finding.ExpectedAmount!.Value, finding.ObservedAmount!.Value,
                finding.CurrencyCode, finding.Message)).ToArray());
    }
}
