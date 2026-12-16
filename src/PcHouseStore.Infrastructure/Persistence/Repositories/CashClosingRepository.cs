using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Finance.CashClosing;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class CashClosingRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : ICashClosingRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<DailyClosingDto?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var shop = await GetActiveShopAsync(cancellationToken);
        var businessDate = GetBusinessDate(now, shop.TimeZone);
        var closing = await db.DailyClosings.AsNoTracking()
            .SingleOrDefaultAsync(item =>
                item.CompanyId == shopSession.CompanyId &&
                item.ShopId == shopSession.ShopId &&
                item.BusinessDate == businessDate,
                cancellationToken);
        closing ??= await db.DailyClosings.AsNoTracking()
            .Where(item => item.CompanyId == shopSession.CompanyId &&
                           item.ShopId == shopSession.ShopId &&
                           item.BusinessDate < businessDate)
            .OrderByDescending(item => item.BusinessDate)
            .FirstOrDefaultAsync(cancellationToken);
        return closing is null ? null : await ToDtoAsync(closing, cancellationToken);
    }

    public async Task<DailyClosingDto> OpenAsync(
        OpenDailyClosingCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTransactionTimeoutsAsync(cancellationToken);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var shop = await GetActiveShopAsync(cancellationToken);
            var businessDate = GetBusinessDate(now, shop.TimeZone);
            var hash = CalculateRequestHash(new { command.OpeningFloat, businessDate });
            var claim = await ClaimIdempotencyAsync(
                shopSession.ShopId, "DAILY_CASH_OPEN", "Shop", shopSession.ShopId,
                command.IdempotencyKey, hash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<DailyClosingDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored daily cash opening response is invalid.");
            }

            var existing = await db.DailyClosings
                .FromSqlInterpolated($"""
                    SELECT * FROM daily_closing
                    WHERE shop_id = {shopSession.ShopId}
                      AND company_id = {shopSession.CompanyId}
                      AND business_date = {businessDate}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (existing is not null)
                throw new CashClosingException(
                    "daily_closing_already_exists",
                    existing.Status == "OPEN"
                        ? "The Shop already has an OPEN cash drawer for this business date."
                        : "The cash drawer for this business date is already CLOSED and cannot be reopened.",
                    409);

            var previousOpen = await db.DailyClosings.AsNoTracking().AnyAsync(item =>
                item.CompanyId == shopSession.CompanyId &&
                item.ShopId == shopSession.ShopId &&
                item.Status == "OPEN" &&
                item.BusinessDate < businessDate,
                cancellationToken);
            if (previousOpen)
                throw new CashClosingException(
                    "previous_business_day_still_open",
                    "The previous business day's cash drawer must be closed before opening a new business date.",
                    409);

            var closing = new DailyClosingRecord
            {
                CompanyId = shopSession.CompanyId,
                ShopId = shopSession.ShopId,
                BusinessDate = businessDate,
                CurrencyCode = "EUR",
                Status = "OPEN",
                OpeningFloat = command.OpeningFloat,
                OpenedByEmployeeId = actor.EmployeeId,
                OpenedAt = now
            };
            db.DailyClosings.Add(closing);
            await db.SaveChangesAsync(cancellationToken);

            var response = await ToDtoAsync(closing, cancellationToken);
            await CompleteIdempotencyAsync(
                shopSession.ShopId, "DAILY_CASH_OPEN", "Shop", shopSession.ShopId,
                command.IdempotencyKey, JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (CashClosingException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014" or "23505")
        {
            db.ChangeTracker.Clear();
            throw new CashClosingException(
                "daily_closing_conflict",
                "The Shop cash drawer is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<CashMovementDto> RecordMovementAsync(
        RecordCashMovementCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTransactionTimeoutsAsync(cancellationToken);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var shop = await GetActiveShopAsync(cancellationToken);
            var businessDate = GetBusinessDate(now, shop.TimeZone);
            var closing = await LockCurrentClosingAsync(businessDate, cancellationToken);
            var movementType = command.MovementType.Trim().ToUpperInvariant();
            var reason = command.Reason.Trim();
            var hash = CalculateRequestHash(new { closing.Id, movementType, command.Amount, reason });
            var claim = await ClaimIdempotencyAsync(
                shopSession.ShopId, "CASH_MOVEMENT", "DailyClosing", closing.Id,
                command.IdempotencyKey, hash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<CashMovementDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored cash movement response is invalid.");
            }
            if (closing.BusinessDate != businessDate)
                throw new CashClosingException(
                    "previous_business_day_still_open",
                    "Close the previous business date before recording cash movements for today.",
                    409);
            if (closing.Status != "OPEN")
                throw new CashClosingException(
                    "daily_closing_already_closed",
                    "The Shop cash drawer is already CLOSED for this business date.",
                    409);

            var expectedBeforeMovement = await CalculateExpectedCashAsync(closing, shop.TimeZone, cancellationToken);
            if (movementType is "CASH_OUT" or "SAFE_DROP" && command.Amount > expectedBeforeMovement)
                throw new CashClosingException(
                    "cash_movement_exceeds_drawer",
                    $"The movement exceeds the current expected drawer cash of {expectedBeforeMovement.ToString("0.00", CultureInfo.InvariantCulture)} EUR.",
                    422);

            var movement = new CashMovementRecord
            {
                CompanyId = shopSession.CompanyId,
                ShopId = shopSession.ShopId,
                DailyClosingId = closing.Id,
                EmployeeId = actor.EmployeeId,
                MovementType = movementType,
                Amount = command.Amount,
                Reason = reason,
                OccurredAt = now
            };
            db.CashMovements.Add(movement);
            await db.SaveChangesAsync(cancellationToken);

            var response = new CashMovementDto(
                movement.Id.ToString(CultureInfo.InvariantCulture),
                closing.Id.ToString(CultureInfo.InvariantCulture),
                movement.MovementType,
                movement.Amount,
                movement.Reason,
                movement.OccurredAt,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot);
            await CompleteIdempotencyAsync(
                shopSession.ShopId, "CASH_MOVEMENT", "DailyClosing", closing.Id,
                command.IdempotencyKey, JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (CashClosingException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new CashClosingException(
                "cash_movement_conflict",
                "The cash drawer is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<DailyClosingDto> CloseAsync(
        CloseDailyClosingCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTransactionTimeoutsAsync(cancellationToken);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var shop = await GetActiveShopAsync(cancellationToken);
            var businessDate = GetBusinessDate(now, shop.TimeZone);
            var closing = await LockCurrentClosingAsync(businessDate, cancellationToken, allowPreviousOpen: true);
            var counts = command.Denominations!.OrderByDescending(item => item.Denomination).ToArray();
            var varianceReason = string.IsNullOrWhiteSpace(command.VarianceReason) ? null : command.VarianceReason.Trim();
            var hash = CalculateRequestHash(new
            {
                closing.Id,
                denominations = counts,
                varianceReason
            });
            var claim = await ClaimIdempotencyAsync(
                shopSession.ShopId, "DAILY_CASH_CLOSE", "DailyClosing", closing.Id,
                command.IdempotencyKey, hash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<DailyClosingDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored daily cash closing response is invalid.");
            }
            if (closing.Status != "OPEN")
                throw new CashClosingException(
                    "daily_closing_already_closed",
                    "The Shop cash drawer is already CLOSED for this business date.",
                    409);

            var expectedCash = await CalculateExpectedCashAsync(closing, shop.TimeZone, cancellationToken);
            decimal countedCash = 0m;
            foreach (var item in counts)
                countedCash = checked(countedCash + item.Denomination * item.Quantity);
            var variance = countedCash - expectedCash;
            if (variance != 0m && string.IsNullOrWhiteSpace(varianceReason))
                throw new CashClosingException(
                    "variance_reason_required",
                    "A reason is required when counted cash differs from expected cash.",
                    422,
                    [new("VarianceReason", "required", "Explain the cash variance before closing.")]);

            foreach (var item in counts)
                db.DailyClosingCashCounts.Add(new DailyClosingCashCountRecord
                {
                    CompanyId = shopSession.CompanyId,
                    ShopId = shopSession.ShopId,
                    DailyClosingId = closing.Id,
                    Denomination = item.Denomination,
                    Quantity = item.Quantity,
                    Subtotal = item.Denomination * item.Quantity
                });
            // Count rows are accepted only while the closing is OPEN by a database trigger.
            // Persist them before the one-way OPEN -> CLOSED transition in the same transaction.
            await db.SaveChangesAsync(cancellationToken);

            closing.Status = "CLOSED";
            closing.ExpectedCash = expectedCash;
            closing.CountedCash = countedCash;
            closing.CashVariance = variance;
            closing.VarianceReason = varianceReason;
            closing.ClosedByEmployeeId = actor.EmployeeId;
            closing.ClosedAt = now;
            await db.SaveChangesAsync(cancellationToken);

            var response = await ToDtoAsync(closing, cancellationToken);
            await CompleteIdempotencyAsync(
                shopSession.ShopId, "DAILY_CASH_CLOSE", "DailyClosing", closing.Id,
                command.IdempotencyKey, JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (CashClosingException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (OverflowException exception)
        {
            db.ChangeTracker.Clear();
            throw new CashClosingException(
                "cash_count_out_of_range",
                "The counted cash total is outside the supported range.",
                422,
                innerException: exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new CashClosingException(
                "daily_closing_conflict",
                "The cash drawer is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<DailyClosingCorrectionDto> CreateCorrectionAsync(
        CreateDailyClosingCorrectionCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTransactionTimeoutsAsync(cancellationToken);
            await GetActiveShopAsync(cancellationToken);
            var closing = await db.DailyClosings
                .FromSqlInterpolated($"""
                    SELECT * FROM daily_closing
                    WHERE id = {command.DailyClosingId}
                      AND shop_id = {shopSession.ShopId}
                      AND company_id = {shopSession.CompanyId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (closing is null)
                throw new CashClosingException(
                    "daily_closing_not_found",
                    "The daily closing was not found in the active Shop.",
                    404);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var reason = command.Reason.Trim();
            var hash = CalculateRequestHash(new { closing.Id, command.SignedAmount, reason });
            var claim = await ClaimIdempotencyAsync(
                shopSession.ShopId, "DAILY_CASH_CORRECTION", "DailyClosing", closing.Id,
                command.IdempotencyKey, hash, now, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<DailyClosingCorrectionDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored daily cash correction response is invalid.");
            }
            if (closing.Status != "CLOSED")
                throw new CashClosingException(
                    "daily_closing_not_closed",
                    "A correction can only reference a CLOSED daily cash snapshot.",
                    409);

            var correction = new DailyClosingCorrectionRecord
            {
                CompanyId = shopSession.CompanyId,
                ShopId = shopSession.ShopId,
                DailyClosingId = closing.Id,
                EmployeeId = actor.EmployeeId,
                SignedAmount = command.SignedAmount,
                Reason = reason,
                CreatedAt = now
            };
            db.DailyClosingCorrections.Add(correction);
            await db.SaveChangesAsync(cancellationToken);

            var response = new DailyClosingCorrectionDto(
                correction.Id.ToString(CultureInfo.InvariantCulture),
                closing.Id.ToString(CultureInfo.InvariantCulture),
                correction.SignedAmount,
                correction.Reason,
                correction.CreatedAt,
                actor.EmployeeId);
            await CompleteIdempotencyAsync(
                shopSession.ShopId, "DAILY_CASH_CORRECTION", "DailyClosing", closing.Id,
                command.IdempotencyKey, JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (CashClosingException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new CashClosingException(
                "daily_closing_conflict",
                "The daily closing is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<DailyClosingRecord> LockCurrentClosingAsync(
        DateOnly businessDate,
        CancellationToken cancellationToken,
        bool allowPreviousOpen = false)
    {
        IQueryable<DailyClosingRecord> query = allowPreviousOpen
            ? db.DailyClosings.FromSqlInterpolated($"""
                SELECT * FROM daily_closing
                WHERE shop_id = {shopSession.ShopId}
                  AND company_id = {shopSession.CompanyId}
                  AND business_date <= {businessDate}
                  AND (business_date = {businessDate} OR status = 'OPEN')
                ORDER BY business_date DESC
                LIMIT 1
                FOR UPDATE
                """)
            : db.DailyClosings.FromSqlInterpolated($"""
                SELECT * FROM daily_closing
                WHERE shop_id = {shopSession.ShopId}
                  AND company_id = {shopSession.CompanyId}
                  AND business_date = {businessDate}
                FOR UPDATE
                """);

        var closing = await query.SingleOrDefaultAsync(cancellationToken);
        if (closing is null)
        {
            var previousOpen = await db.DailyClosings.AsNoTracking().AnyAsync(item =>
                item.CompanyId == shopSession.CompanyId &&
                item.ShopId == shopSession.ShopId &&
                item.Status == "OPEN" &&
                item.BusinessDate < businessDate,
                cancellationToken);
            throw new CashClosingException(
                previousOpen ? "previous_business_day_still_open" : "daily_closing_not_open",
                previousOpen
                    ? "The previous business date must be closed before recording today's cash movements."
                    : "Open the Shop cash drawer before recording movements or closing it.",
                409);
        }
        return closing;
    }

    private async Task<ShopRecord> GetActiveShopAsync(CancellationToken cancellationToken)
    {
        var shop = await db.Shops.AsNoTracking().SingleOrDefaultAsync(item =>
            item.Id == shopSession.ShopId &&
            item.CompanyId == shopSession.CompanyId &&
            item.IsActive,
            cancellationToken);
        if (shop is null || !await db.Companies.AsNoTracking().AnyAsync(
                company => company.Id == shopSession.CompanyId && company.IsActive, cancellationToken))
            throw new CashClosingException("shop_session_required", "The active ShopSession is no longer valid.", 401);
        return shop;
    }

    private static DateOnly GetBusinessDate(DateTime utcNow, string timeZoneId)
    {
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new CashClosingException("shop_timezone_invalid", "The Shop time zone is not configured correctly.", 409, innerException: exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new CashClosingException("shop_timezone_invalid", "The Shop time zone is not configured correctly.", 409, innerException: exception);
        }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone));
    }

    private async Task<decimal> CalculateExpectedCashAsync(
        DailyClosingRecord closing,
        string timeZoneId,
        CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var localStart = closing.BusinessDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var localEnd = closing.BusinessDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, zone);
        var utcEnd = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone);

        var allocations = await (
            from payment in db.PaymentTransactions.AsNoTracking()
            join allocation in db.PaymentAllocations.AsNoTracking()
                on payment.Id equals allocation.PaymentTransactionId
            join method in db.PaymentMethods.AsNoTracking()
                on allocation.PaymentMethodId equals method.Id
            where payment.CompanyId == closing.CompanyId &&
                  payment.ShopId == closing.ShopId &&
                  payment.Status == "SETTLED" &&
                  payment.SettledAt >= utcStart &&
                  payment.SettledAt < utcEnd &&
                  method.Code == "CASH" &&
                  (payment.Kind == "PAYMENT" ||
                   payment.Kind == "DEPOSIT_RECEIPT" ||
                   payment.Kind == "REFUND" ||
                   payment.Kind == "DEPOSIT_REFUND")
            select new
            {
                payment.Kind,
                allocation.AmountTendered,
                allocation.ChangeAmount,
                allocation.CashPaidOut
            }).ToListAsync(cancellationToken);

        var incoming = allocations
            .Where(item => item.Kind is "PAYMENT" or "DEPOSIT_RECEIPT")
            .Sum(item => (item.AmountTendered ?? 0m) - (item.ChangeAmount ?? 0m));
        var refunds = allocations
            .Where(item => item.Kind is "REFUND" or "DEPOSIT_REFUND")
            .Sum(item => item.CashPaidOut ?? 0m);
        var movements = await db.CashMovements.AsNoTracking()
            .Where(item => item.CompanyId == closing.CompanyId &&
                           item.ShopId == closing.ShopId &&
                           item.DailyClosingId == closing.Id)
            .GroupBy(item => item.MovementType)
            .Select(group => new { Type = group.Key, Total = group.Sum(item => item.Amount) })
            .ToListAsync(cancellationToken);
        var cashIn = movements.Where(item => item.Type == "CASH_IN").Sum(item => item.Total);
        var cashOut = movements.Where(item => item.Type is "CASH_OUT" or "SAFE_DROP").Sum(item => item.Total);
        var expected = closing.OpeningFloat + incoming + cashIn - cashOut - refunds;
        if (expected < 0m)
            throw new CashClosingException(
                "expected_cash_negative",
                "The ledger-derived expected drawer cash is negative. Reconciliation is required before continuing.",
                409);
        return expected;
    }

    private async Task<DailyClosingDto> ToDtoAsync(DailyClosingRecord closing, CancellationToken cancellationToken)
    {
        var counts = await db.DailyClosingCashCounts.AsNoTracking()
            .Where(item => item.DailyClosingId == closing.Id)
            .OrderByDescending(item => item.Denomination)
            .Select(item => new CashCountDenominationDto(item.Denomination, item.Quantity, item.Subtotal))
            .ToArrayAsync(cancellationToken);
        var correctionRecords = await db.DailyClosingCorrections.AsNoTracking()
            .Where(item => item.DailyClosingId == closing.Id)
            .OrderBy(item => item.CreatedAt)
            .ThenBy(item => item.Id)
            .ToArrayAsync(cancellationToken);
        var corrections = correctionRecords.Select(item => new DailyClosingCorrectionDto(
            item.Id.ToString(CultureInfo.InvariantCulture),
            closing.Id.ToString(CultureInfo.InvariantCulture),
            item.SignedAmount,
            item.Reason,
            item.CreatedAt,
            item.EmployeeId)).ToArray();

        var shop = await GetActiveShopAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(shop.TimeZone);
        var localStart = closing.BusinessDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var localEnd = closing.BusinessDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, zone);
        var utcEnd = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone);
        var electronicAllocations = await (
            from payment in db.PaymentTransactions.AsNoTracking()
            join allocation in db.PaymentAllocations.AsNoTracking()
                on payment.Id equals allocation.PaymentTransactionId
            join method in db.PaymentMethods.AsNoTracking()
                on allocation.PaymentMethodId equals method.Id
            where payment.CompanyId == closing.CompanyId &&
                  payment.ShopId == closing.ShopId &&
                  payment.Status == "SETTLED" &&
                  payment.SettledAt >= utcStart &&
                  payment.SettledAt < utcEnd &&
                  !method.AffectsDrawer &&
                  (payment.Kind == "PAYMENT" ||
                   payment.Kind == "DEPOSIT_RECEIPT" ||
                   payment.Kind == "REFUND" ||
                   payment.Kind == "DEPOSIT_REFUND")
            select new
            {
                PaymentTransactionId = payment.Id,
                payment.Kind,
                method.Code,
                method.DisplayName,
                method.Family,
                allocation.AmountApplied
            }).ToListAsync(cancellationToken);
        var electronicTenderSummary = electronicAllocations
            .GroupBy(item => new { item.Code, item.DisplayName, item.Family })
            .Select(group =>
            {
                var receipts = group
                    .Where(item => item.Kind is "PAYMENT" or "DEPOSIT_RECEIPT")
                    .ToArray();
                var refunds = group
                    .Where(item => item.Kind is "REFUND" or "DEPOSIT_REFUND")
                    .ToArray();
                var received = receipts.Sum(item => item.AmountApplied);
                var refunded = refunds.Sum(item => item.AmountApplied);
                return new ElectronicTenderSummaryDto(
                    group.Key.Code,
                    group.Key.DisplayName,
                    group.Key.Family,
                    received,
                    refunded,
                    received - refunded,
                    receipts.Select(item => item.PaymentTransactionId).Distinct().Count(),
                    refunds.Select(item => item.PaymentTransactionId).Distinct().Count());
            })
            .OrderBy(item => item.PaymentMethodCode, StringComparer.Ordinal)
            .ToArray();

        return new DailyClosingDto(
            closing.Id.ToString(CultureInfo.InvariantCulture),
            closing.BusinessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            closing.Status,
            closing.OpeningFloat,
            closing.ExpectedCash,
            closing.CountedCash,
            closing.CashVariance,
            closing.VarianceReason,
            closing.OpenedAt,
            closing.OpenedByEmployeeId,
            closing.ClosedAt,
            closing.ClosedByEmployeeId,
            counts,
            corrections)
        {
            ElectronicTenderSummary = electronicTenderSummary
        };
    }

    private async Task SetTransactionTimeoutsAsync(CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlRawAsync(
            "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';",
            cancellationToken);

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        string operationCode,
        string resourceType,
        long resourceId,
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
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, resourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, resourceId);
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
              AND operation_code = @operation_code
              AND resource_type = @resource_type
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(existing, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(existing, "resource_type", NpgsqlDbType.Varchar, resourceType);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, resourceId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The cash closing idempotency claim could not be acquired or loaded.");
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
            return await ClaimIdempotencyAsync(
                shopId, operationCode, resourceType, resourceId, key, hash, now, cancellationToken);
        }
        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new CashClosingException("idempotency_key_reused", "This Idempotency-Key was already used for a different cash operation.", 409);
        if (status is null || body is null)
            throw new CashClosingException("idempotency_request_in_progress", "The cash operation is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        string operationCode,
        string resourceType,
        long resourceId,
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
              AND operation_code = @operation_code
              AND resource_type = @resource_type
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
              AND completed_at IS NULL
            """;
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, resourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, resourceId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The cash closing idempotency claim could not be completed.");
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
