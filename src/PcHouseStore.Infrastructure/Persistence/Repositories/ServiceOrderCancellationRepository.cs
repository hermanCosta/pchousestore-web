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
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Cancellation;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderCancellationRepository(
    PcHouseStoreDbContext db,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IServiceOrderCancellationRepository
{
    private const string OperationCode = "SERVICE_ORDER_CANCELLATION";
    private const string ResourceType = "ServiceOrder";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceOrderCancellationResult> CancelAsync(
        CancelServiceOrderCommand command,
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
            var scopeValid =
                await db.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                await db.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (!scopeValid)
                throw new ServiceOrderCancellationException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var order = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (order is null)
                throw new ServiceOrderCancellationException(
                    "service_order_not_found", "The ServiceOrder was not found in the active Shop.", 404);

            var requestHash = Convert.ToHexStringLower(SHA256.HashData(
                Encoding.UTF8.GetBytes(command.ServiceOrderId.ToString(CultureInfo.InvariantCulture))));
            var claim = await ClaimIdempotencyAsync(
                shopId, order.Id, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                var replayed = JsonSerializer.Deserialize<ServiceOrderCancelledDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored cancellation response is invalid.");
                return new ServiceOrderCancellationResult(200, replayed);
            }

            if (order.Status is not ("CREATED" or "IN_PROGRESS" or "AWAITING_PARTS"))
                throw new ServiceOrderCancellationException(
                    "service_order_not_cancellable",
                    "Only ServiceOrders in CREATED, IN_PROGRESS or AWAITING_PARTS can be cancelled.", 409);

            var reservationLines = await db.InventoryReservationLines
                .FromSqlInterpolated($"""
                    SELECT * FROM inventory_reservation_line
                    WHERE service_order_id = {order.Id}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    ORDER BY id
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);

            var releasedQuantity = 0;
            foreach (var line in reservationLines)
            {
                var activeQuantity = line.QuantityReserved - line.QuantityConsumed +
                                     line.QuantityReversed - line.QuantityReleased;
                if (activeQuantity <= 0) continue;
                line.QuantityReleased = checked(line.QuantityReleased + activeQuantity);
                releasedQuantity = checked(releasedQuantity + activeQuantity);
            }

            var nowTicks = timeProvider.GetUtcNow().UtcDateTime;
            var now = new DateTime(nowTicks.Ticks - nowTicks.Ticks % 10, DateTimeKind.Utc);
            var previousStatus = order.Status;
            order.Status = "CANCELLED";

            var description = releasedQuantity == 0
                ? $"Service order #{order.DisplayNumber} cancelled by {actor.EmployeeNameSnapshot}."
                : $"Service order #{order.DisplayNumber} cancelled by {actor.EmployeeNameSnapshot}; {releasedQuantity} active reserved unit(s) released.";
            var orderEvent = new ServiceOrderEventRecord
            {
                CompanyId = companyId,
                ServiceOrderId = order.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "SERVICE_ORDER_CANCELLED",
                FromStatus = previousStatus,
                ToStatus = "CANCELLED",
                Description = description,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    serviceOrderId = order.Id,
                    fromStatus = previousStatus,
                    toStatus = "CANCELLED",
                    cancelledAtUtc = now,
                    releasedReservationQuantity = releasedQuantity,
                    employeeNameSnapshot = actor.EmployeeNameSnapshot
                }, JsonOptions),
                OccurredAt = now
            };
            db.ServiceOrderEvents.Add(orderEvent);
            await db.SaveChangesAsync(cancellationToken);

            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId, order.Id, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                "STATUS_CHANGE", description, now,
                new ServiceOrderHistorySourceReference(
                    ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
            await db.SaveChangesAsync(cancellationToken);

            var response = new ServiceOrderCancelledDto(
                order.Id.ToString(CultureInfo.InvariantCulture), order.Status,
                now, actor.EmployeeNameSnapshot, releasedQuantity);
            await CompleteIdempotencyAsync(
                shopId, order.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new ServiceOrderCancellationResult(200, response);
        }
        catch (ServiceOrderCancellationException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new ServiceOrderCancellationException(
                "service_order_cancellation_conflict",
                "The ServiceOrder or its reservations are being changed. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long serviceOrderId, Guid key, string hash,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using (var advisory = connection.CreateCommand())
        {
            advisory.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            advisory.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))";
            AddParameter(advisory, "lock_key", NpgsqlDbType.Text,
                $"{shopId}:{OperationCode}:{serviceOrderId}:{key:D}");
            await advisory.ExecuteNonQueryAsync(cancellationToken);
        }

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
        if (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetInt64(0);
            var oldHash = reader.GetString(1).Trim();
            int? status = reader.IsDBNull(2) ? null : reader.GetInt32(2);
            var body = reader.IsDBNull(3) ? null : reader.GetString(3);
            var expires = reader.IsDBNull(4) ? (DateTime?)null :
                DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
            await reader.DisposeAsync();

            if (expires is DateTime expiry && expiry <= timeProvider.GetUtcNow().UtcDateTime)
            {
                await using var delete = connection.CreateCommand();
                delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
                delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
                AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                if (!string.Equals(oldHash, hash, StringComparison.Ordinal))
                    throw new ServiceOrderCancellationException(
                        "idempotency_key_reused", "This Idempotency-Key was used for a different cancellation request.", 409);
                if (status is null || body is null)
                    throw new ServiceOrderCancellationException(
                        "idempotency_request_in_progress", "The cancellation request is still being processed. Retry with the same key.", 409);
                return new IdempotencyReplay(body);
            }
        }

        await using var insert = connection.CreateCommand();
        insert.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        insert.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            RETURNING id
            """;
        AddParameter(insert, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(insert, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(insert, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(insert, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(insert, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(insert, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(insert, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        await insert.ExecuteScalarAsync(cancellationToken);
        return new IdempotencyClaimed();
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long serviceOrderId, Guid key, string responseBody, DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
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
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The ServiceOrder cancellation idempotency record could not be completed.");
    }

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
