# STOCK-02 extension — Sale-linked reservations

**Status:** TECHNICAL DESIGN — implementation pending  
**Branch:** `phase4/service-order-creation-ui`  
**Related:** `specs/04-features/sales.md`, `specs/02-architecture/stock-and-refurbishment.md`

## 1. Objective

Extend the existing quantity-tracked inventory reservation aggregate so one reservation can belong to exactly one source aggregate:

- `ServiceOrder`, with a source `ServiceOrderItem`; or
- `Sale`, with a source `SaleItem`.

This is an extension of STOCK-02, not a second reservation subsystem. Both source types must share `inventory_reservation`, `inventory_reservation_line`, `shop_inventory.quantity_reserved`, and `inventory_movement`.

Serialized refurbished units remain outside this quantity-tracked reservation path and continue to use exact `RefurbishedUnit` identity and lifecycle.

## 2. Existing implementation constraints

The current STOCK-02 schema is ServiceOrder-specific:

- `inventory_reservation.service_order_id` is required and forms the owner scope.
- `inventory_reservation_line.service_order_item_id` is required and forms the source-line scope.
- Header and line foreign keys are composite and Company/Shop scoped.
- PostgreSQL triggers enforce owner-Shop consistency, source-line eligibility and quantity caps, row locking, reserved-counter reconciliation, reservation status reconciliation, and equality between consumed quantities and linked consumption movements.
- The movement ledger currently names the service consumption movement kinds explicitly.

Do not weaken or remove these constraints while adding Sale support. Existing ServiceOrder reservations must remain valid and their history must not be rewritten.

## 3. Target ownership model

Each reservation header stores exactly one owner reference:

- `service_order_id` XOR `sale_id`; both cannot be null or non-null.

Each reservation line stores exactly one source line reference:

- `service_order_item_id` XOR `sale_item_id`; both cannot be null or non-null.

Each header and line must carry the same Company and Shop scope. The source line must belong to the header's owner and reference the same quantity-tracked Product as the reservation line. The owner must belong to the reservation Shop at reservation creation time.

Prefer concrete nullable FKs and XOR check constraints over polymorphic free-form resource IDs. Where composite foreign keys cannot enforce the XOR relationship by themselves because nullable columns bypass PostgreSQL MATCH SIMPLE checks, add explicit trigger validation. Keep all source identity immutable after reservation creation.

## 4. Sale-specific invariants

- A Sale reservation can only target an active Sale in the current Shop and Company.
- A Sale source line must be a Product line; Service lines cannot reserve stock.
- The source `SaleItem` must reference the same Product catalogue item as the reservation line.
- `quantity_requested` and `quantity_reserved` are positive integers, and the total committed reserved/consumed quantity for a SaleItem cannot exceed its immutable SaleItem quantity.
- A reservation action may reserve only currently positive available quantity. Partial reservation is allowed according to the existing STOCK-02 allocation contract.
- Creating a Sale still creates no reservation or stock movement.
- Reserving/releasing a Sale line changes only the shared reserved counter; it does not change on-hand quantity.
- Reservation creation and release require a fresh employee credential challenge, derive Company/Shop from ShopSession, and are idempotent and employee-attributed.
- Sale full-settlement stock consumption is implemented separately by FIN-01/STOCK-05. It consumes active Sale reservations first in the same transaction as final payment settlement.

## 5. Shared ledger invariants

- Do not create Sale-specific reservation tables, counters, or movement ledgers.
- Preserve `shop_inventory.quantity_reserved = SUM(active reservation-line quantity)` under deferred reconciliation.
- Preserve append-only reservation headers/lines and monotonic consumed/released counters.
- Preserve row-level locking on both the source line and ShopInventory row before checking caps/availability.
- A reservation line can be consumed or released only within its remaining active quantity.
- Existing service consumption and reversal movements continue to reconcile with ServiceOrder reservation lines.
- Extend movement-kind constraints and deferred consumption reconciliation only when the Sale consumption command is implemented; do not introduce a movement kind without an owning command.

## 6. Migration strategy

Use an additive migration:

1. Add nullable `sale_id` to `inventory_reservation`; make `service_order_id` nullable without changing existing values.
2. Add a composite Sale owner FK and supporting alternate key; retain the existing ServiceOrder owner FK.
3. Add the XOR owner check and update header uniqueness/indexes without changing existing reservation IDs.
4. Add nullable `sale_item_id` to `inventory_reservation_line`; make `service_order_item_id` nullable without changing existing values.
5. Add a composite SaleItem source FK and required SaleItem alternate key; retain the existing ServiceOrderItem source FK.
6. Add the XOR source check and update the line-to-header owner-scope validation.
7. Replace only the reservation triggers/functions whose owner/source assumptions need branching. Preserve counter, status and movement reconciliation semantics.
8. Update EF entities, configurations, DbContext model snapshot and PostgreSQL integration tests.
9. Verify migration from the full prior migration chain, including a schema containing existing ServiceOrder reservations, and verify rollback does not delete or mutate pre-existing stock data.

The migration must not fabricate Sale reservations for existing sales. Migration `20261215030000_ExtendInventoryReservationsToSales` adds the Sale/SaleItem source relationships additively; PostgreSQL integration tests verify existing ServiceOrder reservation history survives the upgrade and rollback is blocked when Sale reservations exist.

## 7. Acceptance criteria

- [x] Existing ServiceOrder reservation creation, partial reserve, release, consumption, reversal and concurrency tests continue to pass unchanged.
- [ ] A Sale reservation can be created against a Product SaleItem in the same Company and Shop.
- [ ] Sale Service lines, cross-Company SaleItems, cross-Shop Sales, mismatched catalogue products and inactive/cancelled Sales are rejected.
- [ ] SaleItem quantity cannot be over-reserved across multiple reservation records.
- [ ] Concurrent Sale reservations cannot exceed ShopInventory availability or SaleItem quantity.
- [ ] Sale reservations update the existing ShopInventory reserved counter and are included in the same deferred reconciliation.
- [ ] Reservation headers/lines remain immutable in identity/source fields and append-only.
- [ ] Sale creation remains free of implicit reservations and stock movements.
- [ ] Existing inventory movement and ServiceOrder consumption reconciliation remains intact.
- [ ] PostgreSQL migration tests prove existing ServiceOrder reservation data survives the upgrade.

## 8. Out of scope

- Payment posting, partial/full settlement and Sale balance.
- Sale stock consumption at full settlement.
- Sale delivery and cancellation commands.
- Refunds, physical returns and inspection.
- Serialized refurbished-unit reservations.
- Reservation expiration.
