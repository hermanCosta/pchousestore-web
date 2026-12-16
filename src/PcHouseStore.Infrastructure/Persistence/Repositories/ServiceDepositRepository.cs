using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceDepositRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    IServiceOrderHistoryRepository historyRepository,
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

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
