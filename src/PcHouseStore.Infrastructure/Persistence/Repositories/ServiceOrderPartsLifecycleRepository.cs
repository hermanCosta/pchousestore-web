using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.PartsLifecycle;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderPartsLifecycleRepository(
    PcHouseStoreDbContext dbContext,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IServiceOrderPartsLifecycleRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceOrderPartsLifecycleResponse> ChangeAsync(
        ChangeServiceOrderPartsLifecycleCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var target = command.TargetStatus;
        var previous = target == "AWAITING_PARTS" ? new[] { "CREATED", "IN_PROGRESS" } : new[] { "AWAITING_PARTS" };
        var operationCode = target == "AWAITING_PARTS" ? "SERVICE_ORDER_AWAITING_PARTS" : "SERVICE_ORDER_RESUME";
        var eventType = target == "AWAITING_PARTS" ? "SERVICE_ORDER_AWAITING_PARTS" : "SERVICE_ORDER_RESUMED";
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);
            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await dbContext.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) ||
                !await dbContext.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken))
                throw new ServiceOrderPartsLifecycleException("shop_session_required", "The active ShopSession is no longer valid.", 401);

            var lockKey = $"{shopId}:{operationCode}:{command.ServiceOrderId}:{command.IdempotencyKey:D}";
            await using (var advisory = dbContext.Database.GetDbConnection().CreateCommand())
            {
                advisory.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
                advisory.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))";
                var parameter = advisory.CreateParameter(); parameter.ParameterName = "lock_key"; parameter.Value = lockKey; advisory.Parameters.Add(parameter);
                await advisory.ExecuteNonQueryAsync(cancellationToken);
            }

            var existing = await dbContext.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(x =>
                x.ShopId == shopId && x.OperationCode == operationCode && x.ResourceType == "ServiceOrder" &&
                x.ResourceId == command.ServiceOrderId && x.IdempotencyKey == command.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                if (existing.ExpiresAt is DateTime expiresAt && expiresAt > timeProvider.GetUtcNow().UtcDateTime)
                {
                    var expectedHash = Hash(command.ServiceOrderId, target);
                    if (existing.RequestHash.Trim() != expectedHash)
                        throw new ServiceOrderPartsLifecycleException("idempotency_key_reused", "This Idempotency-Key was already used for a different request.", 409);
                    if (existing.ResponseBody is null)
                        throw new ServiceOrderPartsLifecycleException("idempotency_request_in_progress", "The request is still being processed.", 409);
                    await transaction.CommitAsync(cancellationToken);
                    return JsonSerializer.Deserialize<ServiceOrderPartsLifecycleResponse>(existing.ResponseBody, JsonOptions)
                        ?? throw new InvalidOperationException("Stored lifecycle response is invalid.");
                }
                dbContext.IdempotencyRecords.Remove(existing);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var order = await dbContext.ServiceOrders.FromSqlInterpolated($"""
                SELECT * FROM service_order
                WHERE id = {command.ServiceOrderId} AND company_id = {companyId} AND shop_id = {shopId}
                FOR UPDATE
                """).SingleOrDefaultAsync(cancellationToken);
            if (order is null)
                throw new ServiceOrderPartsLifecycleException("service_order_not_found", "The ServiceOrder was not found in the active Shop.", 404);

            var resumingFromAwaitingParts = target == "IN_PROGRESS" && order.Status == "AWAITING_PARTS";
            var resumingFromNotFixed = target == "IN_PROGRESS" && order.Status == "NOT_FIXED";
            if (target == "AWAITING_PARTS" && !previous.Contains(order.Status, StringComparer.Ordinal))
                throw new ServiceOrderPartsLifecycleException("service_order_awaiting_parts_conflict", "Only CREATED or IN_PROGRESS orders can move to AWAITING_PARTS.", 409);
            if (target == "IN_PROGRESS" && !resumingFromAwaitingParts && !resumingFromNotFixed)
                throw new ServiceOrderPartsLifecycleException("service_order_resume_conflict", "Only AWAITING_PARTS or NOT_FIXED orders can be resumed.", 409);

            var blocking = await dbContext.ServicePartRequirements.AsNoTracking()
                .Where(x => x.ServiceOrderId == order.Id && x.CompanyId == companyId && x.ShopId == shopId &&
                            x.BlocksWork && x.Status != "CANCELLED")
                .Select(x => new
                {
                    x.RequiredQuantity,
                    Covered = dbContext.InventoryReservationLines
                        .Where(line => line.ServiceOrderId == x.ServiceOrderId &&
                                       line.ServiceOrderItemId == x.ServiceOrderItemId &&
                                       line.CompanyId == companyId && line.ShopId == shopId)
                        .Sum(line => (int?)(line.QuantityReserved - line.QuantityReleased)) ?? 0
                }).ToListAsync(cancellationToken);
            var hasShortage = blocking.Any(x => x.Covered < x.RequiredQuantity);
            if (target == "AWAITING_PARTS" && !hasShortage)
                throw new ServiceOrderPartsLifecycleException("blocking_parts_shortage_required", "At least one blocking part requirement must remain uncovered before moving to AWAITING_PARTS.", 409);
            if (resumingFromAwaitingParts && hasShortage)
                throw new ServiceOrderPartsLifecycleException("blocking_parts_not_reserved", "Every blocking part requirement must be fully reserved before resuming work from AWAITING_PARTS.", 409);

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var now = new DateTime(utcNow.Ticks - utcNow.Ticks % 10, DateTimeKind.Utc);
            var oldStatus = order.Status;
            var previousTechnicalOutcome = order.TechnicalOutcome;
            order.Status = target;
            if (resumingFromNotFixed)
                order.TechnicalOutcome = null;
            var description = target == "AWAITING_PARTS"
                ? $"Service order moved to AWAITING_PARTS by {actor.EmployeeNameSnapshot}."
                : resumingFromNotFixed
                    ? $"Repair resumed after NOT_FIXED by {actor.EmployeeNameSnapshot}."
                    : $"Work resumed after awaiting parts by {actor.EmployeeNameSnapshot}.";
            var orderEvent = new ServiceOrderEventRecord
            {
                CompanyId = companyId,
                ServiceOrderId = order.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = eventType,
                FromStatus = oldStatus,
                ToStatus = target,
                Description = description,
                PayloadJson = JsonSerializer.Serialize(
                    new
                    {
                        serviceOrderId = order.Id,
                        fromStatus = oldStatus,
                        toStatus = target,
                        previousTechnicalOutcome,
                        technicalOutcome = order.TechnicalOutcome
                    },
                    JsonOptions),
                OccurredAt = now
            };
            dbContext.ServiceOrderEvents.Add(orderEvent);
            await dbContext.SaveChangesAsync(cancellationToken);
            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId, order.Id, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                "STATUS_CHANGE", description, now,
                new ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
            await dbContext.SaveChangesAsync(cancellationToken);
            var response = new ServiceOrderPartsLifecycleResponse(
                order.Id.ToString(CultureInfo.InvariantCulture), order.DisplayNumber,
                oldStatus, target, now, actor.EmployeeNameSnapshot, eventType, description);

            var requestHash = Hash(command.ServiceOrderId, target);
            var connection = dbContext.Database.GetDbConnection();
            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
                insert.CommandText = """
                    INSERT INTO idempotency_record
                        (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, response_status, response_body, created_at, completed_at, expires_at)
                    VALUES
                        (@shop_id, @operation, 'ServiceOrder', @resource_id, @key, @hash, 200, @body, @now, @now, @expires)
                    """;
                Add(insert, "shop_id", NpgsqlDbType.Bigint, shopId);
                Add(insert, "operation", NpgsqlDbType.Varchar, operationCode);
                Add(insert, "resource_id", NpgsqlDbType.Bigint, order.Id);
                Add(insert, "key", NpgsqlDbType.Uuid, command.IdempotencyKey);
                Add(insert, "hash", NpgsqlDbType.Char, requestHash);
                Add(insert, "body", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(response, JsonOptions));
                Add(insert, "now", NpgsqlDbType.TimestampTz, now);
                Add(insert, "expires", NpgsqlDbType.TimestampTz, now.AddHours(24));
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (ServiceOrderPartsLifecycleException)
        {
            dbContext.ChangeTracker.Clear(); throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new ServiceOrderPartsLifecycleException("service_order_lifecycle_conflict", "The ServiceOrder is being changed by another request. Retry with the same Idempotency-Key.", 409, exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear(); throw;
        }
    }

    private static string Hash(long id, string target) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{id}|{target}"))).ToLowerInvariant();

    private static void Add(System.Data.Common.DbCommand command, string name, NpgsqlDbType type, object value)
    {
        var parameter = command.CreateParameter(); parameter.ParameterName = name; parameter.Value = value;
        if (parameter is NpgsqlParameter npgsql) npgsql.NpgsqlDbType = type;
        command.Parameters.Add(parameter);
    }
}
