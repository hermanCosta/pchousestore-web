using System.Data;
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

public sealed class StockTransferUnitDiscrepancyRepository(
    PcHouseStoreDbContext dbContext, TimeProvider timeProvider) : IStockTransferUnitDiscrepancyRepository
{
    private const string OperationCode = "STOCK_TRANSFER_UNIT_DISCREPANCY_REGISTER";
    private const string ResourceType = "StockTransfer";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockTransferUnitDiscrepancyRegisteredDto> RegisterAsync(
        RegisterStockTransferUnitDiscrepancyCommand command, long companyId, long destinationShopId,
        ValidatedEmployee actor, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);
            var active = await dbContext.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken)
                && await dbContext.Shops.AsNoTracking().AnyAsync(x => x.Id == destinationShopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (!active) throw Error("shop_session_required", "The active destination ShopSession is no longer valid.", 401);

            var requestHash = Hash(command);
            await using (var advisory = Command("SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))"))
            {
                Add(advisory, "lock_key", NpgsqlDbType.Text, $"{destinationShopId}:{OperationCode}:{command.IdempotencyKey:D}");
                await advisory.ExecuteNonQueryAsync(cancellationToken);
            }
            await using (var existing = Command("""
                SELECT resource_type, resource_id, request_hash, response_body::text, expires_at
                FROM idempotency_record
                WHERE shop_id=@shop AND operation_code=@operation AND idempotency_key=@key
                FOR UPDATE
                """))
            {
                Add(existing, "shop", NpgsqlDbType.Bigint, destinationShopId);
                Add(existing, "operation", NpgsqlDbType.Varchar, OperationCode);
                Add(existing, "key", NpgsqlDbType.Uuid, command.IdempotencyKey);
                await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                {
                    var resourceType = reader.GetString(0);
                    var resourceId = reader.GetInt64(1);
                    var existingHash = reader.GetString(2).Trim();
                    var responseBody = reader.IsDBNull(3) ? null : reader.GetString(3);
                    var expiresAt = reader.IsDBNull(4) ? (DateTime?)null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
                    await reader.DisposeAsync();
                    if (expiresAt is DateTime expiry && expiry <= timeProvider.GetUtcNow().UtcDateTime)
                    {
                        await using var delete = Command("DELETE FROM idempotency_record WHERE shop_id=@shop AND operation_code=@operation AND idempotency_key=@key");
                        Add(delete, "shop", NpgsqlDbType.Bigint, destinationShopId);
                        Add(delete, "operation", NpgsqlDbType.Varchar, OperationCode);
                        Add(delete, "key", NpgsqlDbType.Uuid, command.IdempotencyKey);
                        await delete.ExecuteNonQueryAsync(cancellationToken);
                    }
                    else
                    {
                        if (resourceType != ResourceType || resourceId != command.StockTransferId || existingHash != requestHash)
                            throw Error("idempotency_key_reused", "This Idempotency-Key was used for a different serialized discrepancy.", 409);
                        if (responseBody is null) throw Error("idempotency_request_in_progress", "The request is still being processed.", 409);
                        var replay = JsonSerializer.Deserialize<StockTransferUnitDiscrepancyRegisteredDto>(responseBody, JsonOptions)
                            ?? throw new InvalidOperationException("Stored serialized discrepancy response is invalid.");
                        await transaction.CommitAsync(cancellationToken);
                        return replay;
                    }
                }
            }

            await using (var claim = Command("""
                INSERT INTO idempotency_record
                    (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
                VALUES (@shop, @operation, @resource_type, @resource, @key, @hash, @created)
                """))
            {
                Add(claim, "shop", NpgsqlDbType.Bigint, destinationShopId);
                Add(claim, "operation", NpgsqlDbType.Varchar, OperationCode);
                Add(claim, "resource_type", NpgsqlDbType.Varchar, ResourceType);
                Add(claim, "resource", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(claim, "key", NpgsqlDbType.Uuid, command.IdempotencyKey);
                Add(claim, "hash", NpgsqlDbType.Char, requestHash);
                Add(claim, "created", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
                await claim.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var header = Command("""
                SELECT status FROM stock_transfer
                WHERE id=@transfer AND company_id=@company AND destination_shop_id=@shop
                FOR UPDATE
                """))
            {
                Add(header, "transfer", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(header, "company", NpgsqlDbType.Bigint, companyId);
                Add(header, "shop", NpgsqlDbType.Bigint, destinationShopId);
                var status = Convert.ToString(await header.ExecuteScalarAsync(cancellationToken));
                if (status is null) throw Error("stock_transfer_not_found", "The StockTransfer was not found in the active destination Shop.", 404);
                if (status is not ("IN_TRANSIT" or "PARTIALLY_RECEIVED"))
                    throw Error("stock_transfer_discrepancy_conflict", "Serialized discrepancies require an in-transit transfer.", 409);
            }

            long unitId;
            await using (var identify = Command("""
                SELECT refurbished_unit_id FROM stock_transfer_unit_line
                WHERE id=@line AND transfer_id=@transfer AND company_id=@company
                """))
            {
                Add(identify, "line", NpgsqlDbType.Bigint, command.StockTransferUnitLineId);
                Add(identify, "transfer", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(identify, "company", NpgsqlDbType.Bigint, companyId);
                var value = await identify.ExecuteScalarAsync(cancellationToken);
                if (value is null) throw Error("stock_transfer_unit_line_not_found", "The serialized line does not belong to this StockTransfer.", 404);
                unitId = Convert.ToInt64(value);
            }

            string expectedIdentity;
            string expectedCondition;
            await using (var unit = Command("""
                SELECT u.asset_code, u.manufacturer_name_normalized, u.serial_number_normalized,
                       u.brand, u.model, u.status, u.current_shop_id,
                       cg.code, cg.name, u.functional_test_status, u.known_cosmetic_defects
                FROM refurbished_unit u
                JOIN refurbished_condition_grade cg ON cg.id=u.condition_grade_id AND cg.company_id=u.company_id
                WHERE u.id=@unit AND u.company_id=@company
                FOR UPDATE OF u
                """))
            {
                Add(unit, "unit", NpgsqlDbType.Bigint, unitId);
                Add(unit, "company", NpgsqlDbType.Bigint, companyId);
                await using var reader = await unit.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken)) throw Error("stock_transfer_unit_not_found", "The serialized unit was not found.", 404);
                if (reader.GetString(5) != "IN_TRANSIT" || !reader.IsDBNull(6))
                    throw Error("stock_transfer_unit_state_conflict", "The serialized unit is no longer in transit.", 409);
                expectedIdentity = JsonSerializer.Serialize(new
                {
                    assetCode = reader.GetString(0),
                    manufacturer = reader.IsDBNull(1) ? null : reader.GetString(1),
                    serialNumber = reader.IsDBNull(2) ? null : reader.GetString(2),
                    brand = reader.GetString(3),
                    model = reader.GetString(4)
                }, JsonOptions);
                expectedCondition = JsonSerializer.Serialize(new
                {
                    conditionGradeCode = reader.GetString(7),
                    conditionGradeName = reader.GetString(8),
                    functionalTestStatus = reader.GetString(9),
                    knownCosmeticDefects = reader.IsDBNull(10) ? null : reader.GetString(10)
                }, JsonOptions);
            }

            await using (var line = Command("""
                SELECT status FROM stock_transfer_unit_line
                WHERE id=@line AND transfer_id=@transfer AND company_id=@company
                FOR UPDATE
                """))
            {
                Add(line, "line", NpgsqlDbType.Bigint, command.StockTransferUnitLineId);
                Add(line, "transfer", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(line, "company", NpgsqlDbType.Bigint, companyId);
                var status = Convert.ToString(await line.ExecuteScalarAsync(cancellationToken));
                if (status != "DISPATCHED") throw Error("stock_transfer_unit_line_conflict", "Only a dispatched serialized unit line can receive a discrepancy.", 409);
            }

            var observedIdentity = JsonSerializer.Serialize(new
            {
                assetCode = command.ObservedAssetCode,
                manufacturer = command.ObservedManufacturer,
                serialNumber = command.ObservedSerialNumber,
                brand = command.ObservedBrand,
                model = command.ObservedModel
            }, JsonOptions);
            var observedCondition = JsonSerializer.Serialize(new
            {
                conditionGradeCode = command.ObservedConditionGradeCode,
                functionalTestStatus = command.ObservedFunctionalTestStatus,
                knownCosmeticDefects = command.ObservedKnownCosmeticDefects
            }, JsonOptions);
            if (command.DiscrepancyType == "IDENTITY_MISMATCH" &&
                !HasObservedDifference(expectedIdentity, observedIdentity))
                throw Error("serialized_identity_mismatch_not_confirmed",
                    "The observed identity must differ from the dispatched unit identity.", 400);
            if (command.DiscrepancyType is "CONDITION" or "DAMAGED" &&
                !HasObservedDifference(expectedCondition, observedCondition))
                throw Error("serialized_condition_difference_not_confirmed",
                    "The observed condition must differ from the dispatched unit condition.", 400);

            var reportedAt = timeProvider.GetUtcNow().UtcDateTime;
            reportedAt = new DateTime(reportedAt.Ticks - reportedAt.Ticks % 10, DateTimeKind.Utc);
            long id;
            await using (var insert = Command("""
                INSERT INTO stock_transfer_unit_discrepancy
                    (transfer_id, stock_transfer_unit_line_id, company_id, discrepancy_type,
                     expected_identity_snapshot, observed_identity_snapshot,
                     expected_condition_snapshot, observed_condition_snapshot,
                     reason, notes, evidence, reported_by_employee_id, reported_at, status)
                VALUES (@transfer, @line, @company, @type, @expected_identity, @observed_identity,
                        @expected_condition, @observed_condition, @reason, @notes, @evidence,
                        @employee, @reported, 'OPEN')
                RETURNING id
                """))
            {
                Add(insert, "transfer", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(insert, "line", NpgsqlDbType.Bigint, command.StockTransferUnitLineId);
                Add(insert, "company", NpgsqlDbType.Bigint, companyId);
                Add(insert, "type", NpgsqlDbType.Varchar, command.DiscrepancyType!);
                Add(insert, "expected_identity", NpgsqlDbType.Jsonb, expectedIdentity);
                Add(insert, "observed_identity", NpgsqlDbType.Jsonb, observedIdentity);
                Add(insert, "expected_condition", NpgsqlDbType.Jsonb, expectedCondition);
                Add(insert, "observed_condition", NpgsqlDbType.Jsonb, observedCondition);
                Add(insert, "reason", NpgsqlDbType.Varchar, command.Reason!);
                Add(insert, "notes", NpgsqlDbType.Text, (object?)command.Notes ?? DBNull.Value);
                Add(insert, "evidence", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(command.Evidence ?? [], JsonOptions));
                Add(insert, "employee", NpgsqlDbType.Bigint, actor.EmployeeId);
                Add(insert, "reported", NpgsqlDbType.TimestampTz, reportedAt);
                id = Convert.ToInt64(await insert.ExecuteScalarAsync(cancellationToken));
            }
            var result = new StockTransferUnitDiscrepancyRegisteredDto(id, command.StockTransferId,
                command.StockTransferUnitLineId, command.DiscrepancyType!, expectedIdentity, observedIdentity,
                expectedCondition, observedCondition, command.Reason!, command.Notes, command.Evidence ?? [],
                actor.EmployeeId, actor.EmployeeNameSnapshot, reportedAt, "OPEN");
            await using (var complete = Command("""
                UPDATE idempotency_record SET response_status=201, response_body=@body,
                    completed_at=@completed, expires_at=@expires
                WHERE shop_id=@shop AND operation_code=@operation AND resource_type=@resource_type
                  AND resource_id=@resource AND idempotency_key=@key AND completed_at IS NULL
                """))
            {
                Add(complete, "body", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(result, JsonOptions));
                Add(complete, "completed", NpgsqlDbType.TimestampTz, reportedAt);
                Add(complete, "expires", NpgsqlDbType.TimestampTz, reportedAt.AddHours(24));
                Add(complete, "shop", NpgsqlDbType.Bigint, destinationShopId);
                Add(complete, "operation", NpgsqlDbType.Varchar, OperationCode);
                Add(complete, "resource_type", NpgsqlDbType.Varchar, ResourceType);
                Add(complete, "resource", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(complete, "key", NpgsqlDbType.Uuid, command.IdempotencyKey);
                if (await complete.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new InvalidOperationException("Serialized discrepancy idempotency claim could not be completed.");
            }
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (StockTransferDiscrepancyException) { dbContext.ChangeTracker.Clear(); throw; }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014" or "23503" or "23505" or "23514")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferDiscrepancyException("stock_transfer_discrepancy_conflict",
                "The serialized discrepancy could not be registered because the transfer or unit state changed.", 409, exception);
        }
        catch { dbContext.ChangeTracker.Clear(); throw; }
    }

    private NpgsqlCommand Command(string sql)
    {
        var command = (NpgsqlCommand)dbContext.Database.GetDbConnection().CreateCommand();
        command.Transaction = (NpgsqlTransaction)dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = sql;
        return command;
    }

    private static void Add(NpgsqlCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private static bool HasObservedDifference(string expectedJson, string observedJson)
    {
        using var expected = JsonDocument.Parse(expectedJson);
        using var observed = JsonDocument.Parse(observedJson);
        foreach (var property in observed.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                continue;
            if (!expected.RootElement.TryGetProperty(property.Name, out var expectedValue))
                return true;
            var expectedText = expectedValue.ValueKind == JsonValueKind.Null ? null : expectedValue.ToString();
            var observedText = property.Value.ToString();
            if (!string.Equals(expectedText, observedText, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string Hash(RegisterStockTransferUnitDiscrepancyCommand command)
    {
        var payload = JsonSerializer.Serialize(new
        {
            command.StockTransferId,
            command.StockTransferUnitLineId,
            command.DiscrepancyType,
            command.ObservedAssetCode,
            command.ObservedManufacturer,
            command.ObservedSerialNumber,
            command.ObservedBrand,
            command.ObservedModel,
            command.ObservedConditionGradeCode,
            command.ObservedFunctionalTestStatus,
            command.ObservedKnownCosmeticDefects,
            command.Reason,
            command.Notes,
            evidence = command.Evidence ?? []
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    private static StockTransferDiscrepancyException Error(string code, string message, int status) =>
        new(code, message, status);
}
