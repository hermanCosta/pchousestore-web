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
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderCreationRepository(
    PcHouseStoreDbContext dbContext,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IServiceOrderCreationRepository
{
    private const string OperationCode = "SERVICE_ORDER_CREATE";
    private const string ResourceType = "Shop";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceOrderCreationResult> CreateAsync(
        CreateServiceOrderCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            command = command with
            {
                InitialNote = string.IsNullOrWhiteSpace(command.InitialNote) ? null : command.InitialNote.Trim()
            };
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var shopId = shopSession.ShopId;
            var companyId = shopSession.CompanyId;
            var payloadHash = CalculateRequestHash(command);
            var company = await dbContext.Companies.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == companyId && x.IsActive, cancellationToken);
            var shop = await dbContext.Shops.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (company is null || shop is null)
                throw new ServiceOrderCreationException("shop_session_required", "The active ShopSession is no longer valid.", 401);

            var claim = await ClaimIdempotencyAsync(shopId, command.IdempotencyKey, payloadHash, cancellationToken);
            if (claim is IdempotencyClaim.Replay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return new ServiceOrderCreationResult(
                    JsonSerializer.Deserialize<ServiceOrderCreatedDto>(replay.ResponseBody, JsonOptions)
                        ?? throw new InvalidOperationException("The stored ServiceOrder response is invalid."),
                    replay.Location);
            }

            var customer = await (from record in dbContext.Customers.AsNoTracking()
                                  join personRecord in dbContext.People.AsNoTracking()
                                      on new { record.PersonId, record.CompanyId } equals new { PersonId = personRecord.Id, personRecord.CompanyId }
                                  where record.Id == command.CustomerId && record.CompanyId == companyId
                                  select new { Customer = record, Person = personRecord })
                .SingleOrDefaultAsync(cancellationToken);
            if (customer is null)
                throw NotFound("customer_not_found", "Customer was not found in this Company.", nameof(command.CustomerId));
            if (!customer.Customer.IsActive)
                throw RuleViolation("customer_not_selectable", "Customer must be active to create a ServiceOrder.", nameof(command.CustomerId));

            DeviceRecord device;
            if (command.DeviceId is long selectedDeviceId)
            {
                device = await dbContext.Devices.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == selectedDeviceId && x.CompanyId == companyId, cancellationToken)
                    ?? throw NotFound("device_not_found", "Device was not found in this Company.", nameof(command.DeviceId));
                if (!device.IsActive)
                    throw RuleViolation("device_not_selectable", "Device must be active to create a ServiceOrder.", nameof(command.DeviceId));
            }
            else
            {
                var newDevice = command.NewDevice!;
                device = new DeviceRecord
                {
                    CompanyId = companyId,
                    Brand = newDevice.Brand!,
                    Model = newDevice.Model!,
                    SerialNumber = newDevice.SerialNumber!,
                    IsActive = true
                };
                dbContext.Devices.Add(device);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var faultIds = command.FaultIds!.Distinct().ToArray();
            var faults = await dbContext.Faults.AsNoTracking()
                .Where(x => faultIds.Contains(x.Id) && x.CompanyId == companyId)
                .ToListAsync(cancellationToken);
            if (faults.Count != faultIds.Length)
                throw NotFound("fault_not_found", "One or more Faults were not found in this Company.", nameof(command.FaultIds));
            if (faults.Any(x => !x.IsActive))
                throw RuleViolation("fault_not_selectable", "All selected Faults must be active.", nameof(command.FaultIds));

            var lines = command.Lines!;
            var catalogueIds = lines.Select(line => line.CatalogItemId).Distinct().ToArray();
            var catalogueItems = await dbContext.CatalogItems.AsNoTracking()
                .Where(x => catalogueIds.Contains(x.Id) && x.CompanyId == companyId)
                .ToListAsync(cancellationToken);
            if (catalogueItems.Count != catalogueIds.Length)
                throw NotFound("catalogue_item_not_found", "One or more catalogue items were not found in this Company.", nameof(command.Lines));
            if (catalogueItems.Any(x => !x.IsActive))
                throw RuleViolation("catalogue_item_not_selectable", "All selected Product and Service items must be active.", nameof(command.Lines));

            var catalogueById = catalogueItems.ToDictionary(x => x.Id);
            var requiresBadSector = lines.Any(line =>
                catalogueById.TryGetValue(line.CatalogItemId, out var item) && item.Kind == "SERVICE" && item.RequiresBadSectorCount);
            if (requiresBadSector && command.BadSector is null)
                throw RuleViolation("bad_sector_required", "Bad-sector count is required for a selected Service.", nameof(command.BadSector));

            var preparedLines = new List<PreparedLine>(lines.Count);
            decimal subtotal = 0m;
            for (var index = 0; index < lines.Count; index++)
            {
                var input = lines[index];
                var catalogueItem = catalogueById[input.CatalogItemId];
                var itemType = catalogueItem.Kind;
                if (itemType == "SERVICE" && input.Quantity != 1)
                    throw RuleViolation("service_quantity_must_be_one", "Service quantity must be exactly one.", $"lines[{index}].quantity");
                if (itemType == "PRODUCT" && input.Quantity <= 0)
                    throw RuleViolation("product_quantity_must_be_positive", "Product quantity must be a positive whole number.", $"lines[{index}].quantity");

                decimal gross;
                decimal lineTotal;
                try
                {
                    gross = checked(catalogueItem.ListPrice * input.Quantity);
                    if (input.Discount > gross)
                        throw RuleViolation("discount_exceeds_line_amount", "Discount cannot exceed the line amount.", $"lines[{index}].discount");
                    lineTotal = checked(gross - input.Discount);
                    subtotal = checked(subtotal + lineTotal);
                }
                catch (OverflowException exception)
                {
                    throw new ServiceOrderCreationException("business_rule_violation", "The calculated ServiceOrder total is outside the supported monetary range.", 422,
                        [new($"lines[{index}]", "amount_out_of_range", "The calculated line amount is outside the supported range.")], exception);
                }

                if (gross >= 100000000000000000m || subtotal >= 100000000000000000m)
                    throw RuleViolation("amount_out_of_range", "The calculated ServiceOrder amount is outside the supported range.", $"lines[{index}]");

                preparedLines.Add(new PreparedLine(catalogueItem, input.Quantity, input.Discount, lineTotal));
            }

            var displayNumber = await AllocateDisplayNumberAsync(shopId, companyId, cancellationToken);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var order = new ServiceOrderRecord
            {
                CompanyId = companyId,
                OriginShopId = shopId,
                ShopId = shopId,
                DisplayNumber = displayNumber,
                CustomerId = customer.Customer.Id,
                DeviceId = device.Id,
                CreatedAt = now,
                CreatedByEmployeeId = actor.EmployeeId,
                Status = "CREATED",
                TechnicalOutcome = null,
                CurrencyCode = company.DefaultCurrencyCode,
                Subtotal = subtotal,
                TaxTotal = 0m,
                Total = subtotal,
                BalanceDue = subtotal,
                BadSector = command.BadSector
            };
            dbContext.ServiceOrders.Add(order);
            await dbContext.SaveChangesAsync(cancellationToken);

            var orderLines = preparedLines.Select(line => new ServiceOrderItemRecord
            {
                CompanyId = companyId,
                ServiceOrderId = order.Id,
                CatalogItemId = line.CatalogueItem.Id,
                ItemType = line.CatalogueItem.Kind,
                NameSnapshot = line.CatalogueItem.Name,
                DescriptionSnapshot = line.CatalogueItem.ServiceDescription,
                Quantity = line.Quantity,
                UnitPrice = line.CatalogueItem.ListPrice,
                Discount = line.Discount,
                TaxableAmount = line.LineTotal,
                TaxCodeSnapshot = null,
                TaxRateSnapshot = null,
                TaxAmount = 0m,
                LineTotal = line.LineTotal
            }).ToArray();
            dbContext.ServiceOrderItems.AddRange(orderLines);

            var faultRows = faults.Select(fault => new ServiceOrderFaultRecord
            {
                ServiceOrderId = order.Id,
                FaultId = fault.Id,
                DescriptionSnapshot = fault.Description
            }).ToArray();
            dbContext.ServiceOrderFaults.AddRange(faultRows);

            var createdDescription = $"Service order created by {actor.EmployeeNameSnapshot}.";
            var orderEvent = new ServiceOrderEventRecord
            {
                CompanyId = companyId,
                ServiceOrderId = order.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "SERVICE_ORDER_CREATED",
                FromStatus = null,
                ToStatus = "CREATED",
                Description = createdDescription,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    customerId = customer.Customer.Id,
                    deviceId = device.Id,
                    displayNumber,
                    faultIds = faults.Select(x => x.Id).Order().ToArray(),
                    lines = orderLines.Select(x => new { x.CatalogItemId, x.ItemType, x.Quantity, x.UnitPrice, x.Discount, x.LineTotal }).ToArray(),
                    badSector = command.BadSector
                }, JsonOptions),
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
                "CREATION",
                createdDescription,
                now,
                new ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));

            if (command.InitialNote is { Length: > 0 } initialNote)
            {
                historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                    companyId,
                    order.Id,
                    shopId,
                    actor.EmployeeId,
                    actor.EmployeeNameSnapshot,
                    "MANUAL_NOTE",
                    initialNote,
                    now));
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            var historyRows = dbContext.ServiceOrderHistory.Local
                .Where(x => x.ServiceOrderId == order.Id && x.CompanyId == companyId)
                .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                .Select(x => new ServiceOrderCreatedHistoryEntry(x.Id.ToString(CultureInfo.InvariantCulture), x.Description, x.EmployeeNameSnapshot, x.CreatedAt, x.EntryType))
                .ToArray();
            var displayName = $"{customer.Person.FirstName} {customer.Person.LastName}".Trim();
            var dto = new ServiceOrderCreatedDto(
                order.Id.ToString(CultureInfo.InvariantCulture),
                order.DisplayNumber,
                order.Status,
                order.TechnicalOutcome,
                order.CreatedAt,
                new ServiceOrderCreatedCustomer(customer.Customer.Id.ToString(CultureInfo.InvariantCulture), displayName, customer.Customer.PhoneE164),
                new ServiceOrderCreatedDevice(device.Id.ToString(CultureInfo.InvariantCulture), device.Brand, device.Model, device.SerialNumber),
                orderLines.Select(x => new ServiceOrderCreatedLine(x.Id.ToString(CultureInfo.InvariantCulture), x.ItemType, x.CatalogItemId.ToString(CultureInfo.InvariantCulture), x.NameSnapshot,
                    x.DescriptionSnapshot, x.Quantity, x.UnitPrice, x.LineTotal)).ToArray(),
                faultRows.Select(x => new ServiceOrderCreatedFault(x.FaultId.ToString(CultureInfo.InvariantCulture), x.DescriptionSnapshot)).ToArray(),
                order.BadSector,
                order.Total,
                order.BalanceDue,
                historyRows);
            var location = $"/api/v1/service-orders/{order.Id}";
            var responseJson = JsonSerializer.Serialize(dto, JsonOptions);
            await CompleteIdempotencyAsync(shopId, command.IdempotencyKey, responseJson, location, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new ServiceOrderCreationResult(dto, location);
        }
        catch (ServiceOrderCreationException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new ServiceOrderCreationException("idempotency_request_in_progress",
                "The request is still being processed. Retry with the same Idempotency-Key.", 409, innerException: exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "40001" or "40P01" or "08000" or "08003" or "08006" or "08001")
        {
            dbContext.ChangeTracker.Clear();
            throw new RetryableServiceOrderCreationException(exception);
        }
        catch (NpgsqlException exception) when (exception.IsTransient)
        {
            dbContext.ChangeTracker.Clear();
            throw new RetryableServiceOrderCreationException(exception);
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
            throw new ServiceOrderCreationException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different ServiceOrder request.", 409);
        if (existing.ResponseStatus != 201 || existing.ResponseBody is null || existing.ResponseLocation is null)
            throw new ServiceOrderCreationException("idempotency_request_in_progress",
                "The request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyClaim.Replay(existing.ResponseBody, existing.ResponseLocation);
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
            SELECT id, request_hash, response_status, response_body::text, response_location, expires_at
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
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc));
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        Guid key,
        string responseBody,
        string location,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 201,
                response_body = @response_body,
                response_location = @response_location,
                completed_at = @completed_at,
                expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key AND completed_at IS NULL
            """;
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "response_location", NpgsqlDbType.Text, location);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The ServiceOrder idempotency claim could not be completed.");
    }

    private async Task<long> AllocateDisplayNumberAsync(long shopId, long companyId, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE shop
            SET next_service_order_display_number = next_service_order_display_number + 1
            WHERE id = @shop_id AND company_id = @company_id AND is_active = TRUE
            RETURNING next_service_order_display_number - 1
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "company_id", NpgsqlDbType.Bigint, companyId);
        var allocated = await command.ExecuteScalarAsync(cancellationToken);
        return allocated is long number
            ? number
            : throw new ServiceOrderCreationException("shop_session_required", "The active ShopSession is no longer valid.", 401);
    }

    private static string CalculateRequestHash(CreateServiceOrderCommand command)
    {
        var canonicalPayload = JsonSerializer.Serialize(new
        {
            customerId = command.CustomerId,
            deviceId = command.DeviceId,
            newDevice = command.NewDevice is null ? null : new
            {
                brand = command.NewDevice.Brand,
                model = command.NewDevice.Model,
                serialNumber = command.NewDevice.SerialNumber
            },
            faultIds = command.FaultIds!.Order().ToArray(),
            lines = command.Lines!.Select(line => new
            {
                catalogueItemId = line.CatalogItemId,
                quantity = line.Quantity,
                discount = line.Discount.ToString("0.00", CultureInfo.InvariantCulture)
            }).ToArray(),
            badSector = command.BadSector,
            initialNote = command.InitialNote
        }, JsonOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalPayload)));
    }

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private static ServiceOrderCreationException NotFound(string code, string message, string field) =>
        new(code, message, 404, [new(field, code, message)]);

    private static ServiceOrderCreationException RuleViolation(string code, string message, string field) =>
        new(code, message, 422, [new(field, code, message)]);

    private sealed record PreparedLine(CatalogItemRecord CatalogueItem, int Quantity, decimal Discount, decimal LineTotal);
    private sealed record ExistingIdempotency(long Id, string RequestHash, int? ResponseStatus, string? ResponseBody, string? ResponseLocation, DateTime? ExpiresAt);
    private abstract record IdempotencyClaim
    {
        public sealed record Claimed : IdempotencyClaim;
        public sealed record Replay(string ResponseBody, string Location) : IdempotencyClaim;
    }
}
