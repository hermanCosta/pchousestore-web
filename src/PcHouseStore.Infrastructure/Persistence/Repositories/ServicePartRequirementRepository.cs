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
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Parts;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServicePartRequirementRepository(
    PcHouseStoreDbContext dbContext,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IServicePartRequirementRepository
{
    private const string ResourceType = "ServiceOrder";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<ServicePartRequirementResult> CreateAsync(
        CreateServicePartRequirementCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.ServiceOrderId, "SERVICE_PART_REQUIREMENT_CREATE",
            new { command.ServiceOrderId, command.ServiceOrderItemId, command.RequiredQuantity, command.BlocksWork },
            201,
            async (order, companyId, shopId, now) =>
            {
                EnsureEditableStatus(order);
                var item = await dbContext.ServiceOrderItems.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.Id == command.ServiceOrderItemId &&
                    x.ServiceOrderId == order.Id &&
                    x.CompanyId == companyId &&
                    x.ItemType == "PRODUCT" &&
                    x.RemovedAt == null, cancellationToken);
                if (item is null)
                    throw new ServicePartRequirementException("product_order_item_not_found",
                        "The selected active Product line was not found in this ServiceOrder.", 404);
                if (command.RequiredQuantity > item.Quantity)
                    throw new ServicePartRequirementException("required_quantity_exceeds_order_line",
                        "Required quantity cannot exceed the Product ServiceOrderItem quantity.", 422);
                if (await dbContext.ServicePartRequirements.AnyAsync(x =>
                    x.ServiceOrderItemId == item.Id && x.CompanyId == companyId, cancellationToken))
                    throw new ServicePartRequirementException("part_requirement_already_exists",
                        "A part requirement already exists for this Product line.", 409);

                var requirement = new ServicePartRequirementRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    ServiceOrderId = order.Id,
                    ServiceOrderItemId = item.Id,
                    ProductCatalogItemId = item.CatalogItemId,
                    SourceItemType = "PRODUCT",
                    RequiredQuantity = command.RequiredQuantity,
                    BlocksWork = command.BlocksWork,
                    Status = "OPEN",
                    CreatedByEmployeeId = actor.EmployeeId,
                    CreatedAt = now
                };
                dbContext.ServicePartRequirements.Add(requirement);
                await dbContext.SaveChangesAsync(cancellationToken);

                var description = $"Part requirement created for {item.NameSnapshot}: {command.RequiredQuantity} unit(s).";
                await AppendAuditAsync(
                    order,
                    actor,
                    "SERVICE_PART_REQUIREMENT_CREATED",
                    "PART_REQUIREMENT",
                    description,
                    new
                    {
                        requirementId = requirement.Id,
                        serviceOrderItemId = item.Id,
                        productCatalogItemId = item.CatalogItemId,
                        requiredQuantity = command.RequiredQuantity,
                        blocksWork = command.BlocksWork
                    },
                    now,
                    cancellationToken);

                return new ServicePartRequirementResult(
                    requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                    requirement.RequiredQuantity, 0, requirement.RequiredQuantity);
            }, command.IdempotencyKey, actor, cancellationToken);

    public Task<ServicePartRequirementResult> UpdateAsync(
        UpdateServicePartRequirementCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.ServiceOrderId, "SERVICE_PART_REQUIREMENT_UPDATE",
            new { command.ServiceOrderId, command.RequirementId, command.RequiredQuantity, command.BlocksWork },
            200,
            async (order, companyId, shopId, now) =>
            {
                EnsureEditableStatus(order);
                var requirement = await LoadRequirementForUpdateAsync(
                    command.RequirementId, order.Id, companyId, shopId, cancellationToken);
                if (requirement is null)
                    throw new ServicePartRequirementException("part_requirement_not_found",
                        "The part requirement was not found in the active Shop.", 404);
                if (requirement.Status == "CANCELLED")
                    throw new ServicePartRequirementException("part_requirement_cancelled",
                        "A cancelled part requirement cannot be changed.", 409);

                var sourceItem = await dbContext.ServiceOrderItems
                    .FromSqlInterpolated($"""
                        SELECT * FROM service_order_item
                        WHERE id = {requirement.ServiceOrderItemId}
                          AND service_order_id = {order.Id}
                          AND company_id = {companyId}
                          AND catalog_item_id = {requirement.ProductCatalogItemId}
                          AND item_type = 'PRODUCT'
                          AND removed_at IS NULL
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (sourceItem is null)
                    throw new ServicePartRequirementException("part_requirement_source_unavailable",
                        "The Product ServiceOrderItem is no longer active.", 409);
                if (command.RequiredQuantity > sourceItem.Quantity)
                    throw new ServicePartRequirementException("required_quantity_exceeds_order_line",
                        "Required quantity cannot exceed the Product ServiceOrderItem quantity.", 422);

                var covered = await GetCoveredQuantityAsync(requirement, cancellationToken);
                var consumed = await dbContext.InventoryReservationLines
                    .Where(line => line.ServiceOrderItemId == requirement.ServiceOrderItemId &&
                                   line.ServiceOrderId == order.Id &&
                                   line.CompanyId == companyId &&
                                   line.ShopId == shopId)
                    .Select(line => line.QuantityConsumed - line.QuantityReversed)
                    .SumAsync(cancellationToken);
                if (command.RequiredQuantity < consumed)
                    throw new ServicePartRequirementException("required_quantity_below_consumed_quantity",
                        "Required quantity cannot be reduced below the quantity already consumed.", 409);
                if (command.RequiredQuantity < covered)
                    throw new ServicePartRequirementException("required_quantity_below_covered_quantity",
                        "Release the excess active reservation through the separate release action before reducing the requirement quantity.",
                        409);
                if (requirement.RequiredQuantity == command.RequiredQuantity &&
                    requirement.BlocksWork == command.BlocksWork)
                    return new ServicePartRequirementResult(
                        requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                        requirement.RequiredQuantity, covered,
                        Math.Max(requirement.RequiredQuantity - covered, 0));

                requirement.RequiredQuantity = command.RequiredQuantity;
                requirement.BlocksWork = command.BlocksWork;
                requirement.Status = covered >= command.RequiredQuantity
                    ? "RESERVED"
                    : covered > 0 ? "PARTIALLY_RESERVED" : "OPEN";
                await dbContext.SaveChangesAsync(cancellationToken);

                var description = $"Part requirement {requirement.Id} updated to {command.RequiredQuantity} unit(s); blocks work: {command.BlocksWork}.";
                await AppendAuditAsync(
                    order,
                    actor,
                    "SERVICE_PART_REQUIREMENT_UPDATED",
                    "PART_REQUIREMENT",
                    description,
                    new
                    {
                        requirementId = requirement.Id,
                        requiredQuantity = command.RequiredQuantity,
                        blocksWork = command.BlocksWork,
                        coveredQuantity = covered
                    },
                    now,
                    cancellationToken);

                return new ServicePartRequirementResult(
                    requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                    requirement.RequiredQuantity, covered,
                    Math.Max(requirement.RequiredQuantity - covered, 0));
            }, command.IdempotencyKey, actor, cancellationToken);

    public Task<ServicePartRequirementResult> CancelAsync(
        CancelServicePartRequirementCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.ServiceOrderId, "SERVICE_PART_REQUIREMENT_CANCEL",
            new { command.ServiceOrderId, command.RequirementId },
            200,
            async (order, companyId, shopId, now) =>
            {
                EnsureEditableStatus(order);
                var requirement = await LoadRequirementForUpdateAsync(
                    command.RequirementId, order.Id, companyId, shopId, cancellationToken);
                if (requirement is null)
                    throw new ServicePartRequirementException("part_requirement_not_found",
                        "The part requirement was not found in the active Shop.", 404);
                if (requirement.Status == "CANCELLED")
                    throw new ServicePartRequirementException("part_requirement_cancelled",
                        "The part requirement has already been cancelled.", 409);

                var lines = await dbContext.InventoryReservationLines
                    .Where(line => line.ServiceOrderItemId == requirement.ServiceOrderItemId &&
                                   line.ServiceOrderId == order.Id &&
                                   line.CompanyId == companyId &&
                                   line.ShopId == shopId)
                    .OrderBy(line => line.Id)
                    .ToListAsync(cancellationToken);
                var released = 0;
                foreach (var line in lines)
                {
                    var active = line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased;
                    if (active <= 0) continue;
                    line.QuantityReleased = checked(line.QuantityReleased + active);
                    released = checked(released + active);
                }

                // Release stock first so the database cancellation trigger sees no active reservation.
                if (released > 0)
                    await dbContext.SaveChangesAsync(cancellationToken);

                var covered = lines.Sum(line => line.QuantityReserved - line.QuantityReleased);
                requirement.Status = "CANCELLED";
                requirement.CancelledAt = now;
                await dbContext.SaveChangesAsync(cancellationToken);

                var description = released == 0
                    ? $"Part requirement {requirement.Id} cancelled."
                    : $"Part requirement {requirement.Id} cancelled; {released} active reserved unit(s) released.";
                await AppendAuditAsync(
                    order,
                    actor,
                    "SERVICE_PART_REQUIREMENT_CANCELLED",
                    "PART_REQUIREMENT",
                    description,
                    new
                    {
                        requirementId = requirement.Id,
                        releasedQuantity = released,
                        coveredConsumedQuantity = covered
                    },
                    now,
                    cancellationToken);

                return new ServicePartRequirementResult(
                    requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                    requirement.RequiredQuantity, covered,
                    Math.Max(requirement.RequiredQuantity - covered, 0),
                    ReleasedQuantity: released);
            }, command.IdempotencyKey, actor, cancellationToken);

    public Task<ServicePartRequirementResult> ReserveAsync(
        ReserveServicePartCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.ServiceOrderId, "SERVICE_PART_RESERVE",
            new { command.ServiceOrderId, command.RequirementId, command.RequestedQuantity },
            200,
            async (order, companyId, shopId, now) =>
            {
                EnsureEditableStatus(order);
                var requirement = await LoadRequirementForUpdateAsync(
                    command.RequirementId, order.Id, companyId, shopId, cancellationToken);
                if (requirement is null)
                    throw new ServicePartRequirementException("part_requirement_not_found",
                        "The part requirement was not found in the active Shop.", 404);
                if (requirement.Status == "CANCELLED")
                    throw new ServicePartRequirementException("part_requirement_cancelled",
                        "A cancelled part requirement cannot be reserved.", 409);

                var covered = await GetCoveredQuantityAsync(requirement, cancellationToken);
                var outstanding = Math.Max(requirement.RequiredQuantity - covered, 0);
                if (outstanding == 0)
                    throw new ServicePartRequirementException("part_requirement_fully_covered",
                        "The part requirement is already fully covered by reservations and consumption.", 409);
                if (command.RequestedQuantity > outstanding)
                    throw new ServicePartRequirementException("reservation_exceeds_uncovered_requirement",
                        "Requested reservation quantity cannot exceed the uncovered requirement quantity.", 422);

                var sourceItem = await dbContext.ServiceOrderItems
                    .FromSqlInterpolated($"""
                        SELECT * FROM service_order_item
                        WHERE id = {requirement.ServiceOrderItemId}
                          AND service_order_id = {order.Id}
                          AND company_id = {companyId}
                          AND catalog_item_id = {requirement.ProductCatalogItemId}
                          AND item_type = 'PRODUCT'
                          AND removed_at IS NULL
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (sourceItem is null)
                    throw new ServicePartRequirementException("part_requirement_source_unavailable",
                        "The Product ServiceOrderItem is no longer active.", 409);

                var inventory = await dbContext.ShopInventories
                    .FromSqlInterpolated($"""
                        SELECT * FROM shop_inventory
                        WHERE shop_id = {shopId}
                          AND company_id = {companyId}
                          AND product_catalog_item_id = {requirement.ProductCatalogItemId}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (inventory is null)
                    throw new ServicePartRequirementException("stock_unavailable",
                        "No quantity-tracked stock record exists for this Product in the active Shop.", 409);

                var available = Math.Max(inventory.QuantityOnHand - inventory.QuantityReserved, 0);
                if (available == 0)
                    throw new ServicePartRequirementException("stock_unavailable",
                        "No unreserved stock is currently available for this Product.", 409);

                var allocated = Math.Min(command.RequestedQuantity, available);
                var reservation = new InventoryReservationRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    ServiceOrderId = order.Id,
                    CreatedByEmployeeId = actor.EmployeeId,
                    CreatedAt = now,
                    Status = "ACTIVE"
                };
                dbContext.InventoryReservations.Add(reservation);
                await dbContext.SaveChangesAsync(cancellationToken);

                var line = new InventoryReservationLineRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    ServiceOrderId = order.Id,
                    ReservationId = reservation.Id,
                    ServiceOrderItemId = requirement.ServiceOrderItemId,
                    ProductCatalogItemId = requirement.ProductCatalogItemId,
                    ShopInventoryId = inventory.Id,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = command.RequestedQuantity,
                    QuantityReserved = allocated
                };
                dbContext.InventoryReservationLines.Add(line);

                var newCovered = checked(covered + allocated);
                requirement.Status = newCovered >= requirement.RequiredQuantity
                    ? "RESERVED"
                    : "PARTIALLY_RESERVED";
                await dbContext.SaveChangesAsync(cancellationToken);

                var description = $"Reserved {allocated} of {command.RequestedQuantity} requested unit(s) for {requirement.ProductCatalogItemId}.";
                await AppendAuditAsync(
                    order,
                    actor,
                    "SERVICE_PART_RESERVED",
                    "STOCK_RESERVATION",
                    description,
                    new
                    {
                        requirementId = requirement.Id,
                        reservationId = reservation.Id,
                        reservationLineId = line.Id,
                        requestedQuantity = command.RequestedQuantity,
                        reservedQuantity = allocated,
                        uncoveredQuantity = Math.Max(requirement.RequiredQuantity - newCovered, 0)
                    },
                    now,
                    cancellationToken);

                return new ServicePartRequirementResult(
                    requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                    requirement.RequiredQuantity, newCovered,
                    Math.Max(requirement.RequiredQuantity - newCovered, 0),
                    ReservedQuantity: allocated,
                    ReservationId: reservation.Id.ToString(CultureInfo.InvariantCulture));
            }, command.IdempotencyKey, actor, cancellationToken);

    public Task<ServicePartRequirementResult> ReleaseAsync(
        ReleaseServicePartReservationCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.ServiceOrderId, "SERVICE_PART_RESERVATION_RELEASE",
            new { command.ServiceOrderId, command.RequirementId, command.Quantity },
            200,
            async (order, companyId, shopId, now) =>
            {
                EnsureEditableStatus(order);
                var requirement = await LoadRequirementForUpdateAsync(
                    command.RequirementId, order.Id, companyId, shopId, cancellationToken);
                if (requirement is null)
                    throw new ServicePartRequirementException("part_requirement_not_found",
                        "The part requirement was not found in the active Shop.", 404);
                if (requirement.Status == "CANCELLED")
                    throw new ServicePartRequirementException("part_requirement_cancelled",
                        "A cancelled part requirement has no releasable reservations.", 409);

                var lines = await dbContext.InventoryReservationLines
                    .Where(line => line.ServiceOrderItemId == requirement.ServiceOrderItemId &&
                                   line.ServiceOrderId == order.Id &&
                                   line.CompanyId == companyId &&
                                   line.ShopId == shopId)
                    .OrderBy(line => line.Id)
                    .ToListAsync(cancellationToken);
                var remaining = lines.Sum(line => line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased);
                if (command.Quantity > remaining)
                    throw new ServicePartRequirementException("release_exceeds_active_reservation",
                        "Release quantity cannot exceed the remaining active reserved quantity.", 422);

                var toRelease = command.Quantity;
                foreach (var line in lines)
                {
                    if (toRelease == 0) break;
                    var releasable = line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased;
                    if (releasable <= 0) continue;
                    var release = Math.Min(releasable, toRelease);
                    line.QuantityReleased = checked(line.QuantityReleased + release);
                    toRelease -= release;
                }

                var covered = lines.Sum(line => line.QuantityReserved - line.QuantityReleased);
                requirement.Status = covered >= requirement.RequiredQuantity
                    ? "RESERVED"
                    : covered > 0 ? "PARTIALLY_RESERVED" : "OPEN";
                await dbContext.SaveChangesAsync(cancellationToken);

                var description = $"Released {command.Quantity} reserved unit(s) from part requirement {requirement.Id}.";
                await AppendAuditAsync(
                    order,
                    actor,
                    "SERVICE_PART_RESERVATION_RELEASED",
                    "STOCK_RELEASE",
                    description,
                    new
                    {
                        requirementId = requirement.Id,
                        releasedQuantity = command.Quantity,
                        remainingActiveReservedQuantity = remaining - command.Quantity,
                        coveredQuantity = covered
                    },
                    now,
                    cancellationToken);

                return new ServicePartRequirementResult(
                    requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                    requirement.RequiredQuantity, covered,
                    Math.Max(requirement.RequiredQuantity - covered, 0),
                    ReleasedQuantity: command.Quantity);
            }, command.IdempotencyKey, actor, cancellationToken);

    public Task<ServicePartRequirementResult> ConsumeAsync(
        ConsumeServicePartCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.ServiceOrderId, "SERVICE_PART_CONSUME",
            new { command.ServiceOrderId, command.RequirementId, command.ReservationLineId, command.Quantity },
            200,
            async (order, companyId, shopId, now) =>
            {
                if (order.Status != "IN_PROGRESS")
                    throw new ServicePartRequirementException("service_order_status_conflict",
                        "Product parts can only be consumed while the ServiceOrder is IN_PROGRESS.", 409);

                var requirement = await LoadRequirementForUpdateAsync(
                    command.RequirementId, order.Id, companyId, shopId, cancellationToken);
                if (requirement is null)
                    throw new ServicePartRequirementException("part_requirement_not_found",
                        "The part requirement was not found in the active Shop.", 404);
                if (requirement.Status == "CANCELLED")
                    throw new ServicePartRequirementException("part_requirement_cancelled",
                        "A cancelled part requirement cannot be consumed.", 409);

                var line = await dbContext.InventoryReservationLines
                    .FromSqlInterpolated($"""
                        SELECT * FROM inventory_reservation_line
                        WHERE id = {command.ReservationLineId}
                          AND service_order_id = {order.Id}
                          AND company_id = {companyId}
                          AND shop_id = {shopId}
                          AND service_order_item_id = {requirement.ServiceOrderItemId}
                          AND product_catalog_item_id = {requirement.ProductCatalogItemId}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (line is null)
                    throw new ServicePartRequirementException("reservation_line_not_found",
                        "The selected reservation line does not belong to this part requirement and active Shop.", 404);

                var activeQuantity = line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased;
                if (activeQuantity <= 0)
                    throw new ServicePartRequirementException("reservation_line_not_active",
                        "The selected reservation line has no active reserved quantity remaining.", 409);
                if (command.Quantity > activeQuantity)
                    throw new ServicePartRequirementException("consumption_exceeds_active_reservation",
                        "Consumed quantity cannot exceed the remaining active reserved quantity.", 422);

                var inventory = await dbContext.ShopInventories
                    .FromSqlInterpolated($"""
                        SELECT * FROM shop_inventory
                        WHERE id = {line.ShopInventoryId}
                          AND shop_id = {shopId}
                          AND company_id = {companyId}
                          AND product_catalog_item_id = {requirement.ProductCatalogItemId}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (inventory is null)
                    throw new ServicePartRequirementException("stock_unavailable",
                        "The reserved Product inventory record could not be found in the active Shop.", 409);
                if (inventory.QuantityOnHand < command.Quantity)
                    throw new ServicePartRequirementException("stock_balance_insufficient",
                        "Physical stock is insufficient for the reserved part consumption.", 409);

                line.QuantityConsumed = checked(line.QuantityConsumed + command.Quantity);
                inventory.QuantityOnHand = checked(inventory.QuantityOnHand - command.Quantity);
                dbContext.InventoryMovements.Add(new InventoryMovementRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    ProductCatalogItemId = requirement.ProductCatalogItemId,
                    ShopInventoryId = inventory.Id,
                    QuantityDelta = -command.Quantity,
                    MovementKind = "SERVICE_CONSUMPTION",
                    EmployeeId = actor.EmployeeId,
                    OccurredAt = now,
                    Reason = $"Service order {order.DisplayNumber} part consumption.",
                    InventoryReservationLineId = line.Id
                });
                await dbContext.SaveChangesAsync(cancellationToken);

                var remainingActiveQuantity = activeQuantity - command.Quantity;
                var covered = await GetCoveredQuantityAsync(requirement, cancellationToken);
                var description = $"Consumed {command.Quantity} unit(s) from reservation line {line.Id} for part requirement {requirement.Id}.";
                await AppendAuditAsync(
                    order,
                    actor,
                    "SERVICE_PART_CONSUMED",
                    "STOCK_CONSUMPTION",
                    description,
                    new
                    {
                        requirementId = requirement.Id,
                        reservationLineId = line.Id,
                        productCatalogItemId = requirement.ProductCatalogItemId,
                        consumedQuantity = command.Quantity,
                        remainingActiveReservedQuantity = remainingActiveQuantity,
                        quantityOnHand = inventory.QuantityOnHand
                    },
                    now,
                    cancellationToken);

                return new ServicePartRequirementResult(
                    requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                    requirement.RequiredQuantity, covered,
                    Math.Max(requirement.RequiredQuantity - covered, 0),
                    ConsumedQuantity: command.Quantity,
                    ReservationLineId: line.Id.ToString(CultureInfo.InvariantCulture));
            }, command.IdempotencyKey, actor, cancellationToken);

    public Task<ServicePartRequirementResult> ReverseConsumptionAsync(
        ReverseServicePartConsumptionCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.ServiceOrderId, "SERVICE_PART_CONSUMPTION_REVERSAL",
            new
            {
                command.ServiceOrderId,
                command.RequirementId,
                command.OriginalConsumptionMovementId,
                command.Quantity,
                Reason = command.Reason.Trim()
            },
            200,
            async (order, companyId, shopId, now) =>
            {
                if (order.Status is "CANCELLED" or "PICKED")
                    throw new ServicePartRequirementException("service_order_status_conflict",
                        "Consumption can only be reversed while the ServiceOrder remains active and has not been cancelled or picked up.", 409);

                var requirement = await LoadRequirementForUpdateAsync(
                    command.RequirementId, order.Id, companyId, shopId, cancellationToken);
                if (requirement is null)
                    throw new ServicePartRequirementException("part_requirement_not_found",
                        "The part requirement was not found in the active Shop.", 404);
                if (requirement.Status == "CANCELLED")
                    throw new ServicePartRequirementException("part_requirement_cancelled",
                        "Consumption cannot be reversed for a cancelled part requirement.", 409);

                var originalPreview = await dbContext.InventoryMovements.AsNoTracking()
                    .Where(movement =>
                        movement.Id == command.OriginalConsumptionMovementId &&
                        movement.CompanyId == companyId &&
                        movement.ShopId == shopId &&
                        movement.MovementKind == "SERVICE_CONSUMPTION" &&
                        movement.InventoryReservationLineId != null &&
                        dbContext.InventoryReservationLines.Any(line =>
                            line.Id == movement.InventoryReservationLineId &&
                            line.ServiceOrderId == order.Id &&
                            line.CompanyId == companyId &&
                            line.ShopId == shopId &&
                            line.ServiceOrderItemId == requirement.ServiceOrderItemId &&
                            line.ProductCatalogItemId == requirement.ProductCatalogItemId))
                    .Select(movement => new { movement.Id, movement.InventoryReservationLineId })
                    .SingleOrDefaultAsync(cancellationToken);
                if (originalPreview?.InventoryReservationLineId is not long lineId)
                    throw new ServicePartRequirementException("original_consumption_not_found",
                        "The original consumption movement was not found for this requirement and active Shop.", 404);

                var line = await dbContext.InventoryReservationLines
                    .FromSqlInterpolated($"""
                        SELECT * FROM inventory_reservation_line
                        WHERE id = {lineId}
                          AND service_order_id = {order.Id}
                          AND company_id = {companyId}
                          AND shop_id = {shopId}
                          AND service_order_item_id = {requirement.ServiceOrderItemId}
                          AND product_catalog_item_id = {requirement.ProductCatalogItemId}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (line is null)
                    throw new ServicePartRequirementException("reservation_line_not_found",
                        "The original consumption reservation line is no longer available in the active Shop.", 404);

                var original = await dbContext.InventoryMovements
                    .FromSqlInterpolated($"""
                        SELECT * FROM inventory_movement
                        WHERE id = {command.OriginalConsumptionMovementId}
                          AND company_id = {companyId}
                          AND shop_id = {shopId}
                          AND movement_kind = 'SERVICE_CONSUMPTION'
                          AND inventory_reservation_line_id = {line.Id}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (original is null || original.QuantityDelta >= 0)
                    throw new ServicePartRequirementException("original_consumption_not_found",
                        "The original consumption movement was not found for this requirement and active Shop.", 404);

                var reversedAlready = await dbContext.InventoryMovements
                    .Where(movement =>
                        movement.MovementKind == "SERVICE_CONSUMPTION_REVERSAL" &&
                        movement.ReversalOfInventoryMovementId == original.Id)
                    .Select(movement => (long)movement.QuantityDelta)
                    .SumAsync(cancellationToken);
                var originalQuantity = -(long)original.QuantityDelta;
                var remainingReversible = originalQuantity - reversedAlready;
                if (remainingReversible <= 0)
                    throw new ServicePartRequirementException("consumption_already_fully_reversed",
                        "The original consumption has already been fully reversed.", 409);
                if (command.Quantity > remainingReversible)
                    throw new ServicePartRequirementException("consumption_reversal_exceeds_remaining",
                        "The reversal quantity cannot exceed the unreversed remainder of the original consumption.", 422);

                var inventory = await dbContext.ShopInventories
                    .FromSqlInterpolated($"""
                        SELECT * FROM shop_inventory
                        WHERE id = {line.ShopInventoryId}
                          AND shop_id = {shopId}
                          AND company_id = {companyId}
                          AND product_catalog_item_id = {line.ProductCatalogItemId}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (inventory is null)
                    throw new ServicePartRequirementException("stock_unavailable",
                        "The original consumption inventory record could not be found in the active Shop.", 409);

                line.QuantityReversed = checked(line.QuantityReversed + command.Quantity);
                inventory.QuantityOnHand = checked(inventory.QuantityOnHand + command.Quantity);
                var reversal = new InventoryMovementRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    ProductCatalogItemId = line.ProductCatalogItemId,
                    ShopInventoryId = inventory.Id,
                    QuantityDelta = command.Quantity,
                    MovementKind = "SERVICE_CONSUMPTION_REVERSAL",
                    EmployeeId = actor.EmployeeId,
                    OccurredAt = now,
                    Reason = command.Reason.Trim(),
                    InventoryReservationLineId = line.Id,
                    ReversalOfInventoryMovementId = original.Id
                };
                dbContext.InventoryMovements.Add(reversal);
                await dbContext.SaveChangesAsync(cancellationToken);

                var activeReservedQuantity = line.QuantityReserved - line.QuantityConsumed +
                    line.QuantityReversed - line.QuantityReleased;
                var covered = await GetCoveredQuantityAsync(requirement, cancellationToken);
                var description = $"Reversed {command.Quantity} unit(s) from consumption movement {original.Id} for part requirement {requirement.Id}.";
                await AppendAuditAsync(
                    order,
                    actor,
                    "SERVICE_PART_CONSUMPTION_REVERSED",
                    "STOCK_CONSUMPTION_REVERSAL",
                    description,
                    new
                    {
                        requirementId = requirement.Id,
                        originalConsumptionMovementId = original.Id,
                        reversalMovementId = reversal.Id,
                        reservationLineId = line.Id,
                        productCatalogItemId = line.ProductCatalogItemId,
                        reversedQuantity = command.Quantity,
                        remainingReversibleQuantity = remainingReversible - command.Quantity,
                        activeReservedQuantity,
                        quantityOnHand = inventory.QuantityOnHand,
                        reason = command.Reason.Trim()
                    },
                    now,
                    cancellationToken);

                return new ServicePartRequirementResult(
                    requirement.Id.ToString(CultureInfo.InvariantCulture), requirement.Status,
                    requirement.RequiredQuantity, covered,
                    Math.Max(requirement.RequiredQuantity - covered, 0),
                    ReversedQuantity: command.Quantity,
                    OriginalConsumptionMovementId: original.Id.ToString(CultureInfo.InvariantCulture),
                    ReversalMovementId: reversal.Id.ToString(CultureInfo.InvariantCulture));
            }, command.IdempotencyKey, actor, cancellationToken);

    private async Task<ServicePartRequirementResult> ExecuteAsync(
        long serviceOrderId,
        string operationCode,
        object request,
        int responseStatus,
        Func<ServiceOrderRecord, long, long, DateTime, Task<ServicePartRequirementResult>> operation,
        Guid idempotencyKey,
        ValidatedEmployee actor,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var scopeValid = await dbContext.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                await dbContext.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (!scopeValid)
                throw new ServicePartRequirementException("shop_session_required",
                    "The active ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(request);
            var claim = await ClaimIdempotencyAsync(shopId, serviceOrderId, operationCode, idempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyClaim.Replay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<ServicePartRequirementResult>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored part requirement response is invalid.");
            }

            var order = await dbContext.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {serviceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (order is null)
                throw new ServicePartRequirementException("service_order_not_found",
                    "The ServiceOrder was not found in the active Shop.", 404);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var result = await operation(order, companyId, shopId, now);
            var response = JsonSerializer.Serialize(result, JsonOptions);
            await CompleteIdempotencyAsync(shopId, serviceOrderId, operationCode,
                idempotencyKey, response, responseStatus, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (ServicePartRequirementException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new ServicePartRequirementException("stock_operation_conflict",
                "The ServiceOrder or stock is being changed by another request. Retry with the same Idempotency-Key.",
                409, innerException: exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<ServicePartRequirementRecord?> LoadRequirementForUpdateAsync(
        long requirementId,
        long serviceOrderId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken) =>
        await dbContext.ServicePartRequirements
            .FromSqlInterpolated($"""
                SELECT * FROM service_part_requirement
                WHERE id = {requirementId}
                  AND service_order_id = {serviceOrderId}
                  AND company_id = {companyId}
                  AND shop_id = {shopId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<int> GetCoveredQuantityAsync(
        ServicePartRequirementRecord requirement,
        CancellationToken cancellationToken) =>
        dbContext.InventoryReservationLines
            .Where(line => line.ServiceOrderItemId == requirement.ServiceOrderItemId &&
                           line.ServiceOrderId == requirement.ServiceOrderId &&
                           line.CompanyId == requirement.CompanyId &&
                           line.ShopId == requirement.ShopId)
            .Select(line => line.QuantityReserved - line.QuantityReleased)
            .SumAsync(cancellationToken);

    private async Task AppendAuditAsync(
        ServiceOrderRecord order,
        ValidatedEmployee actor,
        string eventType,
        string historyEntryType,
        string description,
        object payload,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var orderEvent = new ServiceOrderEventRecord
        {
            CompanyId = order.CompanyId,
            ServiceOrderId = order.Id,
            ShopId = order.ShopId,
            EmployeeId = actor.EmployeeId,
            EventType = eventType,
            Description = description,
            PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
            OccurredAt = now
        };
        dbContext.ServiceOrderEvents.Add(orderEvent);
        await dbContext.SaveChangesAsync(cancellationToken);
        historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
            order.CompanyId, order.Id, order.ShopId, actor.EmployeeId,
            actor.EmployeeNameSnapshot, historyEntryType, description, now,
            new ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static void EnsureEditableStatus(ServiceOrderRecord order)
    {
        if (order.Status is not ("CREATED" or "IN_PROGRESS" or "AWAITING_PARTS"))
            throw new ServicePartRequirementException("service_order_status_conflict",
                "Part requirements and reservations can only be changed while the ServiceOrder is CREATED, IN_PROGRESS or AWAITING_PARTS.",
                409);
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        long serviceOrderId,
        string operationCode,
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
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, requestHash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaim.Claimed();

        var existing = await LoadExistingIdempotencyAsync(
            shopId, serviceOrderId, operationCode, key, cancellationToken);
        if (existing is null)
            throw new InvalidOperationException("The idempotency claim could not be acquired or loaded.");
        if (existing.ExpiresAt is DateTime expiresAt && expiresAt <= timeProvider.GetUtcNow().UtcDateTime)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, existing.Id);
            AddParameter(delete, "now", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, serviceOrderId, operationCode, key, requestHash, cancellationToken);
        }
        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            throw new ServicePartRequirementException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different request.", 409);
        if (existing.ResponseStatus is not int status || existing.ResponseBody is null)
            throw new ServicePartRequirementException("idempotency_request_in_progress",
                "The request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyClaim.Replay(status, existing.ResponseBody);
    }

    private async Task<ExistingIdempotency?> LoadExistingIdempotencyAsync(
        long shopId,
        long serviceOrderId,
        string operationCode,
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
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new ExistingIdempotency(reader.GetInt64(0), reader.GetString(1).Trim(),
            reader.IsDBNull(2) ? null : reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc));
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        long serviceOrderId,
        string operationCode,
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
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The part requirement idempotency claim could not be completed.");
    }

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record ExistingIdempotency(
        long Id, string RequestHash, int? ResponseStatus, string? ResponseBody, DateTime? ExpiresAt);

    private abstract record IdempotencyClaim
    {
        public sealed record Claimed : IdempotencyClaim;
        public sealed record Replay(int ResponseStatus, string ResponseBody) : IdempotencyClaim;
    }
}
