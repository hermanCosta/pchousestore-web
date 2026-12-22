using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockTransferDiscrepancyResolutionRepository(
    PcHouseStoreDbContext dbContext,
    TimeProvider timeProvider) : IStockTransferDiscrepancyResolutionRepository
{
    private const string OperationCode = "STOCK_TRANSFER_DISCREPANCY_RESOLVE";
    private const string ResourceType = "StockTransfer";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockTransferDiscrepancyResolvedDto> ResolveAsync(
        ResolveStockTransferDiscrepancyCommand command,
        long companyId,
        long destinationShopId,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var validSession = await dbContext.Companies.AsNoTracking()
                .AnyAsync(company => company.Id == companyId && company.IsActive, cancellationToken)
                && await dbContext.Shops.AsNoTracking().AnyAsync(shop =>
                    shop.Id == destinationShopId && shop.CompanyId == companyId && shop.IsActive,
                    cancellationToken);
            if (!validSession)
                throw new StockTransferDiscrepancyException(
                    "shop_session_required", "The active destination ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(command);
            var claim = await ClaimIdempotencyAsync(
                destinationShopId, command.StockTransferId, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<StockTransferDiscrepancyResolvedDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored administrative discrepancy resolution response is invalid.");
            }

            await using (var header = CreateCommand("""
                SELECT 1
                FROM stock_transfer
                WHERE id = @transfer_id AND company_id = @company_id
                  AND destination_shop_id = @destination_shop_id
                FOR UPDATE
                """))
            {
                Add(header, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(header, "company_id", NpgsqlDbType.Bigint, companyId);
                Add(header, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
                if (await header.ExecuteScalarAsync(cancellationToken) is null)
                    throw new StockTransferDiscrepancyException(
                        "stock_transfer_not_found",
                        "The StockTransfer was not found in the active destination Shop.",
                        404);
            }

            await using (var discrepancy = CreateCommand("""
                SELECT status
                FROM stock_transfer_discrepancy
                WHERE id = @discrepancy_id
                  AND transfer_id = @transfer_id
                  AND company_id = @company_id
                FOR UPDATE
                """))
            {
                Add(discrepancy, "discrepancy_id", NpgsqlDbType.Bigint, command.DiscrepancyId);
                Add(discrepancy, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(discrepancy, "company_id", NpgsqlDbType.Bigint, companyId);
                var status = Convert.ToString(await discrepancy.ExecuteScalarAsync(cancellationToken));
                if (status is null)
                    throw new StockTransferDiscrepancyException(
                        "stock_transfer_discrepancy_not_found",
                        "The discrepancy was not found in this StockTransfer.",
                        404);
                if (status != "OPEN")
                    throw new StockTransferDiscrepancyException(
                        "stock_transfer_discrepancy_conflict",
                        "Only an OPEN discrepancy can be resolved administratively.",
                        409);
            }

            var resolvedAt = timeProvider.GetUtcNow().UtcDateTime;
            resolvedAt = new DateTime(resolvedAt.Ticks - resolvedAt.Ticks % 10, DateTimeKind.Utc);
            await using (var update = CreateCommand("""
                UPDATE stock_transfer_discrepancy
                SET status = 'RESOLVED_ADMINISTRATIVELY',
                    resolved_at = @resolved_at,
                    resolved_by_employee_id = @employee_id,
                    resolution_reason = @reason
                WHERE id = @discrepancy_id
                  AND transfer_id = @transfer_id
                  AND company_id = @company_id
                  AND status = 'OPEN'
                """))
            {
                Add(update, "resolved_at", NpgsqlDbType.TimestampTz, resolvedAt);
                Add(update, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
                Add(update, "reason", NpgsqlDbType.Varchar, command.Reason!);
                Add(update, "discrepancy_id", NpgsqlDbType.Bigint, command.DiscrepancyId);
                Add(update, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(update, "company_id", NpgsqlDbType.Bigint, companyId);
                if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new StockTransferDiscrepancyException(
                        "stock_transfer_discrepancy_conflict",
                        "The discrepancy changed while the administrative resolution was being processed.",
                        409);
            }

            var response = new StockTransferDiscrepancyResolvedDto(
                command.DiscrepancyId,
                command.StockTransferId,
                "RESOLVED_ADMINISTRATIVELY",
                command.Reason!,
                resolvedAt,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot);
            await CompleteIdempotencyAsync(
                destinationShopId,
                command.StockTransferId,
                command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions),
                resolvedAt,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (StockTransferDiscrepancyException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferDiscrepancyException(
                "stock_transfer_discrepancy_conflict",
                "The StockTransfer is being changed by another request. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch (PostgresException exception) when (
            exception.SqlState is "23503" or "23505" or "23514" or "22003")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferDiscrepancyException(
                "stock_transfer_discrepancy_conflict",
                "The discrepancy could not be resolved because its state or data changed.",
                409, exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long transferId, Guid key, string requestHash, CancellationToken cancellationToken)
    {
        await using (var scopeLock = CreateCommand("SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))"))
        {
            Add(scopeLock, "lock_key", NpgsqlDbType.Text, $"{shopId}:{OperationCode}:{key:D}");
            await scopeLock.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var existing = CreateCommand("""
            SELECT id, resource_type, resource_id, request_hash, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """))
        {
            Add(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
            Add(existing, "operation_code", NpgsqlDbType.Varchar, OperationCode);
            Add(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
            await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetInt64(0);
                var resourceType = reader.GetString(1);
                var resourceId = reader.GetInt64(2);
                var existingHash = reader.GetString(3).Trim();
                var responseBody = reader.IsDBNull(4) ? null : reader.GetString(4);
                var expiresAt = reader.IsDBNull(5) ? (DateTime?)null :
                    DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc);
                await reader.DisposeAsync();
                if (expiresAt is DateTime expiry && expiry <= timeProvider.GetUtcNow().UtcDateTime)
                {
                    await using var delete = CreateCommand(
                        "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now");
                    Add(delete, "id", NpgsqlDbType.Bigint, id);
                    Add(delete, "now", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
                    await delete.ExecuteNonQueryAsync(cancellationToken);
                }
                else
                {
                    if (resourceType != ResourceType || resourceId != transferId || existingHash != requestHash)
                        throw new StockTransferDiscrepancyException(
                            "idempotency_key_reused",
                            "This Idempotency-Key was already used for a different administrative discrepancy resolution.",
                            409);
                    if (responseBody is null)
                        throw new StockTransferDiscrepancyException(
                            "idempotency_request_in_progress",
                            "The administrative discrepancy resolution is still being processed. Retry with the same Idempotency-Key.",
                            409);
                    return new IdempotencyReplay(responseBody);
                }
            }
        }

        await using var insert = CreateCommand("""
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            """);
        Add(insert, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(insert, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(insert, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(insert, "resource_id", NpgsqlDbType.Bigint, transferId);
        Add(insert, "idempotency_key", NpgsqlDbType.Uuid, key);
        Add(insert, "request_hash", NpgsqlDbType.Char, requestHash);
        Add(insert, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return new IdempotencyClaimed();
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long transferId, Guid key, string responseBody, DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var update = CreateCommand("""
            UPDATE idempotency_record
            SET response_status = 200, response_body = @response_body,
                completed_at = @completed_at, expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key AND completed_at IS NULL
            """);
        Add(update, "response_body", NpgsqlDbType.Jsonb, responseBody);
        Add(update, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        Add(update, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        Add(update, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(update, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(update, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(update, "resource_id", NpgsqlDbType.Bigint, transferId);
        Add(update, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The administrative discrepancy resolution idempotency claim could not be completed.");
    }

    private DbCommand CreateCommand(string commandText)
    {
        var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = commandText;
        return command;
    }

    private static string CalculateRequestHash(ResolveStockTransferDiscrepancyCommand command)
    {
        var payload = JsonSerializer.Serialize(new
        {
            stockTransferId = command.StockTransferId,
            discrepancyId = command.DiscrepancyId,
            reason = command.Reason
        }, JsonOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
