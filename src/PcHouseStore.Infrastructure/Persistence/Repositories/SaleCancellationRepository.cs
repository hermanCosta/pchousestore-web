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
using PcHouseStore.Application.Sales.Cancellation;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class SaleCancellationRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    ISaleCancellationStockConsumer stockConsumer,
    TimeProvider timeProvider) : ISaleCancellationRepository
{
    private const string OperationCode = "SALE_CANCELLATION";
    private const string ResourceType = "Sale";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SaleCancellationDto> CancelAsync(
        CancelSaleCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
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
                throw new SaleCancellationException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var sale = await db.Sales
                .FromSqlInterpolated($"""
                    SELECT * FROM sale
                    WHERE id = {command.SaleId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (sale is null)
                throw new SaleCancellationException(
                    "sale_not_found", "The Sale was not found in the active Shop.", 404);

            var reason = command.Reason!.Trim();
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var requestHash = CalculateRequestHash(new { command.SaleId, reason });
            var claim = await ClaimIdempotencyAsync(
                shopId, sale.Id, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<SaleCancellationDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored Sale cancellation response is invalid.");
            }

            if (sale.Status != "OPEN")
                throw new SaleCancellationException(
                    "sale_not_cancellable", "Only an OPEN Sale can be cancelled.", 409);

            var settledPayments = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId && payment.SaleId == sale.Id &&
                                  payment.Kind == "PAYMENT" && payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            if (settledPayments > 0m)
                throw new SaleCancellationException(
                    "sale_refund_required",
                    "A Sale with settled payments cannot be cancelled. Complete the separately authorized refund workflow first.",
                    409);

            var pendingPayments = await db.PaymentTransactions.AsNoTracking()
                .AnyAsync(payment => payment.CompanyId == companyId && payment.SaleId == sale.Id &&
                                     payment.Kind == "PAYMENT" && payment.Status == "PENDING",
                    cancellationToken);
            if (pendingPayments)
                throw new SaleCancellationException(
                    "sale_payment_pending",
                    "A pending payment must be reconciled before the Sale can be cancelled.",
                    409);

            var consumedStockExists = await db.InventoryReservationLines.AsNoTracking()
                .AnyAsync(line => line.SaleId == sale.Id && line.CompanyId == companyId &&
                                  line.ShopId == shopId && line.QuantityConsumed > 0,
                    cancellationToken) ||
                await db.InventoryMovements.AsNoTracking()
                    .AnyAsync(movement => movement.SaleId == sale.Id &&
                                          movement.CompanyId == companyId &&
                                          movement.ShopId == shopId &&
                                          movement.MovementKind == "SALE_CONSUMPTION",
                        cancellationToken);
            if (consumedStockExists)
                throw new SaleCancellationException(
                    "sale_stock_already_consumed",
                    "Sale stock has already been consumed. A separate return workflow is required before cancellation.",
                    409);

            var releasedQuantity = await stockConsumer.ReleaseActiveSaleReservationsAsync(
                sale.Id, companyId, shopId, cancellationToken);

            sale.Status = "CANCELLED";
            sale.CancelledAt = now;
            sale.CancelledByEmployeeId = actor.EmployeeId;
            sale.UpdatedAt = now;
            db.SaleEvents.Add(new SaleEventRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                SaleId = sale.Id,
                EmployeeId = actor.EmployeeId,
                EventType = "SALE_CANCELLED",
                OccurredAt = now,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    cancelledAtUtc = now,
                    reason,
                    releasedReservationQuantity = releasedQuantity,
                    employeeNameSnapshot = actor.EmployeeNameSnapshot
                }, JsonOptions)
            });
            await db.SaveChangesAsync(cancellationToken);

            var response = new SaleCancellationDto(
                sale.Id.ToString(CultureInfo.InvariantCulture),
                sale.Status,
                now,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                reason,
                releasedQuantity);
            await CompleteIdempotencyAsync(
                shopId, sale.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (SaleCancellationException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (StockSettlementException exception)
        {
            db.ChangeTracker.Clear();
            throw new SaleCancellationException(
                exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new SaleCancellationException(
                "sale_cancellation_conflict",
                "The Sale or its stock reservations are being changed by another request. Retry with the same Idempotency-Key.",
                409, innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        long saleId,
        Guid key,
        string hash,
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
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, saleId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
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
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, saleId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The Sale cancellation idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4)
            ? (DateTime?)null
            : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expires is DateTime expiry && expiry <= timeProvider.GetUtcNow().UtcDateTime)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, saleId, key, hash, cancellationToken);
        }

        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new SaleCancellationException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different Sale cancellation request.",
                409);
        if (status is null || body is null)
            throw new SaleCancellationException(
                "idempotency_request_in_progress",
                "The Sale cancellation request is still being processed. Retry with the same Idempotency-Key.",
                409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        long saleId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        await using (command)
        {
            command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = """
                UPDATE idempotency_record
                SET response_status = 200, response_body = @response_body,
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
            AddParameter(command, "resource_id", NpgsqlDbType.Bigint, saleId);
            AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("The Sale cancellation idempotency claim could not be completed.");
        }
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
