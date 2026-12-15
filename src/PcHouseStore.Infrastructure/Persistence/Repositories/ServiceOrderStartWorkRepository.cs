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
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.StartWork;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderStartWorkRepository(
    PcHouseStoreDbContext dbContext,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IServiceOrderStartWorkRepository
{
    private const string OperationCode = "SERVICE_ORDER_START_WORK";
    private const string ResourceType = "ServiceOrder";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceOrderStartWorkResult> StartAsync(
        StartServiceOrderWorkCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var companyAndShopValid = await dbContext.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                await dbContext.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (!companyAndShopValid)
                throw new ServiceOrderStartWorkException("shop_session_required", "The active ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(command.ServiceOrderId);
            var claim = await ClaimIdempotencyAsync(shopId, command.ServiceOrderId, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyClaim.Replay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return new ServiceOrderStartWorkResult(replay.ResponseStatus,
                    JsonSerializer.Deserialize<ServiceOrderStatusResponse>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored Start Work response is invalid."));
            }

            var order = await dbContext.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (order is null)
                throw new ServiceOrderStartWorkException("service_order_not_found",
                    "The ServiceOrder was not found in the active Shop.", 404);

            if (!string.Equals(order.Status, "CREATED", StringComparison.Ordinal))
                throw new ServiceOrderStartWorkException("service_order_start_work_conflict",
                    "Only a ServiceOrder in CREATED status can start work.", 409);

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            // PostgreSQL timestamps have microsecond precision. Normalize before
            // persisting the event/history so the response matches committed values.
            var now = new DateTime(
                utcNow.Ticks - utcNow.Ticks % 10,
                DateTimeKind.Utc);
            order.Status = "IN_PROGRESS";
            var description = $"Work started by {actor.EmployeeNameSnapshot}.";
            var orderEvent = new ServiceOrderEventRecord
            {
                CompanyId = companyId,
                ServiceOrderId = order.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "SERVICE_ORDER_STARTED",
                FromStatus = "CREATED",
                ToStatus = "IN_PROGRESS",
                Description = description,
                PayloadJson = JsonSerializer.Serialize(new { serviceOrderId = order.Id, fromStatus = "CREATED", toStatus = "IN_PROGRESS" }, JsonOptions),
                OccurredAt = now
            };
            dbContext.ServiceOrderEvents.Add(orderEvent);
            await dbContext.SaveChangesAsync(cancellationToken);

            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId,
                order.Id,
                shopId,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                "STATUS_CHANGE",
                description,
                now,
                new ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
            await dbContext.SaveChangesAsync(cancellationToken);

            var note = await dbContext.ServiceOrderHistory.AsNoTracking()
                .Where(entry =>
                    entry.ServiceOrderEventId == orderEvent.Id &&
                    entry.ServiceOrderId == order.Id &&
                    entry.CompanyId == companyId)
                .Select(entry => new ServiceOrderStatusNoteDto(
                    entry.Id.ToString(),
                    entry.Description,
                    entry.CreatedAt))
                .SingleAsync(cancellationToken);

            var dto = new ServiceOrderStatusResponse(
                order.Id.ToString(CultureInfo.InvariantCulture),
                order.DisplayNumber,
                "CREATED",
                order.Status,
                order.TechnicalOutcome,
                now,
                new ServiceOrderStatusEmployeeDto(
                    actor.EmployeeId.ToString(CultureInfo.InvariantCulture),
                    actor.EmployeeNameSnapshot),
                new ServiceOrderStatusEventDto(
                    orderEvent.Id.ToString(CultureInfo.InvariantCulture),
                    orderEvent.EventType,
                    orderEvent.OccurredAt),
                note);
            var responseJson = JsonSerializer.Serialize(dto, JsonOptions);
            await CompleteIdempotencyAsync(shopId, order.Id, command.IdempotencyKey, responseJson, 200, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new ServiceOrderStartWorkResult(200, dto);
        }
        catch (ServiceOrderStartWorkException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new ServiceOrderStartWorkException("service_order_start_work_conflict",
                "The ServiceOrder is being changed by another request. Retry with the same Idempotency-Key.", 409,
                innerException: exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long serviceOrderId, Guid key, string requestHash, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using (var scopeLock = connection.CreateCommand())
        {
            scopeLock.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
            scopeLock.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))";
            AddParameter(scopeLock, "lock_key", NpgsqlDbType.Text, $"{shopId}:{OperationCode}:{key:D}");
            await scopeLock.ExecuteNonQueryAsync(cancellationToken);
        }

        var existing = await LoadExistingIdempotencyAsync(shopId, key, cancellationToken);
        if (existing is not null)
        {
            if (existing.ExpiresAt is DateTime expiresAt && expiresAt <= timeProvider.GetUtcNow().UtcDateTime)
            {
                await using var delete = connection.CreateCommand();
                delete.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
                delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now";
                AddParameter(delete, "id", NpgsqlDbType.Bigint, existing.Id);
                AddParameter(delete, "now", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                if (!string.Equals(existing.ResourceType, ResourceType, StringComparison.Ordinal) ||
                    existing.ResourceId != serviceOrderId ||
                    !string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                    throw new ServiceOrderStartWorkException("idempotency_key_reused",
                        "This Idempotency-Key was already used for a different Start Work request or ServiceOrder.", 409);
                if (existing.ResponseStatus is not int status || existing.ResponseBody is null)
                    throw new ServiceOrderStartWorkException("idempotency_request_in_progress",
                        "The request is still being processed. Retry with the same Idempotency-Key.", 409);
                return new IdempotencyClaim.Replay(status, existing.ResponseBody);
            }
        }

        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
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
        AddParameter(command, "request_hash", NpgsqlDbType.Char, requestHash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaim.Claimed();

        throw new InvalidOperationException("The Start Work idempotency claim could not be acquired.");
    }

    private async Task<ExistingIdempotency?> LoadExistingIdempotencyAsync(
        long shopId, Guid key, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            SELECT id, resource_type, resource_id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new ExistingIdempotency(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetInt64(2),
            reader.GetString(3).Trim(),
            reader.IsDBNull(4) ? null : reader.GetInt32(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : DateTime.SpecifyKind(reader.GetDateTime(6), DateTimeKind.Utc));
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long serviceOrderId, Guid key, string responseBody, int responseStatus,
        DateTime completedAt, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = @response_status, response_body = @response_body,
                completed_at = @completed_at, expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key AND completed_at IS NULL
            """;
        AddParameter(command, "response_status", NpgsqlDbType.Integer, responseStatus);
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The Start Work idempotency claim could not be completed.");
    }

    private static string CalculateRequestHash(long serviceOrderId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { serviceOrderId }, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record ExistingIdempotency(
        long Id,
        string ResourceType,
        long ResourceId,
        string RequestHash,
        int? ResponseStatus,
        string? ResponseBody,
        DateTime? ExpiresAt);
    private abstract record IdempotencyClaim
    {
        public sealed record Claimed : IdempotencyClaim;
        public sealed record Replay(int ResponseStatus, string ResponseBody) : IdempotencyClaim;
    }
}
