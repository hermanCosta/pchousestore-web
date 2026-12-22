using System.Data;
using System.Globalization;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceDepositRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    IServiceOrderHistoryRepository historyRepository,
    IServiceOrderSettlementStockConsumer stockConsumer,
    TimeProvider timeProvider) : IServiceDepositRepository
{
    private const string OperationCode = "SERVICE_DEPOSIT_CREATE";
    private const string ResourceType = "ServiceOrder";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceDepositDto> CreateAsync(
        CreateServiceDepositCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var purpose = command.Purpose.Trim().ToUpperInvariant();
        var termsSnapshot = command.TermsSnapshot.Trim();
        var notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim();
        var requestHash = CalculateRequestHash(new
        {
            command.ServiceOrderId,
            purpose,
            command.TargetAmount,
            termsSnapshot,
            notes,
            command.ValidUntil
        });

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';",
                cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await db.Companies.AsNoTracking().AnyAsync(
                    company => company.Id == companyId && company.IsActive, cancellationToken) ||
                !await db.Shops.AsNoTracking().AnyAsync(
                    shop => shop.Id == shopId && shop.CompanyId == companyId && shop.IsActive, cancellationToken))
                throw new ServiceDepositException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var serviceOrder = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (serviceOrder is null)
                throw new ServiceDepositException(
                    "service_order_not_found",
                    "The ServiceOrder was not found in the active Shop.",
                    404);

            if (serviceOrder.Status is "CANCELLED" or "PICKED")
                throw new ServiceDepositException(
                    "service_order_not_payable",
                    "A cancelled or picked-up ServiceOrder cannot receive a new deposit.",
                    409);

            if (serviceOrder.CurrencyCode != "EUR")
                throw new ServiceDepositException(
                    "unsupported_currency",
                    "Service deposits currently support EUR only.",
                    409);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var claim = await ClaimIdempotencyAsync(
                shopId, serviceOrder.Id, command.IdempotencyKey, requestHash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<ServiceDepositDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored ServiceDeposit response is invalid.");
            }

            var deposit = new ServiceDepositRecord
            {
                CompanyId = companyId,
                OriginShopId = shopId,
                ShopId = shopId,
                ServiceOrderId = serviceOrder.Id,
                Purpose = purpose,
                CurrencyCode = serviceOrder.CurrencyCode,
                TargetAmount = command.TargetAmount,
                AvailableHeld = 0m,
                ValidUntil = command.ValidUntil,
                Status = "OPEN",
                ReviewRequired = false,
                TermsSnapshot = termsSnapshot,
                Notes = notes,
                CreatedByEmployeeId = actor.EmployeeId
            };
            db.ServiceDeposits.Add(deposit);
            await db.SaveChangesAsync(cancellationToken);

            var description = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Service deposit #{0} created ({1}) for {2} {3:0.00}. Terms snapshot recorded.",
                deposit.Id,
                purpose,
                deposit.CurrencyCode,
                deposit.TargetAmount);
            var serviceOrderEvent = new ServiceOrderEventRecord
            {
                CompanyId = companyId,
                ServiceOrderId = serviceOrder.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "DEPOSIT_CREATED",
                Description = description,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    serviceDepositId = deposit.Id,
                    purpose,
                    targetAmount = deposit.TargetAmount,
                    currencyCode = deposit.CurrencyCode,
                    termsSnapshot,
                    notes,
                    validUntil = deposit.ValidUntil,
                    originShopId = deposit.OriginShopId
                }, JsonOptions),
                OccurredAt = now
            };
            db.ServiceOrderEvents.Add(serviceOrderEvent);
            await db.SaveChangesAsync(cancellationToken);

            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId,
                serviceOrder.Id,
                shopId,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                "DEPOSIT_CREATED",
                description,
                now,
                new ServiceOrderHistorySourceReference(
                    ServiceOrderHistorySourceType.ServiceOrderEvent,
                    serviceOrderEvent.Id)));
            await db.SaveChangesAsync(cancellationToken);

            var response = new ServiceDepositDto(
                deposit.Id.ToString(),
                serviceOrder.Id.ToString(),
                deposit.Purpose,
                deposit.TargetAmount,
                deposit.AvailableHeld,
                deposit.CurrencyCode,
                deposit.Status,
                deposit.TermsSnapshot,
                deposit.Notes,
                deposit.ValidUntil,
                deposit.OriginShopId,
                deposit.ShopId,
                now,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot);

            await CompleteIdempotencyAsync(
                shopId,
                serviceOrder.Id,
                command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions),
                now,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (ServiceDepositException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new ServiceDepositException(
                "service_deposit_conflict",
                "The ServiceOrder is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }


    public async Task<ServiceDepositReceiptDto> RecordReceiptAsync(
        RecordServiceDepositReceiptCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var allocations = command.Allocations!.Select(allocation => allocation with
        {
            PaymentMethodCode = allocation.PaymentMethodCode.Trim().ToUpperInvariant(),
            ProviderReference = string.IsNullOrWhiteSpace(allocation.ProviderReference)
                ? null
                : allocation.ProviderReference.Trim()
        }).ToArray();
        var amount = allocations.Sum(allocation => allocation.AmountApplied);
        var requestHash = CalculateRequestHash(new
        {
            command.ServiceOrderId,
            command.ServiceDepositId,
            allocations = allocations.Select(allocation => new
            {
                paymentMethodCode = allocation.PaymentMethodCode,
                amountApplied = allocation.AmountApplied,
                amountTendered = allocation.AmountTendered,
                changeAmount = allocation.ChangeAmount,
                providerReference = allocation.ProviderReference
            }).ToArray()
        });

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';",
                cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await db.Companies.AsNoTracking().AnyAsync(
                    company => company.Id == companyId && company.IsActive, cancellationToken) ||
                !await db.Shops.AsNoTracking().AnyAsync(
                    shop => shop.Id == shopId && shop.CompanyId == companyId && shop.IsActive, cancellationToken))
                throw new ServiceDepositException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var serviceOrder = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (serviceOrder is null)
                throw new ServiceDepositException(
                    "service_order_not_found", "The ServiceOrder was not found in the active Shop.", 404);
            var deposit = await db.ServiceDeposits
                .FromSqlInterpolated($"""
                    SELECT * FROM service_deposit
                    WHERE id = {command.ServiceDepositId}
                      AND service_order_id = {serviceOrder.Id}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (deposit is null)
                throw new ServiceDepositException(
                    "service_deposit_not_found",
                    "The ServiceDeposit was not found in the active Shop and ServiceOrder.",
                    404);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var claim = await ClaimReceiptIdempotencyAsync(
                shopId, deposit.Id, command.IdempotencyKey, requestHash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<ServiceDepositReceiptDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored ServiceDeposit receipt response is invalid.");
            }

            if (serviceOrder.Status is "CANCELLED" or "PICKED")
                throw new ServiceDepositException(
                    "service_order_not_payable", "A cancelled or picked-up ServiceOrder cannot receive a deposit receipt.", 409);
            var receivedTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_RECEIPT" &&
                                  payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var refundedTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_REFUND" &&
                                  payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var appliedTotal = await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      application.ServiceDepositId == deposit.Id)
                .SumAsync(application => (decimal?)application.AmountApplied, cancellationToken) ?? 0m;
            var forfeitedTotal = await db.ServiceDepositEvents.AsNoTracking()
                .Where(item => item.CompanyId == companyId &&
                               item.ServiceDepositId == deposit.Id &&
                               item.EventType == "FORFEITED")
                .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;

            var computedHeld = receivedTotal - refundedTotal - appliedTotal - forfeitedTotal;
            var totalDisposed = refundedTotal + appliedTotal + forfeitedTotal;
            if (computedHeld < 0m || computedHeld != deposit.AvailableHeld ||
                deposit.Status != DeriveDepositStatus(receivedTotal, deposit.TargetAmount, computedHeld, totalDisposed))
                throw new ServiceDepositException(
                    "deposit_projection_mismatch",
                    "The stored deposit status or held balance does not match settled receipts, applications, refunds and forfeitures. Reconciliation is required before receiving another receipt.",
                    409);
            if (deposit.Status == "CLOSED")
                throw new ServiceDepositException(
                    "service_deposit_closed", "A closed ServiceDeposit cannot receive another receipt.", 409);

            if (receivedTotal + amount > deposit.TargetAmount)
                throw new ServiceDepositException(
                    "deposit_target_exceeded",
                    "The receipt would exceed the ServiceDeposit target amount.",
                    422,
                    [new("allocations", "deposit_target_exceeded",
                        $"Remaining deposit target is {(deposit.TargetAmount - receivedTotal).ToString("0.00", CultureInfo.InvariantCulture)} EUR.")]);

            var methods = await (from method in db.PaymentMethods.AsNoTracking()
                                 join shopMethod in db.ShopPaymentMethods.AsNoTracking()
                                     on method.Id equals shopMethod.PaymentMethodId
                                 where method.IsActive && shopMethod.Enabled && shopMethod.ShopId == shopId
                                 select new { method.Id, method.Code }).ToListAsync(cancellationToken);
            var methodByCode = methods.ToDictionary(item => item.Code, item => item.Id, StringComparer.Ordinal);
            if (allocations.Any(allocation => !methodByCode.ContainsKey(allocation.PaymentMethodCode)))
                throw new ServiceDepositException(
                    "payment_method_not_enabled",
                    "One or more payment methods are not enabled for the active Shop.",
                    422);

            var payment = new PaymentTransactionRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                ServiceDepositId = deposit.Id,
                Kind = "DEPOSIT_RECEIPT",
                AmountApplied = amount,
                CurrencyCode = deposit.CurrencyCode,
                CashRoundingAdjustment = 0m,
                Status = "PENDING",
                CreatedAt = now
            };
            db.PaymentTransactions.Add(payment);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var allocation in allocations)
                db.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = payment.Id,
                    PaymentMethodId = methodByCode[allocation.PaymentMethodCode],
                    AmountApplied = allocation.AmountApplied,
                    AmountTendered = allocation.AmountTendered,
                    ChangeAmount = allocation.ChangeAmount,
                    ProviderReference = allocation.ProviderReference,
                    MetadataJson = "{}"
                });
            await db.SaveChangesAsync(cancellationToken);

            // CARD is recorded as SETTLED only after the external terminal has approved it.
            payment.Status = "SETTLED";
            payment.SettledAt = now;
            deposit.AvailableHeld = computedHeld + amount;

            deposit.Status = DeriveDepositStatus(
                receivedTotal + amount,
                deposit.TargetAmount,
                deposit.AvailableHeld,
                totalDisposed);

            db.ServiceDepositEvents.Add(new ServiceDepositEventRecord
            {
                CompanyId = companyId,
                ServiceDepositId = deposit.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "RECEIVED",
                Amount = amount,
                PaymentTransactionId = payment.Id,
                OccurredAt = now
            });
            await db.SaveChangesAsync(cancellationToken);

            var description = string.Format(
                CultureInfo.InvariantCulture,
                "Service deposit #{0} receipt of {1:0.00} EUR recorded. Available held balance: {2:0.00} EUR.",
                deposit.Id,
                amount,
                deposit.AvailableHeld);
            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId,
                serviceOrder.Id,
                shopId,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                "DEPOSIT_RECEIVED",
                description,
                now,
                new ServiceOrderHistorySourceReference(
                    ServiceOrderHistorySourceType.PaymentTransaction,
                    payment.Id)));
            await db.SaveChangesAsync(cancellationToken);

            var response = new ServiceDepositReceiptDto(
                payment.Id.ToString(CultureInfo.InvariantCulture),
                deposit.Id.ToString(CultureInfo.InvariantCulture),
                payment.Kind,
                payment.Status,
                payment.AmountApplied,
                payment.CurrencyCode,
                payment.CreatedAt,
                payment.SettledAt!.Value,
                deposit.AvailableHeld,
                deposit.Status,
                allocations.Select(allocation => new PaymentReceiptAllocationDto(
                    allocation.PaymentMethodCode,
                    allocation.AmountApplied,
                    allocation.AmountTendered,
                    allocation.ChangeAmount,
                    allocation.ProviderReference)).ToArray());

            await CompleteReceiptIdempotencyAsync(
                shopId,
                deposit.Id,
                command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions),
                now,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (ServiceDepositException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new ServiceDepositException(
                "service_deposit_conflict",
                "The ServiceDeposit or its financial ledger is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }



    public async Task<DepositForfeitureDto> ForfeitAsync(
        ForfeitServiceDepositCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var reason = command.Reason.Trim();
        var evidenceReference = command.EvidenceReference.Trim();
        var requestHash = CalculateRequestHash(new
        {
            command.ServiceOrderId,
            command.ServiceDepositId,
            command.Amount,
            reason,
            evidenceReference
        });

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';",
                cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await db.Companies.AsNoTracking().AnyAsync(
                    company => company.Id == companyId && company.IsActive, cancellationToken) ||
                !await db.Shops.AsNoTracking().AnyAsync(
                    shop => shop.Id == shopId && shop.CompanyId == companyId && shop.IsActive, cancellationToken))
                throw new ServiceDepositException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var serviceOrder = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (serviceOrder is null)
                throw new ServiceDepositException(
                    "service_order_not_found", "The ServiceOrder was not found in the active Shop.", 404);

            var deposit = await db.ServiceDeposits
                .FromSqlInterpolated($"""
                    SELECT * FROM service_deposit
                    WHERE id = {command.ServiceDepositId}
                      AND service_order_id = {serviceOrder.Id}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (deposit is null)
                throw new ServiceDepositException(
                    "service_deposit_not_found",
                    "The ServiceDeposit was not found in the active Shop and ServiceOrder.",
                    404);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var claim = await ClaimForfeitureIdempotencyAsync(
                shopId, deposit.Id, command.IdempotencyKey, requestHash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<DepositForfeitureDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored DepositForfeiture response is invalid.");
            }

            var receivedTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_RECEIPT" &&
                                  payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var refundedTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_REFUND" &&
                                  payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var appliedTotal = await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      application.ServiceDepositId == deposit.Id)
                .SumAsync(application => (decimal?)application.AmountApplied, cancellationToken) ?? 0m;
            var forfeitedTotal = await db.ServiceDepositEvents.AsNoTracking()
                .Where(item => item.CompanyId == companyId &&
                               item.ServiceDepositId == deposit.Id &&
                               item.EventType == "FORFEITED")
                .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;
            var computedHeld = receivedTotal - refundedTotal - appliedTotal - forfeitedTotal;
            var disposedTotal = refundedTotal + appliedTotal + forfeitedTotal;
            if (computedHeld < 0m || computedHeld != deposit.AvailableHeld ||
                deposit.Status != DeriveDepositStatus(receivedTotal, deposit.TargetAmount, computedHeld, disposedTotal))
                throw new ServiceDepositException(
                    "deposit_projection_mismatch",
                    "The stored deposit status or held balance does not match settled receipts, applications, refunds and forfeitures. Reconciliation is required before forfeiting a deposit.",
                    409);
            if (deposit.Status == "CLOSED")
                throw new ServiceDepositException(
                    "service_deposit_closed", "A closed ServiceDeposit cannot be forfeited.", 409);

            var pendingRefunds = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_REFUND" &&
                                  payment.Status == "PENDING")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var availableForForfeiture = computedHeld - pendingRefunds;
            if (availableForForfeiture < 0m)
                throw new ServiceDepositException(
                    "deposit_refund_reservation_mismatch",
                    "Pending deposit refunds exceed the held balance. Reconciliation is required.",
                    409);
            if (command.Amount > availableForForfeiture)
                throw new ServiceDepositException(
                    "forfeiture_exceeds_available_held",
                    "A forfeiture cannot exceed the available held balance after pending refund reservations.",
                    422,
                    [new("Amount", "insufficient_held_balance",
                        $"Available held balance is {availableForForfeiture.ToString("0.00", CultureInfo.InvariantCulture)} EUR.")]);

            deposit.AvailableHeld = computedHeld - command.Amount;
            deposit.Status = DeriveDepositStatus(
                receivedTotal,
                deposit.TargetAmount,
                deposit.AvailableHeld,
                disposedTotal + command.Amount);

            var forfeitureEvent = new ServiceDepositEventRecord
            {
                CompanyId = companyId,
                ServiceDepositId = deposit.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "FORFEITED",
                Amount = command.Amount,
                Reason = reason,
                TermsSnapshot = deposit.TermsSnapshot,
                EvidenceReference = evidenceReference,
                OccurredAt = now
            };
            db.ServiceDepositEvents.Add(forfeitureEvent);
            await db.SaveChangesAsync(cancellationToken);

            var description = string.Format(
                CultureInfo.InvariantCulture,
                "Service deposit #{0}: {1:0.00} EUR explicitly forfeited by manager. Reason: {2}",
                deposit.Id,
                command.Amount,
                reason);
            var serviceOrderEvent = new ServiceOrderEventRecord
            {
                CompanyId = companyId,
                ServiceOrderId = serviceOrder.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "DEPOSIT_FORFEITED",
                Description = description,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    serviceDepositId = deposit.Id,
                    serviceDepositEventId = forfeitureEvent.Id,
                    amount = command.Amount,
                    currencyCode = deposit.CurrencyCode,
                    reason,
                    termsSnapshot = deposit.TermsSnapshot,
                    evidenceReference,
                    availableHeld = deposit.AvailableHeld,
                    status = deposit.Status
                }, JsonOptions),
                OccurredAt = now
            };
            db.ServiceOrderEvents.Add(serviceOrderEvent);
            await db.SaveChangesAsync(cancellationToken);

            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId,
                serviceOrder.Id,
                shopId,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                "DEPOSIT_FORFEITED",
                description,
                now,
                new ServiceOrderHistorySourceReference(
                    ServiceOrderHistorySourceType.ServiceOrderEvent,
                    serviceOrderEvent.Id)));
            await db.SaveChangesAsync(cancellationToken);

            var response = new DepositForfeitureDto(
                forfeitureEvent.Id.ToString(CultureInfo.InvariantCulture),
                deposit.Id.ToString(CultureInfo.InvariantCulture),
                command.Amount,
                deposit.AvailableHeld,
                deposit.Status,
                reason,
                deposit.TermsSnapshot,
                evidenceReference,
                now,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot);
            await CompleteForfeitureIdempotencyAsync(
                shopId,
                deposit.Id,
                command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions),
                now,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (ServiceDepositException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new ServiceDepositException(
                "service_deposit_conflict",
                "The ServiceOrder or ServiceDeposit is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimForfeitureIdempotencyAsync(
        long shopId,
        long serviceDepositId,
        Guid key,
        string hash,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, 'SERVICE_DEPOSIT_FORFEITURE', 'ServiceDeposit', @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, now);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

        await using var existing = connection.CreateCommand();
        existing.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        existing.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id
              AND operation_code = 'SERVICE_DEPOSIT_FORFEITURE'
              AND resource_type = 'ServiceDeposit'
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The DepositForfeiture idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4)
            ? (DateTime?)null
            : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expires is DateTime expiry && expiry <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimForfeitureIdempotencyAsync(
                shopId, serviceDepositId, key, hash, now, cancellationToken);
        }

        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new ServiceDepositException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different DepositForfeiture request.",
                409);
        if (status is null || body is null)
            throw new ServiceDepositException(
                "idempotency_request_in_progress",
                "The DepositForfeiture request is still being processed. Retry with the same Idempotency-Key.",
                409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteForfeitureIdempotencyAsync(
        long shopId,
        long serviceDepositId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 201,
                response_body = @response_body,
                completed_at = @completed_at,
                expires_at = @expires_at
            WHERE shop_id = @shop_id
              AND operation_code = 'SERVICE_DEPOSIT_FORFEITURE'
              AND resource_type = 'ServiceDeposit'
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
              AND completed_at IS NULL
            """;
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The DepositForfeiture idempotency claim could not be completed.");
    }

    public async Task<DepositApplicationDto> ApplyAsync(
        ApplyServiceDepositCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var requestHash = CalculateRequestHash(new
        {
            command.ServiceOrderId,
            command.ServiceDepositId,
            command.ServiceOrderItemId,
            command.AmountApplied
        });

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';",
                cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await db.Companies.AsNoTracking().AnyAsync(
                    company => company.Id == companyId && company.IsActive, cancellationToken) ||
                !await db.Shops.AsNoTracking().AnyAsync(
                    shop => shop.Id == shopId && shop.CompanyId == companyId && shop.IsActive, cancellationToken))
                throw new ServiceDepositException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var serviceOrder = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (serviceOrder is null)
                throw new ServiceDepositException(
                    "service_order_not_found", "The ServiceOrder was not found in the active Shop.", 404);

            var deposit = await db.ServiceDeposits
                .FromSqlInterpolated($"""
                    SELECT * FROM service_deposit
                    WHERE id = {command.ServiceDepositId}
                      AND service_order_id = {serviceOrder.Id}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (deposit is null)
                throw new ServiceDepositException(
                    "service_deposit_not_found",
                    "The ServiceDeposit was not found in the active Shop and ServiceOrder.",
                    404);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var claim = await ClaimApplicationIdempotencyAsync(
                shopId, deposit.Id, command.IdempotencyKey, requestHash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<DepositApplicationDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored DepositApplication response is invalid.");
            }

            if (serviceOrder.Status is "CANCELLED" or "PICKED")
                throw new ServiceDepositException(
                    "service_order_not_payable",
                    "A cancelled or picked-up ServiceOrder cannot receive a deposit application.",
                    409);

            if (command.ServiceOrderItemId is long serviceOrderItemId &&
                !await db.ServiceOrderItems.AsNoTracking().AnyAsync(
                    item => item.Id == serviceOrderItemId &&
                            item.ServiceOrderId == serviceOrder.Id &&
                            item.CompanyId == companyId &&
                            item.RemovedAt == null,
                    cancellationToken))
                throw new ServiceDepositException(
                    "service_order_item_not_found",
                    "The ServiceOrderItem was not found in the target ServiceOrder.",
                    404);

            var settledPayments = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceOrderId == serviceOrder.Id &&
                                  payment.Kind == "PAYMENT" &&
                                  payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var appliedToOrder = await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      application.ServiceOrderId == serviceOrder.Id)
                .SumAsync(application => (decimal?)application.AmountApplied, cancellationToken) ?? 0m;
            var computedBalance = serviceOrder.Total - settledPayments - appliedToOrder;
            if (computedBalance < 0m || computedBalance != serviceOrder.BalanceDue)
                throw new ServiceDepositException(
                    "balance_projection_mismatch",
                    "The stored ServiceOrder balance does not match settled payments and deposit applications. Reconciliation is required before applying a deposit.",
                    409);
            if (command.AmountApplied > computedBalance)
                throw new ServiceDepositException(
                    "application_exceeds_order_balance",
                    "A deposit application cannot exceed the outstanding ServiceOrder balance.",
                    422,
                    [new("AmountApplied", "overpayment_not_allowed",
                        $"Outstanding balance is {computedBalance.ToString("0.00", CultureInfo.InvariantCulture)} EUR.")]);

            var receivedTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_RECEIPT" &&
                                  payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var refundedTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_REFUND" &&
                                  payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var appliedToDeposit = await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      application.ServiceDepositId == deposit.Id)
                .SumAsync(application => (decimal?)application.AmountApplied, cancellationToken) ?? 0m;
            var forfeitedTotal = await db.ServiceDepositEvents.AsNoTracking()
                .Where(item => item.CompanyId == companyId &&
                               item.ServiceDepositId == deposit.Id &&
                               item.EventType == "FORFEITED")
                .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;
            var computedHeld = receivedTotal - refundedTotal - appliedToDeposit - forfeitedTotal;
            var disposedTotal = refundedTotal + appliedToDeposit + forfeitedTotal;
            if (computedHeld < 0m || computedHeld != deposit.AvailableHeld ||
                deposit.Status != DeriveDepositStatus(receivedTotal, deposit.TargetAmount, computedHeld, disposedTotal))
                throw new ServiceDepositException(
                    "deposit_projection_mismatch",
                    "The stored deposit status or held balance does not match settled receipts, applications, refunds and forfeitures. Reconciliation is required before applying a deposit.",
                    409);
            if (deposit.Status == "CLOSED")
                throw new ServiceDepositException(
                    "service_deposit_closed", "A closed ServiceDeposit cannot be applied again.", 409);

            var pendingRefunds = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId == deposit.Id &&
                                  payment.Kind == "DEPOSIT_REFUND" &&
                                  payment.Status == "PENDING")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var availableForApplication = computedHeld - pendingRefunds;
            if (availableForApplication < 0m)
                throw new ServiceDepositException(
                    "deposit_refund_reservation_mismatch",
                    "Pending deposit refunds exceed the held balance. Reconciliation is required.",
                    409);
            if (command.AmountApplied > availableForApplication)
                throw new ServiceDepositException(
                    "application_exceeds_available_held",
                    "A deposit application cannot exceed the available held balance after pending refund reservations.",
                    422,
                    [new("AmountApplied", "insufficient_held_balance",
                        $"Available held balance is {availableForApplication.ToString("0.00", CultureInfo.InvariantCulture)} EUR.")]);

            var application = new DepositApplicationRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                ServiceDepositId = deposit.Id,
                ServiceOrderId = serviceOrder.Id,
                ServiceOrderItemId = command.ServiceOrderItemId,
                AmountApplied = command.AmountApplied,
                EmployeeId = actor.EmployeeId,
                AppliedAt = now
            };
            db.DepositApplications.Add(application);
            await db.SaveChangesAsync(cancellationToken);

            deposit.AvailableHeld = computedHeld - command.AmountApplied;
            serviceOrder.BalanceDue = computedBalance - command.AmountApplied;
            deposit.Status = DeriveDepositStatus(
                receivedTotal,
                deposit.TargetAmount,
                deposit.AvailableHeld,
                disposedTotal + command.AmountApplied);

            db.ServiceDepositEvents.Add(new ServiceDepositEventRecord
            {
                CompanyId = companyId,
                ServiceDepositId = deposit.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "APPLIED",
                Amount = command.AmountApplied,
                DepositApplicationId = application.Id,
                OccurredAt = now
            });
            await db.SaveChangesAsync(cancellationToken);

            if (serviceOrder.BalanceDue == 0m && serviceOrder.Status == "FIXED")
            {
                try
                {
                    var stockConsumption = await stockConsumer.ConsumeFixedServiceOrderReservationsAsync(
                        serviceOrder.Id,
                        companyId,
                        shopId,
                        actor.EmployeeId,
                        serviceOrder.DisplayNumber,
                        now,
                        cancellationToken);
                    if (stockConsumption.Lines.Count > 0)
                    {
                        var stockDescription = $"Consumed {stockConsumption.TotalQuantity} reserved Product unit(s) for ServiceOrder {serviceOrder.DisplayNumber} after full financial settlement.";
                        var stockEvent = new ServiceOrderEventRecord
                        {
                            CompanyId = companyId,
                            ServiceOrderId = serviceOrder.Id,
                            ShopId = shopId,
                            EmployeeId = actor.EmployeeId,
                            EventType = "SERVICE_ORDER_PARTS_CONSUMED_ON_SETTLEMENT",
                            Description = stockDescription,
                            PayloadJson = JsonSerializer.Serialize(new
                            {
                                serviceOrderId = serviceOrder.Id,
                                displayNumber = serviceOrder.DisplayNumber,
                                totalQuantity = stockConsumption.TotalQuantity,
                                lines = stockConsumption.Lines
                            }, JsonOptions),
                            OccurredAt = now
                        };
                        db.ServiceOrderEvents.Add(stockEvent);
                        await db.SaveChangesAsync(cancellationToken);
                        historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                            companyId, serviceOrder.Id, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                            "STOCK_CONSUMPTION", stockDescription, now,
                            new ServiceOrderHistorySourceReference(
                                ServiceOrderHistorySourceType.ServiceOrderEvent, stockEvent.Id)));
                    }
                }
                catch (StockSettlementException exception)
                {
                    throw new ServiceDepositException(
                        exception.Code,
                        exception.Message,
                        exception.StatusCode,
                        innerException: exception);
                }
            }

            var description = string.Format(
                CultureInfo.InvariantCulture,
                "Service deposit #{0} application of {1:0.00} EUR credited to ServiceOrder balance. Remaining balance: {2:0.00} EUR.",
                deposit.Id,
                command.AmountApplied,
                serviceOrder.BalanceDue);
            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId,
                serviceOrder.Id,
                shopId,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                "DEPOSIT_APPLIED",
                description,
                now,
                new ServiceOrderHistorySourceReference(
                    ServiceOrderHistorySourceType.DepositApplication,
                    application.Id)));
            await db.SaveChangesAsync(cancellationToken);

            var response = new DepositApplicationDto(
                application.Id.ToString(CultureInfo.InvariantCulture),
                deposit.Id.ToString(CultureInfo.InvariantCulture),
                serviceOrder.Id.ToString(CultureInfo.InvariantCulture),
                application.ServiceOrderItemId?.ToString(CultureInfo.InvariantCulture),
                application.AmountApplied,
                deposit.AvailableHeld,
                deposit.Status,
                serviceOrder.BalanceDue,
                now,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot);
            await CompleteApplicationIdempotencyAsync(
                shopId,
                deposit.Id,
                command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions),
                now,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (ServiceDepositException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new ServiceDepositException(
                "service_deposit_conflict",
                "The ServiceOrder or ServiceDeposit is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimApplicationIdempotencyAsync(
        long shopId,
        long serviceDepositId,
        Guid key,
        string hash,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, 'SERVICE_DEPOSIT_APPLICATION', 'ServiceDeposit', @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, now);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

        await using var existing = connection.CreateCommand();
        existing.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        existing.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id
              AND operation_code = 'SERVICE_DEPOSIT_APPLICATION'
              AND resource_type = 'ServiceDeposit'
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The DepositApplication idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4)
            ? (DateTime?)null
            : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expires is DateTime expiry && expiry <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimApplicationIdempotencyAsync(
                shopId, serviceDepositId, key, hash, now, cancellationToken);
        }

        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new ServiceDepositException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different DepositApplication request.",
                409);
        if (status is null || body is null)
            throw new ServiceDepositException(
                "idempotency_request_in_progress",
                "The DepositApplication request is still being processed. Retry with the same Idempotency-Key.",
                409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteApplicationIdempotencyAsync(
        long shopId,
        long serviceDepositId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 201,
                response_body = @response_body,
                completed_at = @completed_at,
                expires_at = @expires_at
            WHERE shop_id = @shop_id
              AND operation_code = 'SERVICE_DEPOSIT_APPLICATION'
              AND resource_type = 'ServiceDeposit'
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
              AND completed_at IS NULL
            """;
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The DepositApplication idempotency claim could not be completed.");
    }

    private async Task<IdempotencyClaim> ClaimReceiptIdempotencyAsync(
        long shopId,
        long serviceDepositId,
        Guid key,
        string hash,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, 'SERVICE_DEPOSIT_RECEIPT', 'ServiceDeposit', @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, now);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

        await using var existing = connection.CreateCommand();
        existing.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        existing.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id
              AND operation_code = 'SERVICE_DEPOSIT_RECEIPT'
              AND resource_type = 'ServiceDeposit'
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The ServiceDeposit receipt idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4)
            ? (DateTime?)null
            : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expires is DateTime expiry && expiry <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimReceiptIdempotencyAsync(
                shopId, serviceDepositId, key, hash, now, cancellationToken);
        }

        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new ServiceDepositException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different ServiceDeposit receipt request.",
                409);
        if (status is null || body is null)
            throw new ServiceDepositException(
                "idempotency_request_in_progress",
                "The ServiceDeposit receipt request is still being processed. Retry with the same Idempotency-Key.",
                409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteReceiptIdempotencyAsync(
        long shopId,
        long serviceDepositId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 200,
                response_body = @response_body,
                completed_at = @completed_at,
                expires_at = @expires_at
            WHERE shop_id = @shop_id
              AND operation_code = 'SERVICE_DEPOSIT_RECEIPT'
              AND resource_type = 'ServiceDeposit'
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
              AND completed_at IS NULL
            """;
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceDepositId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The ServiceDeposit receipt idempotency claim could not be completed.");
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        long serviceOrderId,
        Guid key,
        string hash,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, now);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

        await using var existing = connection.CreateCommand();
        existing.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        existing.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(existing, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(existing, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The ServiceDeposit idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4)
            ? (DateTime?)null
            : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expires is DateTime expiry && expiry <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, serviceOrderId, key, hash, now, cancellationToken);
        }

        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new ServiceDepositException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different ServiceDeposit request.",
                409);
        if (status is null || body is null)
            throw new ServiceDepositException(
                "idempotency_request_in_progress",
                "The ServiceDeposit request is still being processed. Retry with the same Idempotency-Key.",
                409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        long serviceOrderId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 201, response_body = @response_body,
                completed_at = @completed_at, expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key AND completed_at IS NULL
            """;
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The ServiceDeposit idempotency claim could not be completed.");
    }

    private static string DeriveDepositStatus(
        decimal settledReceipts,
        decimal targetAmount,
        decimal availableHeld,
        decimal disposedTotal)
    {
        if (settledReceipts == 0m)
            return "OPEN";
        if (availableHeld == 0m)
            return "CLOSED";
        if (disposedTotal > 0m)
            return "PARTIALLY_DISPOSED";
        return settledReceipts < targetAmount ? "PARTIALLY_FUNDED" : "HELD";
    }

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
