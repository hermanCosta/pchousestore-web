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
    private sealed record DepositSnapshot(long Id, long ServiceOrderId, string CurrencyCode,
        decimal TargetAmount, decimal AvailableHeld, string Status, string TermsSnapshot);
    private sealed record DepositPaymentSource(long Id, long ServiceDepositId, long ServiceOrderId,
        long ShopId, string Kind, string Status, string CurrencyCode, decimal AmountApplied);
    private sealed record DepositApplicationSource(long Id, long ServiceDepositId, long ServiceOrderId,
        long ShopId, decimal AmountApplied);
    private sealed record DepositEventSource(long Id, long ServiceDepositId, long ServiceOrderId,
        long ShopId, long EmployeeId, string EventType, decimal Amount, long? PaymentTransactionId,
        long? DepositApplicationId, string? Reason, string? TermsSnapshot, string? EvidenceReference);
    private const string CheckSetVersion = "FIN-01-V2";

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

        var depositSnapshots = await db.ServiceDeposits.AsNoTracking()
            .Where(deposit => deposit.CompanyId == companyId && deposit.ShopId == shopId)
            .Select(deposit => new DepositSnapshot(
                deposit.Id, deposit.ServiceOrderId, deposit.CurrencyCode, deposit.TargetAmount,
                deposit.AvailableHeld, deposit.Status, deposit.TermsSnapshot))
            .OrderBy(deposit => deposit.Id)
            .ToListAsync(cancellationToken);
        var depositIds = depositSnapshots.Select(deposit => deposit.Id).ToArray();
        var depositPayments = depositIds.Length == 0
            ? new List<DepositPaymentSource>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId.HasValue &&
                                  depositIds.Contains(payment.ServiceDepositId.Value) &&
                                  (payment.Kind == "DEPOSIT_RECEIPT" || payment.Kind == "DEPOSIT_REFUND"))
                .Select(payment => new DepositPaymentSource(
                    payment.Id, payment.ServiceDepositId!.Value, payment.ServiceOrderId ?? 0,
                    payment.ShopId, payment.Kind, payment.Status, payment.CurrencyCode, payment.AmountApplied))
                .ToListAsync(cancellationToken);
        var depositApplications = depositIds.Length == 0
            ? new List<DepositApplicationSource>()
            : await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      depositIds.Contains(application.ServiceDepositId))
                .Select(application => new DepositApplicationSource(
                    application.Id, application.ServiceDepositId, application.ServiceOrderId,
                    application.ShopId, application.AmountApplied))
                .ToListAsync(cancellationToken);
        var depositEvents = depositIds.Length == 0
            ? new List<DepositEventSource>()
            : await db.ServiceDepositEvents.AsNoTracking()
                .Where(depositEvent => depositEvent.CompanyId == companyId &&
                                       depositIds.Contains(depositEvent.ServiceDepositId))
                .Select(depositEvent => new DepositEventSource(
                    depositEvent.Id, depositEvent.ServiceDepositId, depositEvent.ServiceOrderId,
                    depositEvent.ShopId, depositEvent.EmployeeId, depositEvent.EventType,
                    depositEvent.Amount, depositEvent.PaymentTransactionId,
                    depositEvent.DepositApplicationId, depositEvent.Reason,
                    depositEvent.TermsSnapshot, depositEvent.EvidenceReference))
                .ToListAsync(cancellationToken);

        foreach (var deposit in depositSnapshots)
        {
            var paymentsForDeposit = depositPayments
                .Where(payment => payment.ServiceDepositId == deposit.Id).ToArray();
            var applicationsForDeposit = depositApplications
                .Where(application => application.ServiceDepositId == deposit.Id).ToArray();
            var eventsForDeposit = depositEvents
                .Where(depositEvent => depositEvent.ServiceDepositId == deposit.Id).ToArray();
            var settledReceipts = paymentsForDeposit
                .Where(payment => payment.Kind == "DEPOSIT_RECEIPT" && payment.Status == "SETTLED").ToArray();
            var settledRefunds = paymentsForDeposit
                .Where(payment => payment.Kind == "DEPOSIT_REFUND" && payment.Status == "SETTLED").ToArray();
            var forfeitures = eventsForDeposit.Where(item => item.EventType == "FORFEITED").ToArray();

            var receiptsTotal = settledReceipts.Sum(item => item.AmountApplied);
            var applicationsTotal = applicationsForDeposit.Sum(item => item.AmountApplied);
            var refundsTotal = settledRefunds.Sum(item => item.AmountApplied);
            var forfeituresTotal = forfeitures.Sum(item => item.Amount);
            var expectedHeld = receiptsTotal - applicationsTotal - refundsTotal - forfeituresTotal;
            var hasSourceMismatch = paymentsForDeposit.Any(payment =>
                    payment.ServiceOrderId != deposit.ServiceOrderId ||
                    payment.CurrencyCode != deposit.CurrencyCode) ||
                applicationsForDeposit.Any(application => application.ServiceOrderId != deposit.ServiceOrderId);

            foreach (var payment in settledReceipts.Concat(settledRefunds))
            {
                var expectedType = payment.Kind == "DEPOSIT_RECEIPT" ? "RECEIVED" : "REFUNDED";
                var matchingEvents = eventsForDeposit
                    .Where(item => item.PaymentTransactionId == payment.Id).ToArray();
                if (matchingEvents.Length != 1 ||
                    matchingEvents[0].EventType != expectedType ||
                    matchingEvents[0].ServiceOrderId != deposit.ServiceOrderId ||
                    matchingEvents[0].ShopId != payment.ShopId ||
                    matchingEvents[0].Amount != payment.AmountApplied)
                    hasSourceMismatch = true;
            }

            foreach (var application in applicationsForDeposit)
            {
                var matchingEvents = eventsForDeposit
                    .Where(item => item.DepositApplicationId == application.Id).ToArray();
                if (matchingEvents.Length != 1 ||
                    matchingEvents[0].EventType != "APPLIED" ||
                    matchingEvents[0].ServiceOrderId != deposit.ServiceOrderId ||
                    matchingEvents[0].ShopId != application.ShopId ||
                    matchingEvents[0].Amount != application.AmountApplied)
                    hasSourceMismatch = true;
            }

            foreach (var depositEvent in eventsForDeposit)
            {
                if (depositEvent.EventType is "RECEIVED" or "REFUNDED")
                {
                    var source = paymentsForDeposit.SingleOrDefault(
                        payment => payment.Id == depositEvent.PaymentTransactionId);
                    var expectedKind = depositEvent.EventType == "RECEIVED"
                        ? "DEPOSIT_RECEIPT"
                        : "DEPOSIT_REFUND";
                    if (source is null || source.Kind != expectedKind || source.Status != "SETTLED" ||
                        source.AmountApplied != depositEvent.Amount ||
                        source.ShopId != depositEvent.ShopId)
                        hasSourceMismatch = true;
                }
                else if (depositEvent.EventType == "APPLIED")
                {
                    var source = applicationsForDeposit.SingleOrDefault(
                        application => application.Id == depositEvent.DepositApplicationId);
                    if (source is null || source.AmountApplied != depositEvent.Amount ||
                        source.ShopId != depositEvent.ShopId)
                        hasSourceMismatch = true;
                }
                else if (depositEvent.EventType == "FORFEITED" &&
                         (depositEvent.Amount <= 0m ||
                          string.IsNullOrWhiteSpace(depositEvent.Reason) ||
                          string.IsNullOrWhiteSpace(depositEvent.TermsSnapshot) ||
                          string.IsNullOrWhiteSpace(depositEvent.EvidenceReference) ||
                          depositEvent.TermsSnapshot != deposit.TermsSnapshot))
                {
                    hasSourceMismatch = true;
                }
                else if (depositEvent.EventType == "RELEASED" &&
                         (depositEvent.Amount != 0m ||
                          depositEvent.PaymentTransactionId is not null ||
                          depositEvent.DepositApplicationId is not null))
                {
                    hasSourceMismatch = true;
                }
            }

            var expectedStatus = receiptsTotal == 0m
                ? "OPEN"
                : expectedHeld == 0m
                    ? "CLOSED"
                    : applicationsTotal > 0m || refundsTotal > 0m || forfeituresTotal > 0m
                        ? "PARTIALLY_DISPOSED"
                        : receiptsTotal < deposit.TargetAmount
                            ? "PARTIALLY_FUNDED"
                            : "HELD";
            var observedHeld = decimal.Round(deposit.AvailableHeld, 2);
            expectedHeld = decimal.Round(expectedHeld, 2);
            if (expectedHeld != observedHeld || expectedHeld < 0m ||
                deposit.Status != expectedStatus || hasSourceMismatch)
            {
                findings.Add(new FinancialReconciliationFindingRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    CheckCode = "SERVICE_DEPOSIT_LIABILITY_MISMATCH",
                    Severity = "ERROR",
                    AggregateType = "SERVICE_DEPOSIT",
                    AggregateId = deposit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ExpectedAmount = expectedHeld,
                    ObservedAmount = observedHeld,
                    CurrencyCode = deposit.CurrencyCode,
                    Message = $"Service Deposit #{deposit.Id} has AvailableHeld {observedHeld:0.00} {deposit.CurrencyCode}; the ledger-derived liability is {expectedHeld:0.00} {deposit.CurrencyCode}. Source integrity or status mismatch: {hasSourceMismatch || deposit.Status != expectedStatus}.",
                    SourceReferencesJson = JsonSerializer.Serialize(
                        new[] { new ReconciliationReference("SERVICE_DEPOSIT", deposit.Id) }
                            .Concat(paymentsForDeposit.Select(item =>
                                new ReconciliationReference("PAYMENT_TRANSACTION", item.Id)))
                            .Concat(applicationsForDeposit.Select(item =>
                                new ReconciliationReference("DEPOSIT_APPLICATION", item.Id)))
                            .Concat(eventsForDeposit.Select(item =>
                                new ReconciliationReference("SERVICE_DEPOSIT_EVENT", item.Id))),
                        JsonSerializerOptions.Web),
                    CreatedAt = now
                });
            }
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
