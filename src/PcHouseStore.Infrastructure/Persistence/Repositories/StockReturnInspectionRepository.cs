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
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockReturnInspectionRepository(
    PcHouseStoreDbContext db, IShopSessionContext shopSession, TimeProvider timeProvider)
    : IStockReturnInspectionRepository
{
    private const string OperationCode = "STOCK_RETURN_INSPECTION";
    private const string ResourceType = "StockReturnLine";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockReturnLineInspectionDto> InspectAsync(
        InspectStockReturnLineCommand command, ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var scopeValid =
                await db.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                await db.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive,
                    cancellationToken);
            if (!scopeValid)
                throw new StockReturnInspectionException("shop_session_required",
                    "The active ShopSession is no longer valid.", 401);

            var stockReturn = await db.StockReturns.FromSqlInterpolated($"""
                SELECT * FROM stock_return
                WHERE id = {command.StockReturnId} AND company_id = {companyId} AND shop_id = {shopId}
                FOR UPDATE
                """).SingleOrDefaultAsync(cancellationToken);
            if (stockReturn is null)
                throw new StockReturnInspectionException("stock_return_not_found",
                    "The StockReturn was not found in the active Shop.", 404);

            var line = await db.StockReturnLines.FromSqlInterpolated($"""
                SELECT * FROM stock_return_line
                WHERE id = {command.StockReturnLineId} AND stock_return_id = {stockReturn.Id}
                  AND company_id = {companyId} AND shop_id = {shopId}
                FOR UPDATE
                """).SingleOrDefaultAsync(cancellationToken);
            if (line is null)
                throw new StockReturnInspectionException("stock_return_line_not_found",
                    "The StockReturnLine was not found in this StockReturn.", 404);

            var disposition = command.Disposition!.Trim().ToUpperInvariant();
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new { command.StockReturnId, command.StockReturnLineId, disposition }, JsonOptions))));
            var claim = await ClaimIdempotencyAsync(shopId, line.Id, command.IdempotencyKey, hash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<StockReturnLineInspectionDto>(replay.Body, JsonOptions)
                    ?? throw new InvalidOperationException("The stored stock return inspection response is invalid.");
            }

            if (line.InspectionStatus != "PENDING_INSPECTION")
                throw new StockReturnInspectionException("stock_return_line_already_inspected",
                    "Only a line pending inspection can receive a disposition.", 409);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            line.InspectionStatus = "INSPECTED";
            line.Disposition = disposition;
            line.InspectedByEmployeeId = actor.EmployeeId;
            line.InspectedAt = now;
            await db.SaveChangesAsync(cancellationToken);

            var response = new StockReturnLineInspectionDto(stockReturn.Id.ToString(), line.Id.ToString(),
                line.InspectionStatus, disposition, now, actor.EmployeeId, actor.EmployeeNameSnapshot);
            await CompleteIdempotencyAsync(shopId, line.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (StockReturnInspectionException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new StockReturnInspectionException("stock_return_inspection_conflict",
                "The StockReturn or line is being changed by another request. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long lineId, Guid key, string hash, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var insert = connection.CreateCommand();
        insert.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        insert.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """;
        Add(insert, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(insert, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(insert, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(insert, "resource_id", NpgsqlDbType.Bigint, lineId);
        Add(insert, "idempotency_key", NpgsqlDbType.Uuid, key);
        Add(insert, "request_hash", NpgsqlDbType.Char, hash);
        Add(insert, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await insert.ExecuteScalarAsync(cancellationToken) is long) return new IdempotencyClaimed();

        await using var query = connection.CreateCommand();
        query.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        query.CommandText = """
            SELECT request_hash, response_status, response_body::text
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        Add(query, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(query, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(query, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(query, "resource_id", NpgsqlDbType.Bigint, lineId);
        Add(query, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The stock return inspection idempotency record could not be loaded.");
        var existingHash = reader.GetString(0).Trim();
        var responseStatus = reader.IsDBNull(1) ? (int?)null : reader.GetInt32(1);
        var responseBody = reader.IsDBNull(2) ? null : reader.GetString(2);
        await reader.DisposeAsync();
        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new StockReturnInspectionException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different inspection request.", 409);
        if (responseStatus is null || responseBody is null)
            throw new StockReturnInspectionException("idempotency_request_in_progress",
                "The inspection request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyReplay(responseBody);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long lineId, Guid key, string body, DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 200, response_body = @body,
                completed_at = @completed_at, expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @key AND completed_at IS NULL
            """;
        Add(command, "body", NpgsqlDbType.Jsonb, body);
        Add(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        Add(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        Add(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(command, "resource_id", NpgsqlDbType.Bigint, lineId);
        Add(command, "key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The stock return inspection idempotency record could not be completed.");
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string Body) : IdempotencyClaim;
}
