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
using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class SaleCreationRepository(
    PcHouseStoreDbContext dbContext,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : ISaleCreationRepository
{
    private const string OperationCode = "SALE_CREATE";
    private const string ResourceType = "Shop";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SaleCreationResult> CreateAsync(
        CreateSaleCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var lines = command.Lines;
        if (lines is null || lines.Count == 0)
            throw RuleViolation("invalid_lines", "At least one Sale line is required.", "lines");

        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var company = await dbContext.Companies.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == companyId && x.IsActive, cancellationToken);
            var shop = await dbContext.Shops.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (company is null || shop is null)
                throw new SaleCreationException("shop_session_required", "The active ShopSession is no longer valid.", 401);
            if (!string.Equals(company.DefaultCurrencyCode, "EUR", StringComparison.Ordinal))
                throw RuleViolation("unsupported_currency", "Common Sales are currently restricted to EUR.", "currencyCode");

            var payloadHash = CalculateRequestHash(command.CustomerId, lines);
            var claim = await ClaimIdempotencyAsync(shopId, command.IdempotencyKey, payloadHash, cancellationToken);
            if (claim is IdempotencyClaim.Replay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return new SaleCreationResult(
                    replay.ResponseStatus,
                    JsonSerializer.Deserialize<SaleCreatedDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored Sale response is invalid."));
            }

            var customer = await (from record in dbContext.Customers.AsNoTracking()
                                  join person in dbContext.People.AsNoTracking()
                                      on new { record.PersonId, record.CompanyId }
                                      equals new { PersonId = person.Id, person.CompanyId }
                                  where record.Id == command.CustomerId && record.CompanyId == companyId
                                  select new { Customer = record, Person = person })
                .SingleOrDefaultAsync(cancellationToken);
            if (customer is null)
                throw NotFound("customer_not_found", "Customer was not found in this Company.", nameof(command.CustomerId));
            if (!customer.Customer.IsActive)
                throw RuleViolation("customer_not_selectable", "Customer must be active to create a Sale.", nameof(command.CustomerId));

            var catalogueIds = lines.Select(line => line.CatalogItemId).Distinct().ToArray();
            var catalogueItems = await dbContext.CatalogItems.AsNoTracking()
                .Where(item => catalogueIds.Contains(item.Id) && item.CompanyId == companyId)
                .ToListAsync(cancellationToken);
            if (catalogueItems.Count != catalogueIds.Length)
                throw NotFound("catalogue_item_not_found", "One or more catalogue items were not found in this Company.", nameof(command.Lines));
            if (catalogueItems.Any(item => !item.IsActive))
                throw RuleViolation("catalogue_item_not_selectable", "All selected catalogue items must be active.", nameof(command.Lines));

            var catalogueById = catalogueItems.ToDictionary(item => item.Id);
            var requestedRefurbishedUnitIds = lines
                .Where(line => line.RefurbishedUnitId.HasValue)
                .Select(line => line.RefurbishedUnitId!.Value)
                .ToArray();
            if (requestedRefurbishedUnitIds.Distinct().Count() != requestedRefurbishedUnitIds.Length)
                throw RuleViolation("refurbished_unit_duplicated", "A physical refurbished unit can appear only once in a Sale.", nameof(command.Lines));
            var refurbishedUnitIds = requestedRefurbishedUnitIds.Distinct().ToArray();
            var refurbishedUnits = refurbishedUnitIds.Length == 0
                ? []
                : await dbContext.RefurbishedUnits
                    .FromSqlInterpolated($"""
                        SELECT *
                        FROM refurbished_unit
                        WHERE company_id = {companyId} AND id = ANY({refurbishedUnitIds})
                        ORDER BY id
                        FOR UPDATE
                        """)
                    .AsNoTracking()
                    .ToListAsync(cancellationToken);
            if (refurbishedUnits.Count != refurbishedUnitIds.Length)
                throw NotFound("refurbished_unit_not_found", "One or more refurbished units were not found in this Company.", nameof(command.Lines));
            var refurbishedUnitById = refurbishedUnits.ToDictionary(unit => unit.Id);
            if (refurbishedUnitIds.Length > 0)
            {
                var alreadyLinkedUnitIds = await (
                    from saleItem in dbContext.SaleItems.AsNoTracking()
                    join existingSale in dbContext.Sales.AsNoTracking()
                        on new { saleItem.SaleId, saleItem.CompanyId }
                        equals new { SaleId = existingSale.Id, existingSale.CompanyId }
                    where saleItem.CompanyId == companyId &&
                          saleItem.RefurbishedUnitId.HasValue &&
                          refurbishedUnitIds.Contains(saleItem.RefurbishedUnitId.Value) &&
                          existingSale.Status != "CANCELLED"
                    select saleItem.RefurbishedUnitId!.Value)
                    .Distinct()
                    .ToArrayAsync(cancellationToken);

                if (alreadyLinkedUnitIds.Length > 0)
                    throw RuleViolation(
                        "refurbished_unit_already_linked",
                        "A refurbished unit can be linked to only one non-cancelled Sale.",
                        nameof(command.Lines));
            }

            var refurbishedUnitSaleSnapshots = new Dictionary<long, RefurbishedUnitSaleSnapshot>();
            if (refurbishedUnits.Count > 0)
            {
                var conditionGradeIds = refurbishedUnits.Select(unit => unit.ConditionGradeId).Distinct().ToArray();
                var conditionGradeCodes = await dbContext.RefurbishedConditionGrades.AsNoTracking()
                    .Where(grade => grade.CompanyId == companyId && conditionGradeIds.Contains(grade.Id))
                    .ToDictionaryAsync(grade => grade.Id, grade => grade.Code, cancellationToken);
                var unitAccessories = await dbContext.RefurbishedUnitAccessories.AsNoTracking()
                    .Where(accessory => accessory.CompanyId == companyId &&
                                        refurbishedUnitIds.Contains(accessory.RefurbishedUnitId))
                    .OrderBy(accessory => accessory.RefurbishedUnitId)
                    .ThenBy(accessory => accessory.DisplayOrder)
                    .ThenBy(accessory => accessory.Id)
                    .ToListAsync(cancellationToken);

                foreach (var unit in refurbishedUnits)
                {
                    if (!conditionGradeCodes.TryGetValue(unit.ConditionGradeId, out var gradeCode))
                        throw new InvalidOperationException("A refurbished unit references a missing condition grade.");

                    refurbishedUnitSaleSnapshots.Add(unit.Id, new RefurbishedUnitSaleSnapshot(
                        unit.AssetCode,
                        unit.Brand,
                        unit.Model,
                        unit.SerialNumberNormalized,
                        gradeCode,
                        unit.KnownCosmeticDefects,
                        unitAccessories
                            .Where(accessory => accessory.RefurbishedUnitId == unit.Id)
                            .Select(accessory => new RefurbishedUnitAccessorySaleSnapshot(
                                accessory.Name,
                                accessory.Status,
                                accessory.Notes))
                            .ToArray()));
                }
            }

            var preparedLines = new List<PreparedLine>(lines.Count);
            decimal total = 0m;
            for (var index = 0; index < lines.Count; index++)
            {
                var input = lines[index];
                var item = catalogueById[input.CatalogItemId];
                if (item.Kind is not ("PRODUCT" or "SERVICE"))
                    throw RuleViolation("catalogue_item_not_selectable", "Only Product and Service catalogue items can be sold through a common Sale.", $"lines[{index}].catalogueItemId");
                var isSerializedProduct = item.Kind == "PRODUCT" && item.InventoryTrackingMode == "SERIALIZED_UNIT";
                if (isSerializedProduct && input.RefurbishedUnitId is null)
                    throw RuleViolation("refurbished_unit_required", "A serialized refurbished product must reference its exact physical unit.", $"lines[{index}].refurbishedUnitId");
                if (!isSerializedProduct && input.RefurbishedUnitId is not null)
                    throw RuleViolation("refurbished_unit_not_applicable", "Only serialized refurbished products can reference a refurbished unit.", $"lines[{index}].refurbishedUnitId");
                if (isSerializedProduct && input.Quantity != 1)
                    throw RuleViolation("refurbished_unit_quantity_must_be_one", "A serialized refurbished unit must have quantity exactly one.", $"lines[{index}].quantity");

                RefurbishedUnitRecord? refurbishedUnit = null;
                if (input.RefurbishedUnitId is long refurbishedUnitId)
                {
                    refurbishedUnit = refurbishedUnitById[refurbishedUnitId];
                    if (refurbishedUnit.ProductCatalogItemId != item.Id)
                        throw RuleViolation("refurbished_unit_catalogue_mismatch", "The refurbished unit does not belong to the selected catalogue product.", $"lines[{index}].refurbishedUnitId");
                    if (refurbishedUnit.CurrentShopId != shopId || refurbishedUnit.Status != "AVAILABLE")
                        throw RuleViolation("refurbished_unit_not_available", "The refurbished unit must be AVAILABLE at the active Shop.", $"lines[{index}].refurbishedUnitId");
                }

                var unitPrice = refurbishedUnit?.SalePrice ?? item.ListPrice;
                decimal lineTotal;
                try
                {
                    lineTotal = checked(unitPrice * input.Quantity);
                    total = checked(total + lineTotal);
                }
                catch (OverflowException exception)
                {
                    throw new SaleCreationException(
                        "amount_out_of_range",
                        "The calculated Sale total is outside the supported monetary range.",
                        422,
                        [new($"lines[{index}]", "amount_out_of_range", "The calculated line amount is outside the supported range.")],
                        exception);
                }

                if (lineTotal >= 100000000000000000m || total >= 100000000000000000m)
                    throw RuleViolation("amount_out_of_range", "The calculated Sale amount is outside the supported monetary range.", $"lines[{index}]");

                var descriptionSnapshot = refurbishedUnit is null
                    ? item.Name
                    : $"{refurbishedUnit.Brand} {refurbishedUnit.Model} (Grade {refurbishedUnitSaleSnapshots[refurbishedUnit.Id].ConditionGradeCode})";

                preparedLines.Add(new PreparedLine(
                    item,
                    input.Quantity,
                    unitPrice,
                    lineTotal,
                    descriptionSnapshot,
                    refurbishedUnit));
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var sale = new SaleRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                CustomerId = customer.Customer.Id,
                CreatedByEmployeeId = actor.EmployeeId,
                Status = "OPEN",
                CurrencyCode = "EUR",
                Total = total,
                CreatedAt = now,
                UpdatedAt = now
            };
            dbContext.Sales.Add(sale);
            await dbContext.SaveChangesAsync(cancellationToken);

            var saleItems = preparedLines.Select(line => new SaleItemRecord
            {
                CompanyId = companyId,
                SaleId = sale.Id,
                CatalogItemId = line.CatalogueItem.Id,
                RefurbishedUnitId = line.RefurbishedUnit?.Id,
                ItemKindSnapshot = line.CatalogueItem.Kind,
                DescriptionSnapshot = line.DescriptionSnapshot,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                LineTotal = line.LineTotal
            }).ToArray();
            dbContext.SaleItems.AddRange(saleItems);

            var saleEvent = new SaleEventRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                SaleId = sale.Id,
                EmployeeId = actor.EmployeeId,
                EventType = "SALE_CREATED",
                OccurredAt = now,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    customerId = customer.Customer.Id,
                    total,
                    currencyCode = sale.CurrencyCode,
                    lines = preparedLines.Select(line => new
                    {
                        catalogItemId = line.CatalogueItem.Id,
                        refurbishedUnitId = line.RefurbishedUnit?.Id,
                        itemKindSnapshot = line.CatalogueItem.Kind,
                        descriptionSnapshot = line.DescriptionSnapshot,
                        line.Quantity,
                        line.UnitPrice,
                        line.LineTotal,
                        refurbishedUnitSnapshot = line.RefurbishedUnit is null
                            ? null
                            : refurbishedUnitSaleSnapshots[line.RefurbishedUnit.Id]
                    }).ToArray()
                }, JsonOptions)
            };
            dbContext.SaleEvents.Add(saleEvent);
            await dbContext.SaveChangesAsync(cancellationToken);

            var dto = new SaleCreatedDto(
                sale.Id.ToString(CultureInfo.InvariantCulture),
                sale.Status,
                sale.CurrencyCode,
                sale.CreatedAt,
                customer.Customer.Id.ToString(CultureInfo.InvariantCulture),
                $"{customer.Person.FirstName} {customer.Person.LastName}".Trim(),
                sale.Total,
                saleItems.Select(line => new SaleCreatedLine(
                    line.Id.ToString(CultureInfo.InvariantCulture),
                    line.CatalogItemId.ToString(CultureInfo.InvariantCulture),
                    line.ItemKindSnapshot,
                    line.DescriptionSnapshot,
                    line.Quantity,
                    line.UnitPrice,
                    line.LineTotal,
                    line.RefurbishedUnitId?.ToString(CultureInfo.InvariantCulture))).ToArray());

            var responseJson = JsonSerializer.Serialize(dto, JsonOptions);
            await CompleteIdempotencyAsync(shopId, command.IdempotencyKey, responseJson, 201, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SaleCreationResult(201, dto);
        }
        catch (SaleCreationException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new SaleCreationException(
                "idempotency_request_in_progress",
                "The request is still being processed. Retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "40001" or "40P01" or "08000" or "08003" or "08006" or "08001")
        {
            dbContext.ChangeTracker.Clear();
            throw new RetryableSaleCreationException(exception);
        }
        catch (NpgsqlException exception) when (exception.IsTransient)
        {
            dbContext.ChangeTracker.Clear();
            throw new RetryableSaleCreationException(exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        Guid key,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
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
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, requestHash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        var claimId = await command.ExecuteScalarAsync(cancellationToken);
        if (claimId is long) return new IdempotencyClaim.Claimed();

        var existing = await LoadExistingIdempotencyAsync(shopId, key, cancellationToken);
        if (existing is null)
            throw new InvalidOperationException("The idempotency claim was neither acquired nor visible after conflict resolution.");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (existing.ExpiresAt is DateTime expiresAt && expiresAt <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, existing.Id);
            AddParameter(delete, "now", NpgsqlDbType.TimestampTz, now);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, key, requestHash, cancellationToken);
        }

        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            throw new SaleCreationException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different Sale request.",
                409);
        if (existing.ResponseStatus is not int responseStatus || existing.ResponseBody is null)
            throw new SaleCreationException(
                "idempotency_request_in_progress",
                "The request is still being processed. Retry with the same Idempotency-Key.",
                409);
        return new IdempotencyClaim.Replay(responseStatus, existing.ResponseBody);
    }

    private async Task<ExistingIdempotency?> LoadExistingIdempotencyAsync(
        long shopId,
        Guid key,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new ExistingIdempotency(
            reader.GetInt64(0),
            reader.GetString(1).Trim(),
            reader.IsDBNull(2) ? null : reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc));
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        Guid key,
        string responseBody,
        int responseStatus,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = @response_status,
                response_body = @response_body,
                completed_at = @completed_at,
                expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key AND completed_at IS NULL
            """;
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "response_status", NpgsqlDbType.Integer, responseStatus);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The Sale idempotency claim could not be completed.");
    }

    private static string CalculateRequestHash(long customerId, IReadOnlyList<SaleCreationLine> lines)
    {
        var canonicalPayload = JsonSerializer.Serialize(new
        {
            customerId,
            lines = lines.Select(line => new
            {
                catalogueItemId = line.CatalogItemId,
                quantity = line.Quantity,
                refurbishedUnitId = line.RefurbishedUnitId
            }).ToArray()
        }, JsonOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalPayload)));
    }

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private static SaleCreationException NotFound(string code, string message, string field) =>
        new(code, message, 404, [new(field, code, message)]);

    private static SaleCreationException RuleViolation(string code, string message, string field) =>
        new(code, message, 422, [new(field, code, message)]);

    private sealed record PreparedLine(
        CatalogItemRecord CatalogueItem,
        int Quantity,
        decimal UnitPrice,
        decimal LineTotal,
        string DescriptionSnapshot,
        RefurbishedUnitRecord? RefurbishedUnit);
    private sealed record RefurbishedUnitSaleSnapshot(
        string AssetCode,
        string Brand,
        string Model,
        string? ManufacturerSerial,
        string ConditionGradeCode,
        string? KnownCosmeticDefects,
        IReadOnlyList<RefurbishedUnitAccessorySaleSnapshot> Accessories);

    private sealed record RefurbishedUnitAccessorySaleSnapshot(
        string Name,
        string Status,
        string? Notes);

    private sealed record ExistingIdempotency(long Id, string RequestHash, int? ResponseStatus, string? ResponseBody, DateTime? ExpiresAt);

    private abstract record IdempotencyClaim
    {
        public sealed record Claimed : IdempotencyClaim;
        public sealed record Replay(int ResponseStatus, string ResponseBody) : IdempotencyClaim;
    }
}
