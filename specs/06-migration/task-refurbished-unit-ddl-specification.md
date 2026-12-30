# DATA-05 — Refurbished serialized-unit DDL specification

**Status:** DDL specification draft — not an approved migration or deployment instruction.  
**Branch:** phase4/service-order-workspace-improvements  
**Depends on:** task-refurbished-unit-physical-model-review.md, DATA-05 architecture review, FIN-01 refund/cancellation gates, STOCK-05 serialized transfer behavior, and legal approval of customer-facing guarantee terms.

## 1. Scope and invariants

This specification translates the candidate design into an ordered PostgreSQL/EF Core implementation contract. It does not authorize migrations or production DDL.

- One refurbished_unit row represents one physical device.
- catalog_item remains the only Product identity. A serialized unit must reference a same-Company PRODUCT with inventory_tracking_mode = SERIALIZED_UNIT.
- Quantity-tracked shop_inventory, inventory_reservation_line, inventory_movement, stock_transfer_line and stock_return_line retain their existing quantity semantics.
- Serialized reservations, transfers and returns use separate exact-unit child tables attached to the existing STOCK aggregate headers.
- SaleItem, FIN-01 and existing Sale aggregates remain authoritative. No second sale, payment, refund or quantity ledger is introduced.
- All tenant relationships use Company-scoped composite keys/FKs. All protected state changes use fresh employee credential validation at the application boundary.
- PostgreSQL 16 is the source of truth for uniqueness, constraints, trigger behavior, row locks and concurrency.

## 2. Migration sequence and dependency graph

The latest existing migration in this branch is 20261222180000_AddCorrectiveStockTransferReconciliation. The next migration IDs must be assigned only after DATA-05 approval and a fresh check of the current migration chain.

| Order | Migration responsibility                                                                          | Required dependencies                                           |
| ----- | ------------------------------------------------------------------------------------------------- | --------------------------------------------------------------- |
| 1     | Add serialized catalogue discriminator and candidate key                                          | Existing catalog_item and quantity eligibility migration        |
| 2     | Add Company asset-code counter, condition grade and refurbished_unit core                         | Company, Shop, Employee, ProductCategory/catalog_item           |
| 3     | Add REF attribute definitions/values, inspection, accessory, image and typed history tables       | RefurbishedUnit core, stored_image                              |
| 4     | Add SaleItem unit FK, sale-ownership claims, handover and warranty                                | Sale/SaleItem, Employee, Shop, RefurbishedUnit                  |
| 5     | Add exact-unit reservation child lines and dual-family reservation reconciliation                 | InventoryReservation, Sale/SaleItem, RefurbishedUnit            |
| 6     | Add exact-unit transfer child lines, unit discrepancy evidence and transfer header reconciliation | StockTransfer, Shop, RefurbishedUnit                            |
| 7     | Add exact-unit return child lines and serialized-only return validation                           | StockReturn, Sale/SaleItem, RefurbishedUnit, handover/ownership |
| 8     | Add final deferred integrity and PostgreSQL concurrency test coverage                             | All prior steps                                                 |

Do not bundle unrelated STOCK/FIN changes into REF migrations. Keep each migration additive and independently reversible where data-loss-free rollback is possible; where rollback would destroy lifecycle evidence, use a forward corrective migration rather than deleting records.

## 3. Catalogue eligibility

Add catalog_item.is_serialized_unit_product BOOLEAN NOT NULL DEFAULT FALSE.

- Backfill from kind = PRODUCT AND inventory_tracking_mode = SERIALIZED_UNIT.
- Add a CHECK requiring exact equivalence to that predicate.
- Add alternate key (id, company_id, is_serialized_unit_product).
- Keep the existing is_quantity_tracked_product key and check unchanged; enforce mutual exclusivity.
- Add an immutable-eligibility trigger. Once a RefurbishedUnit or exact-unit reservation/transfer/return/SaleItem references a catalogue row, its tracking mode cannot change.
- EF Core maps the flag as database-maintained, mirroring the existing quantity discriminator pattern.

## 4. Core physical unit

### 4.1 Asset-code counter

refurbished_unit_asset_code_counter:

- company_id BIGINT PRIMARY KEY REFERENCES company(id) ON DELETE RESTRICT
- next_number BIGINT NOT NULL CHECK (next_number > 0)

Seed one counter row per Company with next_number = 1. Allocate by atomic row update with RETURNING in the same transaction as unit registration. The database produces refurb- plus six-digit zero padding; values above six digits are not truncated. Client-provided asset codes are rejected. A committed number is never reused.

### 4.2 refurbished_unit

Required columns:

- id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY
- company_id BIGINT NOT NULL
- product_catalog_item_id BIGINT NOT NULL
- is_serialized_unit_product BOOLEAN NOT NULL DEFAULT TRUE CHECK (is_serialized_unit_product = TRUE)
- current_shop_id BIGINT NULL
- asset_code VARCHAR(32) NOT NULL
- manufacturer_name_normalized VARCHAR(160) NULL
- serial_number_normalized VARCHAR(160) NULL
- brand VARCHAR(160) NOT NULL, model VARCHAR(160) NOT NULL
- acquisition_source VARCHAR(200) NULL, acquisition_reference TEXT NULL, acquisition_notes TEXT NULL
- condition_grade_id BIGINT NOT NULL
- functional_test_status VARCHAR(24) NOT NULL DEFAULT 'NOT_TESTED'
- status VARCHAR(24) NOT NULL DEFAULT 'AVAILABLE'
- description TEXT NULL, known_cosmetic_defects TEXT NULL
- acquisition_date DATE NOT NULL
- acquisition_cost NUMERIC(19,2) NOT NULL CHECK (acquisition_cost >= 0)
- sale_price NUMERIC(19,2) NOT NULL CHECK (sale_price >= 0)
- created_at TIMESTAMPTZ NOT NULL, updated_at TIMESTAMPTZ NOT NULL, optional optimistic version BIGINT NOT NULL DEFAULT 1

Candidate keys:

- UNIQUE (id, company_id)
- UNIQUE (id, company_id, product_catalog_item_id)

Foreign keys:

- (product_catalog_item_id, company_id, is_serialized_unit_product) -> catalog_item(id, company_id, is_serialized_unit_product)
- (current_shop_id, company_id) -> shop(id, company_id)
- (condition_grade_id, company_id) -> refurbished_condition_grade(id, company_id)

Indexes/checks:

- UNIQUE (company_id, asset_code)
- Partial unique (company_id, manufacturer_name_normalized, serial_number_normalized) where both normalized values are non-null and non-empty.
- Status allowlist: AVAILABLE, RESERVED, IN_TRANSIT, SOLD, QUARANTINED, DISPOSED. Functional-test allowlist: NOT_TESTED, IN_PROGRESS, PASSED, FAILED. Cosmetic grade is seeded per Company with A/B/C; the grade and functional result remain independent.
- Asset-code format check requires lowercase prefix refurb- and at least six zero-padded digits. Normalized serial fields, when populated, must not be blank.
- Current-Shop check: required for AVAILABLE/RESERVED/QUARANTINED; NULL for IN_TRANSIT/SOLD/DISPOSED.
- Grade is independent of functional-test status.
- Initial AVAILABLE registration is permitted without an inspection row. Subsequent mandatory FAIL/NOT_TESTED inspection results cannot leave a unit AVAILABLE.

## 5. Exact-unit sale lifecycle

### 5.1 SaleItem

Add nullable sale_item.refurbished_unit_id.

- Composite FK (refurbished_unit_id, company_id, catalog_item_id) -> refurbished_unit(id, company_id, product_catalog_item_id).
- CHECK: when non-null, item_kind_snapshot = PRODUCT AND quantity = 1.
- Add candidate key (id, sale_id, company_id, refurbished_unit_id).
- Do not unique-index refurbished_unit_id globally; cancelled and returned SaleItems remain historical and a unit may be resold after explicit RESTOCK.

### 5.2 refurbished_unit_sale_ownership

Columns: id, company_id, refurbished_unit_id, sale_item_id, status, claimed_at, release actor/time/reason, completion time, return actor/time/reference.

- Status allowlist: ACTIVE, COMPLETED, RELEASED, RETURNED.
- Unique (sale_item_id, company_id).
- Composite FKs to unit and exact SaleItem/unit pair.
- Partial unique refurbished_unit_id where status IN (ACTIVE, COMPLETED).
- SaleItem may exist unreserved with no ownership claim. Create ACTIVE claim only in successful explicit reservation transaction.
- Pre-handover cancellation with no settled payment and successful reservation release changes claim to RELEASED.
- Handover changes claim to COMPLETED.
- Physical return changes claim to RETURNED and unit to QUARANTINED. RETURNED claims remain historical and do not block a later Sale after passing inspection and explicit RESTOCK.

### 5.3 refurbished_unit_handover

One immutable row per refurbished SaleItem delivered:

- id, company_id, sale_id, sale_item_id, refurbished_unit_id, shop_id, employee_id, receiver_name VARCHAR(160) NOT NULL, handed_over_at TIMESTAMPTZ, optional notes.
- Unique sale_item_id.
- Composite FKs prove exact Sale/SaleItem/unit/Shop/Employee Company scope.
- Insert atomically with existing whole-Sale delivery. Current SALES does not support per-SaleItem partial delivery; do not implement partial handover in this scope.
- One transaction per delivery: Sale row lock; affected unit rows in ascending ID order; exact reservation/ownership rows; insert handover evidence; consume unit reservations; complete ownership claims; set units SOLD/current_shop_id NULL; create guarantees.

### 5.4 refurbished_unit_warranty

- Columns: id, company_id, refurbished_unit_id, sale_item_id, handover_id, shop_id, warranty_type, duration_months, starts_at, expires_at, terms_snapshot, status.
- Unique sale_item_id and unique handover_id.
- Composite FKs prove SaleItem and handover refer to the same unit and Company.
- Do not make unit_id globally unique: legitimate resale after return/restock creates a new SaleItem/handover/guarantee.
- Immutable after insert. Start time equals actual handover timestamp; 12-calendar-month term. Legal wording remains a separate launch gate.

## 6. Exact-unit reservation

### inventory_reservation_unit_line

Columns: id, reservation_id, company_id, shop_id, sale_id, sale_item_id, refurbished_unit_id, status, created_at, and optional release/consume actor/time/reason.

- Sale-only in REF-01; no ServiceOrderItem source.
- One row equals one physical unit; no quantity counters and no ShopInventory FK.
- Status ACTIVE/CONSUMED/RELEASED.
- Composite FKs to reservation header, Sale, exact SaleItem/unit, unit, Shop and Employee.
- Partial unique unit index where status = ACTIVE.
- Lock order: Sale first, then RefurbishedUnit, then reservation header/line and ownership claim. Multiple units lock by ascending unit ID.
- Sale payment settlement leaves unit RESERVED and reservation ACTIVE. Only successful physical handover consumes it. Pre-handover cancellation releases it if FIN rules permit.
- Extend refresh_inventory_reservation_status and deferred assert_inventory_reservation_status to aggregate both quantity and exact-unit line families. Existing ShopInventory reserved-counter reconciliation remains quantity-only.

## 7. Exact-unit transfer

### stock_transfer_unit_line

Columns: id, transfer_id, company_id, source_shop_id, destination_shop_id, refurbished_unit_id, status, received condition and actor/time evidence.

- Status DRAFT/DISPATCHED/RECEIVED/CANCELLED.
- One exact unit per row; no quantity, partial receipt or split.
- Composite FK to transfer header and both Shops, plus Company-safe unit FK.
- Partial unique unit index where status = DISPATCHED.
- Lock order matches existing STOCK repositories: transfer header first, unit rows ascending ID, exact-unit lines.
- Dispatch requires AVAILABLE at origin, no active reservation/ownership; set IN_TRANSIT/current_shop_id NULL atomically.
- Receipt verifies asset identity and destination; set current Shop to destination and status AVAILABLE or QUARANTINED.
- Before destination receipt, origin-Shop employee may cancel with fresh credentials/reason; set unit AVAILABLE at origin and line CANCELLED atomically. No cancellation after receipt.
- Extend parent transfer status with CLOSED_WITH_CANCELLATIONS when all lines are resolved and at least one serialized line was cancelled after dispatch. Keep quantity-line partial-receipt rules unchanged.

### stock_transfer_unit_discrepancy

Columns: id, transfer_id, stock_transfer_unit_line_id, company_id, discrepancy_type, expected/observed identity and condition snapshots, reason, notes/evidence, reporting actor/time, status, resolution actor/time/reason.

- Type allowlist IDENTITY_MISMATCH/CONDITION/DAMAGED/OTHER.
- Append-only report facts; one controlled resolution; no deletion/reopen.
- OPEN identity mismatch blocks receipt. Condition/damage must be recorded before receipt; a non-saleable unit may be received only into QUARANTINED.
- Existing quantity stock_transfer_discrepancy remains unchanged.

## 8. Exact-unit physical return

### stock_return_unit_line

Columns: id, stock_return_id, company_id, shop_id, sale_id, sale_item_id, refurbished_unit_id, returned_at, receiving employee, reason, observed condition, inspection/disposition state and evidence.

- Exact original SaleItem/unit pair; unique SaleItem for one physical return per sold lifecycle.
- Composite FKs to return header, Sale, exact SaleItem/unit, Shop and employees.
- Receipt locks Sale, SaleItem and unit in the documented order; writes immutable receipt evidence, transitions unit SOLD -> QUARANTINED, and ownership claim COMPLETED -> RETURNED.
- Explicit passing inspection and RESTOCK are required before unit returns to AVAILABLE.
- Serialized-only StockReturn header may omit refund transaction; physical receipt is independent of FIN-01. If a refund exists, optional same-Sale FK may be recorded. No refund amount or allocation in STOCK.
- Enforce a return header contains quantity lines XOR serialized unit lines. Existing quantity-only return refund prerequisite remains unchanged.

## 9. Trigger/function contract

Implement and test the following database-owned responsibilities:

1. Catalogue discriminator derivation, exact check and immutable eligibility.
2. Company asset-code allocation and client-field rejection.
3. RefurbishedUnit status/current-Shop transition validation and deferred reconciliation with reservation/transfer/ownership/handover/return/disposal evidence.
4. Exact reservation source/target validation, Sale-first/unit-second locking, active uniqueness and combined header status aggregation.
5. Sale ownership claim transitions ACTIVE -> COMPLETED/RELEASED/RETURNED and single current-owner partial uniqueness.
6. Handover/guarantee exact identity, immutability and atomicity checks.
7. Exact transfer dispatch/receipt/cancel and header status reconciliation across quantity and serialized child lines.
8. Exact transfer discrepancy append-only evidence and identity-mismatch receipt gate.
9. Exact return source/unit match, return-header line-family XOR, refund independence and quarantine/restock transition.
10. Append-only enforcement for inspection, handover, cost/price history, REF-owned unit events, transfer/return evidence and guarantee terms. REF-owned unit events must not contain polymorphic aggregate IDs or duplicate authoritative STOCK/SALES/FIN events.

Do not use a partial-index predicate that depends on a parent-table status via join. Store the line lifecycle discriminator on the child and update it transactionally. Use deferred constraint triggers for cross-table invariants that cannot be expressed as ordinary CHECK/FK constraints.

## 10. EF Core mapping requirements

- Add explicit entity/configuration classes for each new table; use the existing IEntityTypeConfiguration<T> conventions.
- Map every candidate key/alternate key and composite FK explicitly, with stable constraint names.
- Keep the quantity-stock entities/configurations unchanged except for reservation and transfer/return parent aggregate reconciliation where necessary.
- Map the database-maintained catalogue discriminator as generated-on-add/update as appropriate; the RefurbishedUnit's constant-TRUE eligibility marker is database-controlled and cannot be changed by application code.
- Use restrictive delete behavior for physical unit, SaleItem, handover, guarantee, reservation, transfer, return and audit relationships. RefurbishedUnit has no physical delete path.
- Add model snapshot changes only through approved EF migrations. Do not manually edit the snapshot independently of migrations.

## 11. Required PostgreSQL integration tests

Use independent PostgreSQL 16 connections and real transactions. EF InMemory/SQLite are insufficient.

- Tenant-safe FK rejection for cross-Company Product, Shop, Employee, SaleItem, reservation, transfer, return, handover and guarantee references.
- Asset-code concurrency and non-reuse.
- Concurrent unit reservation; reservation vs transfer dispatch; Sale cancellation vs reservation; handover vs transfer/return; two transfer dispatches; two return receipts.
- Sale delivery excludes serialized SaleItems from quantity movement checks but requires valid active exact-unit reservations and ownership claims.
- Payment settlement alone does not mark unit SOLD or consume its reservation.
- Sale cancellation releases unit reservation/claim only when no settled payments exist.
- Returned/restocked unit can be sold again; historical ownership claims and prior guarantees remain intact.
- Transfer cancellation before receipt; rejection after receipt; identity mismatch blocks receipt; condition discrepancy quarantines.
- Serialized-only physical return without refund; quantity-only refund prerequisite unchanged; mixed return line families rejected.
- Deferred reservation/transfer/return header reconciliation includes both line families and rejects empty or unresolved terminal headers.
- Migration replay from the latest existing database state and from an empty database; verify the quantity-stock baseline remains unchanged.

## 12. Explicit non-authorization

This document is a migration-ready design specification only. It does not authorize production DDL, EF Core implementation, migration generation, data conversion, deployment, PR or merge. Those steps require explicit DATA-05 design approval and satisfaction of the independent FIN-01, STOCK-05 and legal gates.

## 13. Compatibility confirmation against current EF Core model snapshot

Reviewed PcHouseStoreDbContextModelSnapshot.cs on this branch. It confirms:

- catalog_item currently persists is_quantity_tracked_product and its Company-scoped alternate key; no serialized discriminator or serialized candidate key exists yet.
- inventory_reservation_line currently requires ShopInventoryId and the quantity counters; its model snapshot has only the SaleItem/ServiceOrderItem source FKs and quantity constraints.
- sale_item currently has the existing stock-source alternate key and no refurbished_unit_id.
- stock_return_line currently requires ProductCatalogItemId and QuantityReceived and has only quantity source FKs.
- the snapshot has no RefurbishedUnit, exact-unit reservation, transfer, return, ownership, handover or guarantee entities yet.

This matches the source-level compatibility findings in task-refurbished-unit-physical-model-review.md. The first EF migration must introduce these entities and keys without modifying the existing quantity-only meaning of those rows. Do not manually edit the snapshot; generate it only through approved EF migrations.

### Required Sale delivery API extension

The current SaleDeliveryCommand accepts SaleId, employee credentials and Idempotency-Key only. REF-01 requires the employee to record the name of the person physically receiving the device. Extend the existing whole-Sale delivery request with a required trimmed receiver_name (required, trimmed, 1–160 characters) and persist it on each refurbished_unit_handover row created by that delivery. One whole-Sale handover uses one receiver name for all refurbished units on that Sale. Do not infer the receiver name from the customer record; the person collecting may differ. The existing fresh employee challenge, full-settlement validation and idempotency behavior remain unchanged.
