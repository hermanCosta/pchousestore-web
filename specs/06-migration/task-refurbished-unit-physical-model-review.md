# DATA-05 — Refurbished physical-unit model review

**Status:** DESIGN REVIEW — no production DDL or migration is authorized by this document.  
**Branch:** `phase4/service-order-workspace-improvements`  
**Related:** `specs/04-features/refurbished-inventory-and-sales.md`, `specs/02-architecture/database-model.md`, `specs/02-architecture/domain-model.md`, `specs/02-architecture/stock-and-refurbishment.md`.

## 1. Purpose and boundary

Review the physical persistence requirements for REF-01 before implementation. Preserve the approved product rules and reuse the existing Company, Shop, Product/CatalogItem, Sale/SaleItem, FIN-01 and STOCK aggregates. This review is a gap register and candidate design direction, not an approval to generate migrations.

## 2. Existing model baseline

The current relational model already describes the core tables:

- `refurbished_unit`: one physical unit, Product reference, current Shop, Company-unique asset code, optional normalized manufacturer/serial identity, grade, functional status, lifecycle status, acquisition date/cost and sale price.
- `refurbished_unit_attribute_value`: typed category-specific attributes.
- `refurbished_unit_inspection`: append-only inspection snapshot.
- `refurbished_unit_image` and `stored_image`: private PostgreSQL-backed image evidence.
- `refurbished_unit_warranty`: commercial guarantee linked to unit and SaleItem.
- `inventory_reservation_unit_line`: exact serialized-unit reservation child of the shared reservation header.
- `inventory_movement` remains quantity-only; serialized lifecycle does not create artificial ±1 movements.
- `stock_transfer_unit_line` and `stock_return_unit_line`: exact-unit transfer and return children of the shared STOCK headers.
- `sale_item.refurbished_unit_id`: exact unit sold.

These existing concepts remain the target baseline; REF-01 must not introduce a second inventory, sale, reservation, movement or payment ledger.

## 3. Gaps requiring DATA-05 resolution

### 3.1 Tenant-safe relationships and uniqueness

The physical design must explicitly provide and validate:

- Company-scoped candidate keys for `refurbished_unit`, including `(id, company_id)`.
- Composite foreign keys proving that the referenced Product is a Product in the same Company and uses `SERIALIZED_UNIT` tracking.
- Composite foreign keys proving that `current_shop_id`, grade, attributes, employee attribution, SaleItem, transfer, return and image ownership are Company-consistent.
- Company-wide unique `asset_code`, including DISPOSED units; allocation must be concurrency-safe and codes must never be reused.
- Company-wide uniqueness of normalized manufacturer + serial only when both components are populated. Rows with absent serial identity must not conflict through nullable unique-key behavior.
- At most one active reservation/transfer for a physical unit, enforced under concurrency at the database boundary.
- A unit can have at most one ACTIVE/COMPLETED sale-ownership claim at a time. Cancelled pre-handover and physically returned SaleItems remain historical; a new sale lifecycle is allowed only after valid release or physical return followed by explicit RESTOCK.

DATA-05 must choose concrete candidate keys, partial unique indexes and constraint/trigger behavior compatible with PostgreSQL and EF Core.

### 3.2 Initial registration versus inspection gate

The REF-01 SPEC explicitly permits initial registration directly into `AVAILABLE` based on the employee's registration assertion that the unit is fit for ordinary sale. Initial registration is not an inspection and must not fabricate a `PASSED` inspection record.

A later inspection that has mandatory `FAIL` or `NOT_TESTED` items must prevent or remove saleability and place the unit in `QUARANTINED` (or an explicitly authorized repair path). A subsequent passing inspection may support a later explicit transition back to `AVAILABLE`.

The physical model and constraints/triggers must distinguish initial registration from post-registration inspection transitions. Do not impose a universal `PASSED` inspection FK/existence requirement on initial registration.

### 3.3 Current Shop and serialized lifecycle

The existing table outline says `current_shop_id` is null when SOLD or IN_TRANSIT. DATA-05 must make the meaning precise:

- AVAILABLE, RESERVED and QUARANTINED units have exactly one current Shop.
- IN_TRANSIT units have no current Shop and must be linked to exactly one open transfer line with exact origin and destination Shops.
- SOLD and DISPOSED units have no operational current Shop; historical Shop attribution remains available through Sale, transfer and lifecycle evidence.
- Status and Shop changes must be atomic with the corresponding reservation, transfer, sale/handover, return/restock or disposal operation.
- A unit cannot be IN_TRANSIT in two transfers, RESERVED for two SaleItems, or SOLD while still actively reserved/transferring.

The state/Shop consistency matrix must be database-enforced, not left only to application validation.

### 3.4 Typed attributes and category definitions

Keep category-specific attributes data-driven. The physical design must enforce:

- Definition belongs to the same Company/category context as the unit's Product.
- One value per unit and definition.
- Exactly one typed value column is populated and it matches the definition's `data_type`.
- OPTION values belong to the definition's allowed values.
- Required attribute behavior is evaluated using the applicable category/form definition without making legacy-optional fields mandatory.
- Historical inspection and SaleItem snapshots are not rewritten when definitions or values change.

### 3.5 Inspection and checklist evidence

The existing JSON checklist snapshot is a candidate for preserving the exact checklist used at inspection. DATA-05 must define its validation and versioning contract, including:

- checklist definition/version and required-item configuration snapshot;
- stable item identifiers, result (`PASS`, `FAIL`, `NOT_TESTED`) and optional notes;
- employee, Shop and timestamp;
- immutable inspection history;
- explicit relationship between the latest inspection outcome and the unit's current functional/saleability state.

A mutable category checklist must never rewrite past inspection evidence.

### 3.6 Missing append-only operational history tables

REF-01 requires auditable corrections and historical consultation, but the current physical table inventory does not fully identify persistence for:

- unit registration and general field corrections (previous/new value, employee, timestamp, reason);
- acquisition-cost history, including initial value and corrections;
- sale-price history, including initial value and every change;
- accessory records and their INCLUDED/MISSING state;
- lifecycle events such as quarantine, reservation release, transfer state changes, handover, return/restock and disposal where not already owned by an authoritative STOCK/SALES/FIN event source.

DATA-05 must map each evidence type to its authoritative owning aggregate. Do not duplicate STOCK/SALES/FIN event ledgers. For REF-owned histories, use append-only records with tenant-safe FKs and immutable actor/time/reason/value snapshots. Current values may be projected on `refurbished_unit`, but historical facts must not be overwritten.

### 3.7 SaleItem snapshot and guarantee integrity

The physical design must guarantee:

- A refurbished SaleItem has exactly one `refurbished_unit_id`, quantity exactly one, and a Product identity matching that unit.
- A non-refurbished SaleItem cannot carry a refurbished unit reference.
- One unit cannot be linked to multiple ACTIVE/COMPLETED sale lifecycles concurrently; after a physical return and explicit RESTOCK, a later SaleItem may create a new ownership claim and guarantee.
- SaleItem snapshots preserve asset identity, brand/model, grade, defects, accessories, sale price and other customer disclosures independently of later unit edits.
- A guarantee is unique per SaleItem/handover lifecycle. Do not make `refurbished_unit_id` globally unique because a physically returned and restocked unit may be resold and receive a new guarantee.
- Guarantee starts only from the actual documented handover, with an immutable terms snapshot and dates.
- The guarantee and SaleItem references remain valid for historical consultation after unit status changes.

### 3.8 Images and storage

Reuse the shared `stored_image` BYTEA model and concrete `refurbished_unit_image` ownership. Enforce the approved per-unit maximum of 10 photos, per-image upload limit and supported actual image formats in the application/storage pipeline. Historical Sale/handover/complaint evidence must retain its original image version. Do not use public URLs or a polymorphic owner identifier.

### 3.9 Bulk import and export

Bulk import is an application workflow, not a persistent batch domain. Do not add an import-batch history table. Use the same unit registration command and invariants for each accepted row, with row-level atomicity, retry protection, a 500-data-row file limit, in-file duplicate detection and Company-wide uniqueness. The immediate operation result reports created, rejected and failed rows. Inventory export is a server-side filtered projection and does not require a separate persisted reporting ledger.

## 3.10 Candidate key, FK and concurrency strategy

This section narrows the relational approach for technical review. It is a candidate design, not approved DDL.

### Company and Product identity

- Use `refurbished_unit(id, company_id)` as a candidate key for every Company-scoped child reference.
- The Product identity in the implemented catalogue is `catalog_item`; do not create a parallel Product table. A unit must reference a same-Company `catalog_item` whose kind is PRODUCT and whose inventory tracking mode is SERIALIZED_UNIT.
- The existing quantity-stock discriminator only proves PRODUCT/QUANTITY eligibility. It does not prove SERIALIZED_UNIT eligibility. DATA-05 must add a separate persisted, non-null, database-enforced serialized eligibility discriminator (or an equivalent stable candidate key) on `catalog_item`. A composite FK from `refurbished_unit(product_catalog_item_id, company_id, is_serialized_unit_product)` must target that candidate key. The unit row stores a database-controlled constant-TRUE marker with a CHECK requiring TRUE, allowing the FK to prove serialized eligibility without a literal constant in the FK column list. The trigger/check must reject SERVICE and QUANTITY products. Keep the classification immutable once a unit or stock reference exists.
- Product category and unit Company must match through composite keys. ProductCategory must be Company-scoped in the physical model; avoid a simple FK that allows a cross-Company category.

### Shop and employee attribution

- `refurbished_unit(current_shop_id, company_id)` references the existing Shop candidate key `(id, company_id)` when current_shop_id is non-null.
- Every child carrying Company/Shop/Employee identifiers must use composite FKs to prove that all referenced records belong to the same Company. Where the event's historical Shop can differ from the unit's current Shop (for example, transfer history), reference the recorded Shop independently and do not force it to equal current_shop_id.
- Employee and grade references must expose Company-scoped candidate keys and use composite FKs. Do not rely on application-only tenant checks.

### Manufacturer serial uniqueness

Use a partial unique index over `(company_id, manufacturer_name_normalized, serial_number_normalized)` with predicate requiring both normalized values to be non-null and non-empty. Normalize consistently before persistence. This permits multiple units without a manufacturer serial while preventing duplicate populated manufacturer/serial pairs within the Company. Do not use a global serial-only unique index.

### Active reservation uniqueness

For each `inventory_reservation_unit_line`, one row represents exactly one physical unit and has no quantity counter. A partial unique index on `refurbished_unit_id` where line status = ACTIVE prevents two active holds. The trigger locks the Sale first and the unit second, validates exact SaleItem/unit/Product/Shop ownership, and keeps unit status RESERVED iff exactly one active unit reservation exists. Do not add a nullable unit ID to the quantity-oriented `inventory_reservation_line`.

Every reserve/release/consume command must lock the RefurbishedUnit row first, then relevant reservation/source rows in a single documented order. The database trigger must re-read and validate canonical state after obtaining the lock. A unit's status must agree with the active reservation: RESERVED iff exactly one active reservation line exists; all other statuses must have none.

### Active transfer uniqueness and in-transit state

A unique index on the transfer-line unit ID alone would incorrectly prohibit legitimate later transfers. The database must instead enforce at most one open transfer per unit. Because a partial index cannot predicate on the parent StockTransfer status through a join, options for DATA-05 are:

1. a persisted line-level open/active discriminator maintained and validated transactionally with the parent transfer; or
2. a trigger that locks the RefurbishedUnit and validates that no other open transfer line exists before dispatch.

The unit must be set to IN_TRANSIT and current_shop_id cleared atomically with dispatch; receipt sets the destination Shop and a permitted resulting status. Before destination receipt, an origin-Shop employee may cancel the dispatched transfer with a fresh credential challenge and reason; the unit returns to AVAILABLE at origin atomically and cancellation evidence is retained. Cancellation after destination receipt is prohibited. A dispatched transfer must not be considered closed while its exact unit has no accepted destination receipt or approved cancellation. The serialized-unit path must not inherit quantity partial-receipt semantics that allow a unit to be split.

### SaleItem and historical resale

Do not place a simple unique constraint on `sale_item.refurbished_unit_id`: a unit may have historical cancelled or returned SaleItems and later be legitimately sold again. Serialize reservation/cancellation/handover by locking the Sale first and then the RefurbishedUnit row; `refurbished_unit_sale_ownership` enforces one ACTIVE/COMPLETED lifecycle. A SaleItem may exist unreserved without an ownership claim; a claim is created only when the unit is explicitly reserved. A cancelled pre-handover claim becomes RELEASED; a physically returned claim becomes RETURNED, and resale is possible only after explicit RESTOCK.

A guarantee is unique per `sale_item_id`, and its composite Company-safe FK proves that the SaleItem references the same `refurbished_unit_id`. Do not make `refurbished_unit_id` globally unique on the warranty table: REF-01 permits a physically returned unit to pass inspection, be explicitly restocked and later be resold, creating a new SaleItem and a new 12-month guarantee for that later handover. Each guarantee is tied to one distinct SaleItem/handover lifecycle; no guarantee may be created at reservation or payment-only settlement.

### Unit lifecycle and current Shop matrix

| Status      | current_shop_id                                                                    | Active reservation | Open dispatched transfer | Sale/handover relationship                                                                                            |
| ----------- | ---------------------------------------------------------------------------------- | ------------------ | ------------------------ | --------------------------------------------------------------------------------------------------------------------- |
| AVAILABLE   | Required                                                                           | No                 | No                       | No reserved or handed-over SaleItem; any unreserved SaleItem association must follow the approved SALES creation flow |
| RESERVED    | Required                                                                           | Exactly one        | No                       | One eligible SaleItem reservation                                                                                     |
| IN_TRANSIT  | Null                                                                               | No                 | Exactly one              | No handover                                                                                                           |
| QUARANTINED | Required                                                                           | No                 | No                       | May have return provenance; not saleable                                                                              |
| SOLD        | Null                                                                               | No                 | No                       | One completed SaleItem/handover                                                                                       |
| DISPOSED    | Null after physical removal/disposal; preserve disposal Shop in immutable evidence | No                 | No                       | Terminal; no saleable ownership                                                                                       |

The table is the intended invariant. A transfer discrepancy or return must not create an ambiguous intermediate state. If an implementation needs additional internal transition states, document them and preserve the same externally observable guarantees.

### Concurrency and transaction proof

At minimum, PostgreSQL integration tests must use independent connections and transactions to prove:

- two concurrent reservation attempts for one unit: exactly one succeeds;
- reservation and transfer dispatch racing: exactly one succeeds;
- two transfer dispatches for one unit: exactly one succeeds;
- sale creation/reservation racing against another Sale: no duplicate active ownership;
- cancellation and a new sale racing: unit is not made available until cancellation and release commit;
- return receipt racing against other unit commands: unit enters QUARANTINED once and cannot be reserved/sold;
- concurrent asset-code allocation: no duplicate or reused code;
- concurrent manufacturer/serial registration: one insert succeeds and the other receives a deterministic duplicate conflict;
- handover retry: exactly one SOLD transition, handover evidence and guarantee.

Use PostgreSQL 16 integration tests; EF InMemory/SQLite are not substitutes for partial-index, FK, lock, trigger and transaction behavior.

## 4.1 Candidate persistence decomposition

The following is the recommended logical decomposition to close the identified gaps. Exact physical types, indexes, candidate keys and trigger implementation remain DATA-05 work.

| Candidate table / record                    | Purpose                                                                                                         | Key integrity requirements                                                                                                                                      |
| ------------------------------------------- | --------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `refurbished_unit_event`                    | Append-only unit registration, audited correction and lifecycle evidence not already owned by another aggregate | Unit + Company scope; actor employee; UTC timestamp; event type; reason; immutable before/after payload. Do not duplicate authoritative STOCK/SALES/FIN events. |
| `refurbished_unit_acquisition_cost_history` | Initial acquisition cost and later corrections                                                                  | Unit + Company scope; previous/new EUR amount; actor; timestamp; mandatory reason for corrections; append-only.                                                 |
| `refurbished_unit_sale_price_history`       | Initial sale price and each permitted price change                                                              | Unit + Company scope; previous/new EUR amount; actor; timestamp; mandatory reason for changes; append-only.                                                     |
| `refurbished_unit_accessory`                | Current accessory inventory for one physical unit                                                               | Unit + Company scope; predefined/custom label; INCLUDED/MISSING state; auditable edits. SaleItem stores immutable sale-time accessory snapshot.                 |
| `refurbished_unit_inspection`               | Existing append-only inspection evidence                                                                        | Preserve checklist version/configuration and typed item results; no update/delete of historical inspections.                                                    |
| `refurbished_unit_attribute_value`          | Current typed technical attributes                                                                              | One value per unit/definition; type and Company/category integrity; historical SaleItem/inspection snapshots remain independent.                                |

Avoid a generic JSON-only audit table as the sole source for acquisition cost and sale price history: those are first-class operational values with explicit query and history requirements. `refurbished_unit_event` stores REF-owned registration/correction/disposal facts only. The unit timeline is a read projection across REF, STOCK and SALES records; do not add generic polymorphic aggregate IDs or duplicate authoritative aggregate events.

The exact names may be aligned with repository naming conventions during DATA-05. These are candidate logical records, not migration-ready table definitions.

## 4. Recommended DATA-05 review sequence

1. Approve the Company/Shop/Product and serialized-unit key/FK strategy.
2. Approve the lifecycle state/Shop consistency matrix and exact-unit reservation/transfer constraints.
3. Approve inspection, category attribute and accessory persistence.
4. Approve append-only unit correction, acquisition-cost and sale-price history.
5. Approve SaleItem snapshot and one-to-one guarantee integrity.
6. Validate PostgreSQL indexes, partial unique constraints, triggers, concurrency and EF Core/Npgsql mappings with real PostgreSQL integration tests.
7. Only after the above review is approved, prepare additive migrations. Do not generate migrations as part of this review.

## 5. Explicit non-authorization

This document does not approve production DDL, EF Core implementation, database migrations, data conversion or deployment. Existing quantity-tracked STOCK migrations remain unchanged. REF-01 implementation remains gated by DATA-05 approval and the independent FIN-01, STOCK-05 and legal dependencies recorded in the migration backlog.

## 4.2 Compatibility review against implemented EF Core and migrations

**Evidence reviewed on the current branch:** CatalogueConfigurations.cs, InventoryConfigurations.cs, InventoryReservationConfigurations.cs, SalesConfigurations.cs, StockReturnConfigurations.cs, and migrations 20261213010000_AddQuantityTrackedShopInventory, 20261213020000_AddServiceOrderInventoryReservations, 20261215030000_ExtendInventoryReservationsToSales, 20261218040000_AddInterShopStockTransferPersistence, and 20261222150000_AddStockTransferDiscrepancyPersistence.

This is a source-level compatibility review. It does not claim that a fresh PostgreSQL migration chain or the latest model snapshot was executed in this step.

### Confirmed compatible foundations

- catalog_item is the actual Product/Service persistence root. Its current check constraint admits PRODUCT with QUANTITY or SERIALIZED_UNIT; is_quantity_tracked_product is a separate discriminator constrained to kind = PRODUCT AND inventory_tracking_mode = QUANTITY. The existing migration installs a trigger protecting quantity-stock eligibility from incompatible updates.
- catalog_item already exposes Company-scoped alternate keys (id, company_id) and (id, company_id, is_quantity_tracked_product). product_category and shop also expose Company-scoped keys used by composite FKs.
- shop_inventory is explicitly quantity-only: its check requires is_quantity_tracked_product = TRUE, and its Product FK targets the quantity eligibility key. It is not a suitable parent or balance row for serialized units.
- inventory_movement currently requires shop_inventory_id and non-zero integer quantity_delta; its movement-kind checks and source FKs describe quantity movements. Serialized-unit lifecycle events must not be forced into this ledger by inventing a quantity balance or fake ShopInventory row.
- inventory_reservation_line is currently quantity-stock-only. shop_inventory_id and product_catalog_item_id are required; quantity_requested, quantity_reserved and consumption/reversal/release counters are required; source_item_type is PRODUCT. Its source XOR is between ServiceOrderItem and SaleItem. It has no refurbished_unit_id and no exact-unit target.
- Reservation headers already use an owner XOR (ServiceOrder or Sale), and composite Company/Shop FKs. Reservation line FKs prove source item, Product, ShopInventory and Company identity. PostgreSQL trigger functions maintain counters, validate reservation state and protect reserved source-item identity. This is a strong pattern to extend additively, but current invariants cannot simply be reused as serialized-unit invariants.
- sale_item already exposes (id, sale_id, company_id, catalog_item_id, item_kind_snapshot) as an alternate key for stock-source references. Its current quantity check is quantity > 0; there is no serialized-unit identity column or quantity-equals-one rule.
- stock_transfer_line is quantity-only: is_quantity_tracked_product = TRUE, positive integer quantities and a Product eligibility FK to the quantity discriminator. Existing transfer headers and lines have Company-safe Shop/Product relationships, and discrepancy persistence references those quantity lines. Serialized transfers require an additive exact-unit path and must not reuse quantity partial-receipt semantics.
- stock_return_line is also quantity-oriented: it references SaleItem or ServiceOrderItem via XOR, Product, Shop and received quantity, with inspection/disposition state. It has no exact physical-unit reference. REF-01 return custody therefore needs an explicit serialized-unit path, while reusing FIN refund linkage and the existing return aggregate only where the schema can represent the exact unit without weakening current checks.

### Required corrections to the candidate design

1. **Serialized Product discriminator:** the proposed is_serialized_unit_product is compatible in principle with the existing quantity discriminator pattern, but the current catalogue check allows both tracking modes while only the quantity discriminator is persisted. DATA-05 must define the serialized discriminator's exact expression, migration/backfill and immutable-update trigger. It must prove kind = PRODUCT AND inventory_tracking_mode = SERIALIZED_UNIT, remain false for SERVICE and QUANTITY, and not make the two eligibility flags overlap.
2. **Do not attach serialized units to shop_inventory:** no ShopInventoryRecord row should be created for a serialized unit. Unit custody/current Shop belongs to refurbished_unit; exact-unit reservation and transfer are separate references with their own constraints.
3. **Reservation extension:** preserve the existing quantity reservation line unchanged. Add `inventory_reservation_unit_line` for Sale-only exact-unit reservations, with no quantity counter or ShopInventory FK, one unit per row, Company/Product/Shop/SaleItem composite FKs, Sale-first then unit locking and a partial unique active-unit index. Reservation header status reconciliation must aggregate both line families.
4. **Movement separation:** keep `inventory_movement` quantity-only and do not add fake `quantity_delta = -1/+1` rows for refurbished lifecycle. Transfer, handover, return and disposal use exact-unit child/evidence records in their owning aggregates and REF-owned unit history.
5. **Transfer extension:** preserve quantity `stock_transfer_line` unchanged and add `stock_transfer_unit_line`, one exact unit per row, with indivisible dispatch/receipt/cancellation, exact-unit uniqueness and parent-header status reconciliation. Add `stock_transfer_unit_discrepancy` for identity/condition evidence; keep quantity discrepancy arithmetic unchanged.
6. **Return extension:** preserve quantity `stock_return_line` and add `stock_return_unit_line` pairing the exact original SaleItem and unit. Receipt transitions the unit to QUARANTINED and the ownership claim to RETURNED exactly once; explicit passing inspection and RESTOCK are required before a later sale. Existing partial quantity split behavior remains quantity-only.
7. **Sale ownership:** current SaleItem has no refurbished_unit_id; add the direct unit FK and a separate `refurbished_unit_sale_ownership` projection. SaleItem's unit ID is not globally unique because cancelled and returned historical SaleItems must remain. Sale-first then unit-row locking plus a partial unique index on ACTIVE/COMPLETED ownership claims enforces one current sale lifecycle.
8. **Tenant safety:** the current EF model consistently uses composite (id, company_id) / Shop-scoped alternate keys for Customer, Product, Shop, Employee, Sale, and stock sources. Reuse that established mapping style for every REF child and exact-unit reference; do not regress to single-column FKs.

### Compatibility conclusion

The proposed REF-01 decomposition is compatible with the repository's architectural direction only as an **additive, parallel serialized-unit path**. The quantity-stock schema is not a reusable physical-unit ledger: shop_inventory, inventory_movement, current reservation lines, transfer lines and return lines all encode quantity semantics. The next DATA-05 task is to design exact-unit extensions across reservation, transfer, SaleItem and return, with explicit mode-specific constraints and migration ordering. No code or migration should be generated until that design is reviewed and DATA-05 is approved.

## 4.3 Proposed additive exact-unit schema decisions

The following design decisions are selected as the default technical direction for the next review pass. They deliberately isolate indivisible serialized-unit custody from the existing quantity-line schemas while reusing the existing aggregate headers and SaleItem/FIN relationships. They are design decisions for review, not authorization for DDL.

### Decision A — dedicated exact-unit child tables

Do not overload the current quantity-oriented line tables with nullable mode-dependent columns. Introduce dedicated exact-unit child tables:

- `inventory_reservation_unit_line`: one row for one RefurbishedUnit reservation, linked to the existing `inventory_reservation` header.
- `stock_transfer_unit_line`: one row for one RefurbishedUnit transfer, linked to the existing `stock_transfer` header.
- `stock_return_unit_line`: one row for one returned RefurbishedUnit, linked to the existing `stock_return` header and original SaleItem.
- `sale_item.refurbished_unit_id`: direct optional exact-unit link on the existing SaleItem, with a mode check ensuring only refurbished PRODUCT SaleItems can carry it.

This avoids changing the meaning of existing quantity counters, ShopInventory references, partial quantity receipt, or existing quantity source constraints. It also allows a transfer or return header to contain both quantity lines and exact-unit lines without representing an individual unit as an artificial quantity movement. Existing aggregate status calculations must be updated deliberately to include both line families; they must never silently ignore exact-unit children.

### Decision B — serialized eligibility on catalogue

Add a persisted non-null `is_serialized_unit_product` discriminator to `catalog_item`, generated/maintained by PostgreSQL and constrained to exactly `kind = 'PRODUCT' AND inventory_tracking_mode = 'SERIALIZED_UNIT'`. Add candidate key `(id, company_id, is_serialized_unit_product)`. Preserve the existing quantity discriminator and key. A database trigger must prevent changing the tracking mode or eligibility flags once a RefurbishedUnit or exact-unit stock child references the catalogue item. This yields mutually exclusive quantity and serialized eligibility and allows composite FKs to prove eligibility without relying on application checks.

### Decision C — exact-unit reservation identity and locking

`inventory_reservation_unit_line` stores: id, reservation_id, company_id, shop_id, refurbished_unit_id, optional service_order_id/service_order_item_id, optional sale_id/sale_item_id, created_at, and a lifecycle status sufficient to distinguish ACTIVE, CONSUMED and RELEASED. Enforce a source XOR matching the existing reservation source model, quantity implicitly one (no quantity column), and composite FKs to the reservation header, unit, Shop and source item. The unit Product must match the source SaleItem/ServiceOrderItem Product through a trigger or a dedicated composite candidate key; the reservation header owner and Shop must match the source record.

The reservation header remains the single owner for the operation. Its status-maintenance logic must include both quantity reservation lines and unit reservation lines. For a Sale-backed unit reservation, the command transaction locks the Sale row first, then the `refurbished_unit` row, then the reservation header/source rows in one documented order. A trigger repeats canonical checks after obtaining the unit lock. A partial unique index on `refurbished_unit_id` for ACTIVE unit lines prevents two active reservations. Status and reservation line transition must commit atomically: RESERVED iff one active unit reservation line exists; no other status may have one. Full financial settlement authorizes handover but does not consume the serialized reservation or mark the unit SOLD. The reservation is consumed only by successful physical handover; an allowed pre-handover cancellation releases it.

### Decision D — indivisible serialized transfers

`stock_transfer_unit_line` stores one exact unit per row and references the existing transfer header with Company, source Shop and destination Shop. It has dispatch/receipt actor and timestamp evidence at the line level only if the existing header-level actor/time cannot adequately identify each unit; default to header actor/time to avoid duplicate facts. The existing transfer header is locked first, matching current STOCK dispatch/receipt repositories; then the unit row is locked, followed by the exact-unit line. Dispatch requires AVAILABLE at the source Shop, no active reservation, and no other open transfer; it atomically sets IN_TRANSIT and clears current_shop_id. Receipt requires the matching destination and sets current_shop_id to that Shop, then applies the existing accepted-condition outcome (AVAILABLE or QUARANTINED). A unit transfer is indivisible: no partial receipt, no split quantities and no quantity discrepancy arithmetic.

Use a partial unique index for one open unit transfer per unit, backed by a line-level state (e.g. OPEN/DISPATCHED/RECEIVED/CANCELLED) maintained in the same transaction as the header and unit. Do not predicate an index on parent header state. Transfer header status is derived/validated across both quantity and unit lines. Add a terminal `CLOSED_WITH_CANCELLATIONS` header status for a transfer whose lines are all resolved but at least one serialized line was cancelled after dispatch; retain `CANCELLED` for cancellation of a draft before dispatch and `RECEIVED` when all dispatched lines were received. If any line remains dispatched, the header remains IN_TRANSIT or PARTIALLY_RECEIVED according to already received lines. Existing quantity discrepancy records remain quantity-only; exact-unit discrepancy evidence must identify the unit line and observed condition, not manufacture a quantity delta.

### Decision E — SaleItem and active-sale ownership

Add nullable `refurbished_unit_id` to `sale_item` and a composite FK to `refurbished_unit(id, company_id, product_catalog_item_id)` (the unit must expose that candidate key). Add checks: when populated, item_kind_snapshot is PRODUCT, quantity is exactly one, and catalog_item_id equals the unit's Product; when null, existing quantity SaleItem behavior is unchanged.

Keep historical cancelled pre-handover SaleItems. Do not make `sale_item.refurbished_unit_id` globally unique. The unit row is the serialization lock for reservation, cancellation/release and handover. Use a separate `refurbished_unit_sale_ownership` table as the current-owner projection rather than an owner FK on `refurbished_unit`. Each claim records unit_id, sale_item_id, company_id, status (ACTIVE, COMPLETED, RELEASED, RETURNED), claimed_at and release/completion/return evidence. Enforce one active/completed claim per unit with a partial unique index on unit_id for status IN (ACTIVE, COMPLETED), and one claim per SaleItem. RELEASED claims preserve pre-handover cancellation; RETURNED claims preserve physical return and permit later sale only after explicit RESTOCK. A trigger validates that the SaleItem's unit and Product match the claim and that Company scope is consistent. This avoids a circular immediate FK between RefurbishedUnit and SaleItem while retaining a database-enforced single owner.

The claim is created in the same transaction as SaleItem reservation and is changed to RELEASED only by valid pre-handover cancellation with no settled payment and completed reservation release. It is changed to COMPLETED at handover of that specific unit. Full settlement alone does not complete the claim or mark the unit SOLD. Handover requires the unit to be RESERVED by that SaleItem, the Sale to be eligible for delivery under SALES/FIN rules, and a fresh employee challenge at the application boundary. In one transaction, write immutable handover evidence, transition the unit to SOLD, clear current_shop_id, complete the ownership claim, and create the guarantee. Payment settlement alone never starts the guarantee.

### Decision F — exact-unit returns

`stock_return_unit_line` links one return header, one exact unit and the original SaleItem. It enforces one unit per row, same Company, and exact unit/SaleItem match. A partial unique index prevents more than one accepted return for the same sold lifecycle. Return receipt locks the unit and, in one transaction, writes immutable return evidence and transitions SOLD to QUARANTINED. It does not restock automatically. A passing inspection and explicit RESTOCK command are required to transition QUARANTINED to AVAILABLE at the receiving Shop.

Keep refund amount and payment allocation in FIN-01. The return line may link the refund transaction only through the established FIN relationship and only after FIN-01 refund allocation rules are approved. Do not add refund amount columns or refund ledger rows to the unit-return table.

### Decision G — aggregate and audit ownership

- Unit identity, grade, current Shop, operational status, acquisition/sale price histories, accessories and unit-specific inspection evidence belong to REF-01.
- Reservation ownership remains with STOCK reservation headers; exact-unit reservation child lines are a serialized extension.
- Transfer ownership remains with STOCK transfer headers; exact-unit transfer child lines are a serialized extension.
- Return intake and disposition remain with STOCK return headers; exact-unit return child lines are a serialized extension.
- Sale identity, settlement and handover eligibility remain with SALES/FIN; SaleItem holds the exact unit link and the immutable sale-time customer snapshot.
- Payment/refund amounts and allocations remain exclusively in FIN-01.
- `refurbished_unit_event` stores REF-owned registration/correction/disposal evidence only. Compose the unit timeline from the owning REF/STOCK/SALES records; do not use polymorphic aggregate IDs or duplicate authoritative events.

### Migration ordering proposal

1. Add/backfill the serialized catalogue discriminator and candidate key; validate classification and add immutable eligibility protection.
2. Add the RefurbishedUnit core table, Company/Product/Shop/grade candidate keys and lifecycle constraints; keep operational writes disabled.
3. Add REF attributes, inspection/checklist snapshots, private image ownership, accessories and append-only cost/price/event histories.
4. Add the nullable SaleItem exact-unit link and Company-safe candidate keys; add the sale-ownership table and its partial unique index. SaleItem rows may remain unreserved without an ownership claim.
5. Add immutable per-unit handover evidence and guarantee linkage. Extend the existing whole-Sale delivery transaction to validate exact-unit reservations and atomically hand over all serialized SaleItems; keep partial delivery out of scope.
6. Add exact-unit reservation child lines and update reservation header deferred status reconciliation to aggregate both quantity and unit line families. Extend Sale cancellation to release exact-unit reservations and ownership claims.
7. Add exact-unit transfer child lines, the CLOSED_WITH_CANCELLATIONS header state, exact-unit discrepancy evidence and parent-header reconciliation.
8. Add exact-unit return child lines; physical receipt changes the ownership claim to RETURNED and unit to QUARANTINED. Add explicit inspection/RESTOCK transition.
9. Add PostgreSQL 16 concurrency, tenant-scope, trigger, lifecycle and migration-replay tests. Enable application workflows only after the full suite passes.

This order is provisional: actual migration dependencies must be reconciled with the current migration IDs and trigger definitions before producing migration files.

### Design risks to resolve during validation (not business questions)

- Ensure the composite FK from SaleItem to unit can prove the SaleItem Product matches the unit Product without introducing a circular FK that cannot be inserted transactionally. Prefer a unit candidate key `(id, company_id, product_catalog_item_id)` and SaleItem composite FK.
- A current-owner reference from unit to SaleItem and SaleItem to unit is cyclic. Implement one direction as a real FK and the other as a trigger-validated invariant or deferred constraint trigger; do not create an immediate non-deferrable cycle that blocks inserts.
- Reservation and transfer line state must be canonical even if a header is cancelled or corrected. Parent/child transitions must be performed by controlled DB functions or triggers and covered by independent-connection PostgreSQL tests.
- Define whether a transfer header can mix quantity and serialized lines. This proposal allows it, but requires status aggregation to account for both and UI/API to present both line types without conflating quantities.
- Keep all operational timestamps UTC (`timestamp with time zone`) and preserve employee/Shop evidence in the owning aggregate.

## 4.4 Review status

The decisions in §4.3 are the selected candidate design for continued technical review. They have not yet been proven by DDL execution, EF Core model validation, migration replay or PostgreSQL concurrency tests. The next review step is to verify FK insertion order, deferred constraints, trigger lock order and header-status aggregation against the actual STOCK/SALES trigger functions. Production DDL remains unauthorized until DATA-05 approval.

## 4.5 Trigger and transaction integration findings

Review of the current PostgreSQL trigger bodies adds the following implementation constraints to §4.3:

- The current `refresh_inventory_reservation_status()` and deferred `assert_inventory_reservation_status()` aggregate only `inventory_reservation_line`. Once `inventory_reservation_unit_line` exists, both functions must aggregate both child tables, include unit-line counts in the non-empty-header assertion, and derive the header status from combined active/consumed/released state. Updating only the EF configuration or adding a child FK would leave the header status incorrect.
- Existing reservation line triggers update `shop_inventory.quantity_reserved` and validate quantity consumption against `inventory_movement`. The exact-unit child table must have separate trigger functions and must not update ShopInventory or require an InventoryMovement. Header-level deferred reconciliation must nevertheless cover both child types.
- The current transfer header guard protects status changes through the `app.stock_transfer_transition` transaction setting. The existing STOCK dispatch/receipt repositories acquire the transfer header first, then line rows, then ShopInventory; movement triggers re-lock the relevant line/header within that transaction. Serialized transfer commands preserve the application-level header-first order, then lock affected RefurbishedUnit rows in ascending ID order and exact-unit lines. Existing Sale cancellation and delivery repositories lock the Sale row first. Therefore Sale-bound serialized commands preserve Sale-first, then unit rows in ascending ID order, then reservation/ownership/handover children. REF-only unit edits/inspection/disposal lock the unit before their child evidence. This per-aggregate ordering serializes conflicts without imposing an incorrect universal unit-first order.
- Existing quantity transfer status and receipt calculations operate on `stock_transfer_line.quantity_dispatched/quantity_received`. Header reconciliation must be extended to include unit lines, but a serialized unit contributes a single indivisible state (not a quantity that can be partially received). Mixed headers must not become RECEIVED while any unit line remains dispatched, and must not become PARTIALLY_RECEIVED merely because a unit is in transit.
- Existing reservation headers are immutable in identity and creation fields; child lines are append-only in identity/source and move only through controlled counters. Exact-unit children should follow the same immutable-evidence discipline, with state transitions only through controlled transaction functions/triggers.
- The current transfer discrepancy table references quantity transfer lines and models quantity comparisons. It should remain unchanged for quantity discrepancies. A serialized-unit condition discrepancy needs exact unit-line linkage and condition evidence, not expected/observed quantity semantics.

### Corrected ownership design

The first draft of §4.3 Decision E suggested storing `active_sale_item_id` on `refurbished_unit`. That would introduce a circular FK if SaleItem also carries its required unit FK. The corrected proposal is `refurbished_unit_sale_ownership`, with historical RELEASED and RETURNED claims and a partial unique index allowing only one ACTIVE/COMPLETED claim per unit. The SaleItem-to-unit FK remains direct; the ownership table's trigger validates the matching pair. This correction supersedes the earlier active-owner-column wording.

### Technical validation still required

1. Prove insert order and deferred integrity for SaleItem, unit reservation line and ownership claim.
2. Prove trigger order and unit-first lock ordering under concurrent reservation, transfer dispatch, cancellation, return and handover.
3. Reconcile transfer header transition functions and reservation status functions with both quantity and serialized child sets.
4. Verify that all trigger-maintained state can be reconstructed and checked by deferred constraint triggers at transaction commit.
5. Test migrations from the current database state, not only from an empty database, and retain the current quantity-stock invariants unchanged.

## 4.6 Table-level contract for the selected candidate design

This section defines the minimum relational contract needed before DDL authoring. Names/types are logical unless explicitly stated; numeric money values use EUR `numeric(19,2)`, operational timestamps use `timestamp with time zone`, and IDs follow the existing bigint identity convention.

### Core unit and catalogue eligibility

**`catalog_item` additive fields/keys**

- `is_serialized_unit_product boolean NOT NULL`, maintained by a database trigger or generated expression supported by PostgreSQL, with a check equivalent to `kind = 'PRODUCT' AND inventory_tracking_mode = 'SERIALIZED_UNIT'`.
- Candidate key `(id, company_id, is_serialized_unit_product)`.
- Keep `is_quantity_tracked_product` and its existing candidate key unchanged. Enforce the two flags as mutually exclusive and consistent with the tracking mode.

**`refurbished_unit`**

- Identity/scope: `id`, `company_id`, `product_catalog_item_id`, nullable `current_shop_id`.
- Physical identity: `asset_code`, nullable `manufacturer_name_normalized`, nullable `serial_number_normalized`.
- Product details: required brand/model fields; category/typed values remain in attribute-value rows.
- Condition: `condition_grade_id`, `functional_test_status`, `status`, description and known cosmetic defects.
- Provenance/price: `acquisition_date`, `acquisition_cost`, `sale_price`.
- Candidate keys: `(id, company_id)` and `(id, company_id, product_catalog_item_id)`.
- Store `is_serialized_unit_product BOOLEAN NOT NULL DEFAULT TRUE CHECK (is_serialized_unit_product = TRUE)` as a database-controlled eligibility marker. FKs: Product to `catalog_item(id, company_id, is_serialized_unit_product)`; current Shop to `shop(id, company_id)`; grade to a Company-scoped grade key.
- Unique index: `(company_id, asset_code)`; partial unique `(company_id, manufacturer_name_normalized, serial_number_normalized)` where both normalized fields are non-null/non-empty.
- Check: `current_shop_id IS NOT NULL` for AVAILABLE/RESERVED/QUARANTINED and NULL for IN_TRANSIT/SOLD/DISPOSED. Additional deferred trigger validation proves the corresponding active reservation, transfer, sale ownership or disposal evidence.

### SaleItem ownership and guarantee

**`sale_item`**

- Add nullable `refurbished_unit_id`.
- Add candidate key `(id, sale_id, company_id, catalog_item_id, refurbished_unit_id)` for exact composite references.
- Add a composite FK from `(refurbished_unit_id, company_id, catalog_item_id)` to `refurbished_unit(id, company_id, product_catalog_item_id)`.
- Check when unit ID is non-null: `item_kind_snapshot = 'PRODUCT'` and `quantity = 1`. Existing non-refurbished SaleItem rows remain unchanged.
- Do not globally unique-index `refurbished_unit_id` on SaleItem.

**`refurbished_unit_sale_ownership`**

- Columns: `id`, `company_id`, `refurbished_unit_id`, `sale_item_id`, `status` (ACTIVE/COMPLETED/RELEASED/RETURNED), `claimed_at`, nullable `released_at`, `released_by_employee_id`, `release_reason`, nullable `completed_at`, nullable `returned_at`, `returned_by_employee_id` and return reference/evidence.
- Candidate key `(id, company_id)`; unique `(sale_item_id, company_id)`.
- Composite FK to unit `(id, company_id)`; composite FK to SaleItem `(id, company_id, refurbished_unit_id)`.
- Partial unique index on `refurbished_unit_id` where status IN ('ACTIVE','COMPLETED') ensures only one current/completed sale lifecycle per unit. RELEASED rows preserve pre-handover cancellation; RETURNED rows preserve a completed physical return and allow later resale after explicit RESTOCK.
- Trigger requires ACTIVE claim only for an eligible OPEN Sale/SaleItem reservation, COMPLETED only for a valid handover, RELEASED only for an allowed pre-handover cancellation with no settled payment and completed reservation release, and RETURNED only for physical receipt of the exact unit through the approved StockReturn workflow. A RETURNED claim is historical and is excluded from the active/completed partial unique index; the unit remains QUARANTINED until explicit passing inspection and RESTOCK.

**`refurbished_unit_warranty`**

- Columns include `id`, `company_id`, `refurbished_unit_id`, `sale_item_id`, `handover_id`, `shop_id`, `warranty_type`, `duration_months`, `starts_at`, `expires_at`, immutable `terms_snapshot` and status.
- Add unique constraints on `sale_item_id` and `handover_id`, plus composite FKs proving the SaleItem and handover both reference the same unit and Company. Do not make `refurbished_unit_id` globally unique because a returned/restocked unit may be resold and receive a new guarantee for a new SaleItem.
- Add Company-safe Shop FK. Create atomically with handover; immutable terms and start/expiry snapshots. The start timestamp is the actual handover timestamp.

### Reservation extension

**`inventory_reservation_unit_line`**

- Columns: `id`, `reservation_id`, `company_id`, `shop_id`, `sale_id`, `sale_item_id`, `refurbished_unit_id`, `status` (ACTIVE/CONSUMED/RELEASED), `created_at`, optional consume/release actor/time/reason evidence.
- This REF path is Sale-only. Do not add ServiceOrderItem ownership without an approved business requirement.
- Composite FKs: reservation header `(id, shop_id, company_id)`; Sale `(id, shop_id, company_id)`; SaleItem `(id, sale_id, company_id, refurbished_unit_id)`; unit `(id, company_id)`; Shop and Employee as applicable.
- Partial unique index on `refurbished_unit_id` where status = 'ACTIVE'.
- Unit Product, current Shop, SaleItem Product, Sale Shop and reservation header owner must agree. The command locks Sale first, then unit, then reservation header/line; a trigger re-reads and validates canonical records after the unit lock.
- Header status reconciliation must include both existing quantity lines and unit lines. Unit reservation consumption occurs on the approved financial/stock event; release follows the existing SALES cancellation rules. No ShopInventory counter or InventoryMovement is written.

### Transfer extension

**`stock_transfer_unit_line`**

- Columns: `id`, `transfer_id`, `company_id`, `source_shop_id`, `destination_shop_id`, `refurbished_unit_id`, `status` (DRAFT/DISPATCHED/RECEIVED/CANCELLED), `received_condition`, nullable discrepancy reason/evidence, and actor/time evidence only where header-level actor/time is insufficient.
- Composite FK to transfer header `(id, source_shop_id, destination_shop_id, company_id)`; composite FKs to unit and both Shops. Add `CLOSED_WITH_CANCELLATIONS` to the parent `stock_transfer.status` check for a fully resolved transfer containing at least one post-dispatch cancelled unit line.
- Partial unique index on `refurbished_unit_id` where status = 'DISPATCHED'. A trigger also prevents a second active transfer line during dispatch and verifies the parent header remains eligible.
- One line is one physical unit. No quantity fields, partial receipt or split.
- Dispatch and receipt lock the existing transfer header first, then affected unit rows in ascending ID order, then exact-unit lines; this matches the current STOCK repository's header-first transfer aggregate lock. Dispatch verifies AVAILABLE at origin and no active reservation/ownership conflict, then transitions unit to IN_TRANSIT and clears current Shop. Receipt verifies identity and destination, then transitions to AVAILABLE or QUARANTINED with destination Shop. Before destination receipt, an origin-Shop employee may cancel the dispatched transfer with a fresh credential challenge and reason; the unit returns to AVAILABLE at origin atomically and cancellation evidence is retained. Cancellation after receipt is prohibited; a received unit returns only through a new transfer.

### Return extension

**`stock_return_unit_line`**

- Columns: `id`, `stock_return_id`, `company_id`, `shop_id`, `sale_id`, `sale_item_id`, `refurbished_unit_id`, `returned_at`, `received_by_employee_id`, `reason`, `observed_condition`, `inspection_status`, `disposition`, nullable inspector/time/reason evidence.
- Composite FKs to return header, Sale, exact SaleItem/unit pair, Shop and employees.
- Unique `sale_item_id` for one physical return per original sold unit. A separate unique/partial invariant prevents duplicate active intake for the same unit.
- Receipt locks the unit and atomically writes return evidence and transitions SOLD to QUARANTINED at the receiving Shop. Passing inspection alone does not restock. Explicit RESTOCK is a separate controlled transition to AVAILABLE.
- Refund/payment allocation is not stored here; it remains in FIN-01.

### Remaining REF-owned children

- `refurbished_unit_attribute_value`: unique `(refurbished_unit_id, product_attribute_definition_id)`; composite Company/category FK; exactly one typed value matching definition data_type; OPTION membership validated against allowed values.
- `refurbished_unit_inspection`: append-only snapshot with unit, Shop, employee, grade, functional result, checklist version/configuration JSON, mandatory-item snapshot, results and notes. No universal inspection-existence requirement for initial AVAILABLE registration.
- `refurbished_unit_accessory`: one current row per unit/accessory identity, INCLUDED/MISSING state, custom label where applicable, audited edits; SaleItem stores immutable accessory/disclosure snapshot.
- `refurbished_unit_acquisition_cost_history` and `refurbished_unit_sale_price_history`: append-only EUR previous/new values, actor, UTC timestamp and mandatory reason for corrections. Initial records have null previous value.
- `refurbished_unit_event`: append-only REF-owned timeline only; no duplicate authoritative STOCK/SALES/FIN event payloads.
- `refurbished_unit_image`: explicit ownership FK to shared private `stored_image`; unique image attachment ownership and application-enforced per-unit max 10 / per-file 5 MB validation.

### Documentation alignment required before migration authoring

The logical outlines in `specs/02-architecture/database-model.md` currently describe nullable exact-unit columns inside quantity reservation, movement, transfer and return lines. The selected candidate design above intentionally uses separate exact-unit child tables to preserve the deployed quantity invariants. Before any migration is authored, update those logical outlines and their relationship diagrams to match this separation, and review whether the broader stock architecture document needs corresponding wording. This is a documentation reconciliation task, not a business-rule change.

### Transfer header closure semantics

A serialized transfer may be cancelled after dispatch but before destination receipt. The existing parent status set has no state that accurately represents a transfer with a mixture of received and cancelled lines after all lines are resolved. The candidate additive status `CLOSED_WITH_CANCELLATIONS` is therefore required for a mixed/ multi-line transfer that has no outstanding dispatched lines and at least one post-dispatch cancelled serialized line. Keep:

- `CANCELLED`: draft cancelled before dispatch, with no inventory/custody effect;
- `IN_TRANSIT`: dispatched lines remain outstanding and none have been received;
- `PARTIALLY_RECEIVED`: at least one line received and at least one line remains outstanding;
- `RECEIVED`: all dispatched lines were received, with no post-dispatch cancellation;
- `CLOSED_WITH_CANCELLATIONS`: all lines resolved, at least one serialized line cancelled before destination receipt.

The deferred header reconciliation must prove there are no outstanding lines for either terminal state. A cancelled serialized line must retain cancellation actor/time/reason and the unit's atomic return to AVAILABLE at origin. This is a persistence status refinement needed to represent the already-approved REF-01 cancellation rule, not a new cancellation permission.

### Resale after physical return

REF-01 explicitly permits a returned unit to pass inspection and be explicitly restocked to AVAILABLE. Therefore:

- A completed ownership claim is changed to RETURNED in the same transaction that physically receives the exact unit and moves it to QUARANTINED.
- The RETURNED claim is retained as historical SaleItem ownership evidence but is not part of the partial unique index for current ownership.
- A new SaleItem may reference the same unit after it is AVAILABLE again, and a new ownership claim is created only when the unit is explicitly reserved for that SaleItem.
- Each SaleItem/handover lifecycle gets its own unique guarantee. The warranty table must not impose global uniqueness on unit_id; the composite pair (unit_id, sale_item_id) and unique sale_item_id preserve exact identity while allowing legitimate resale.
- A unit cannot be reserved again while QUARANTINED. The new claim can only be created after explicit RESTOCK makes the unit AVAILABLE.

This supersedes the earlier candidate wording that required a single lifetime guarantee per physical unit.

### Handover evidence and current SALES delivery boundary

The current Sale persistence exposes delivery state and actor/time at the Sale header; it does not expose per-SaleItem partial-delivery state. REF-01 permits individual-unit handover only where the shared SALES workflow supports it. The current implementation does not, so the candidate v1 physical model uses the existing whole-Sale delivery command: all refurbished units on that Sale are handed over in the same transaction. Do not invent a partial-delivery command in REF-01.

Add append-only `refurbished_unit_handover` evidence rows, one for each refurbished SaleItem included in the whole-Sale delivery:

- Columns: `id`, `company_id`, `sale_id`, `sale_item_id`, `refurbished_unit_id`, `shop_id`, `employee_id`, `receiver_name`, `handed_over_at`, optional handover notes.
- Unique `sale_item_id`; composite FK to SaleItem proves the exact Sale, Company and unit; composite FKs to unit, Shop and Employee prove tenant scope.
- Insert only in the same transaction as successful Sale delivery. Each unit must be RESERVED for that SaleItem and its ownership claim ACTIVE. The transaction writes handover evidence, consumes the unit reservation, changes ownership to COMPLETED, changes the unit to SOLD/current_shop_id NULL, and creates the guarantee.
- Handover evidence is immutable and non-deletable. No row exists for an unreserved SaleItem or a payment-only settlement.
- Guarantee references the exact handover row and SaleItem; unique handover_id and unique sale_item_id. Its unit_id is not globally unique because later legitimate resale after physical return/restock creates another handover and guarantee.

If SALES later adds partial delivery, it must add a first-class SaleItem delivery state/command and revise this contract; it must not infer per-unit delivery from the Sale header timestamp.

### SALES integration constraints confirmed from current repositories

The current source confirms that both Sale cancellation and Sale delivery acquire `sale FOR UPDATE` before changing reservation/stock state. Preserve that aggregate lock as the first lock for Sale-bound REF commands.

- **Sale creation/reservation:** Sale row first, then the exact RefurbishedUnit row(s) in ascending ID order, then reservation header/line and ownership claim. SaleItem may exist unreserved; no ownership claim is created until the explicit reservation succeeds. The unit remains AVAILABLE while unreserved. The successful reserve transaction creates the ACTIVE ownership claim and ACTIVE unit reservation line and changes the unit to RESERVED.
- **Sale cancellation:** Sale row first, then all affected units in ascending ID order, then exact-unit reservation/ownership rows. Extend the current cancellation stock-consumer so it releases exact-unit reservations as well as quantity reservations. A pre-handover cancellation with no settled payments changes claims to RELEASED and returns units to AVAILABLE or QUARANTINED according to current saleability. Existing settled-payment/refund gates remain authoritative.
- **Sale delivery:** Sale row first, then affected units in ascending ID order, then exact-unit reservation/ownership/handover rows. Current `SaleDeliveryRepository.EnsureSaleStockWasConsumedAsync` treats every PRODUCT SaleItem as quantity-stock and requires SALE_CONSUMPTION InventoryMovement rows. REF integration must exclude SaleItems with a non-null refurbished_unit_id from that quantity-movement check and validate each exact unit's active reservation/ownership instead. The delivery transaction then inserts one immutable handover row per refurbished SaleItem, consumes each unit reservation, completes each ownership claim, sets each unit SOLD/current_shop_id NULL and creates each guarantee. Existing quantity Product validation remains unchanged.
- **Partial handover:** current Sale aggregate exposes only OPEN/DELIVERED at header level and the delivery command marks the whole Sale delivered. No per-SaleItem partial-delivery state exists. Therefore v1 handover is whole-Sale; all refurbished units on that Sale are handed over atomically. Do not implement partial unit handover without a separate SALES capability/spec.
- **Transfer versus Sale locking:** transfer commands lock transfer header then unit/line; Sale-bound commands lock Sale then unit. They do not acquire each other's parent header, so this is not a lock cycle. All commands lock multiple unit rows in ascending ID order and re-read unit/reservation/ownership state after acquiring locks.

### Serialized transfer discrepancy evidence

The existing `stock_transfer_discrepancy` table is quantity-oriented: it references `stock_transfer_line` and stores expected/observed integer quantities. Do not overload it with a serialized unit line or encode an identity mismatch as a quantity discrepancy.

Add `stock_transfer_unit_discrepancy`:

- Columns: `id`, `transfer_id`, `stock_transfer_unit_line_id`, `company_id`, `discrepancy_type` (IDENTITY_MISMATCH/CONDITION/DAMAGED/OTHER), expected asset-code/identity snapshot, observed asset-code/identity snapshot, expected/observed condition snapshot, reason, notes/evidence, employee_id, reported_at, status (OPEN/RESOLVED), resolved_by_employee_id, resolved_at, resolution_reason.
- Composite FK to exact unit transfer line and parent transfer; employee FKs are Company-scoped.
- Append-only report facts. Resolution may update only resolution fields once; the trigger protects all original report evidence and prevents reopening/deletion.
- An OPEN IDENTITY_MISMATCH blocks receipt completion. Resolution must explicitly confirm the identity or document the authorized corrective outcome before receipt can proceed; never silently replace the expected unit reference.
- A CONDITION/DAMAGED discrepancy must be recorded before receipt. If the observed condition is not fit for ordinary sale, receipt may complete only into QUARANTINED at the destination; the discrepancy remains linked to the receipt evidence until resolved.
- Existing quantity discrepancy records and their arithmetic/trigger behavior remain unchanged.

### Return/refund independence against current STOCK return repository

The current quantity-return creation repository requires a settled FIN-01 refund for a non-cancelled Sale before creating a StockReturn. REF-01 specifies that physical return and financial refund are separate and that neither operation implies the other. The serialized return path must therefore not inherit the quantity-return refund prerequisite.

- A serialized-only StockReturn may be created against the exact original Sale/SaleItem/unit without a settled refund transaction. If a settled refund already exists, the header may optionally reference it after validating same Sale/Company; it is not a prerequisite.
- The physical return command records exact unit receipt and transitions the unit to QUARANTINED. It does not create, require or infer a refund.
- Any later refund remains a separate FIN-01 command, with allocation limited to the eligible returned SaleItem amount. A refund may exist before or after physical receipt; it never changes unit status.
- To preserve the current quantity-return behavior, enforce that a StockReturn header contains either quantity return lines or serialized unit return lines, not both. Quantity-only headers retain the current settled-refund prerequisite; serialized-only headers use the REF-01 independent physical-return rule. A deferred header constraint validates non-empty lines and the exclusive line family.
- The optional refund FK remains a reference to the authoritative FIN-01 PaymentTransaction. No refund amount, refund tender, allocation or parallel financial state is added to StockReturnUnitLine.

### Asset-code allocation and lifecycle transition enforcement

**Company-wide asset-code counter**

- Add `refurbished_unit_asset_code_counter(company_id PRIMARY KEY, next_number BIGINT NOT NULL CHECK(next_number > 0))`, with Company FK.
- Registration allocates a number using one atomic PostgreSQL `UPDATE ... SET next_number = next_number + 1 ... RETURNING next_number - 1` (or an equivalent row-locked function) in the same transaction as unit creation. Format the returned number as `refurb-` plus six-digit zero padding; values above six digits remain valid without truncation.
- The client cannot provide or update asset_code. A database trigger/function allocates it or validates the trusted allocation marker, and the unique Company/asset_code index remains the final safeguard.
- Never decrement/recycle the counter on rollback after committed registration, disposal or correction. A rolled-back transaction naturally rolls back its counter update; a committed allocation is never reused. Any exceptional asset-code correction requires the existing audited correction rule and uniqueness validation.

**Database-enforced lifecycle transitions**

Use a BEFORE trigger on `refurbished_unit` to validate allowed state transitions and a deferred constraint trigger to reconcile related exact-unit children at commit. Candidate allowed transitions:

| From               | To          | Required operation/evidence                                                                                                  |
| ------------------ | ----------- | ---------------------------------------------------------------------------------------------------------------------------- |
| New                | AVAILABLE   | Initial registration assertion; required grade and provenance/pricing; no inspection row required                            |
| AVAILABLE          | RESERVED    | Exactly one ACTIVE reservation unit line and ACTIVE ownership claim                                                          |
| RESERVED           | AVAILABLE   | Valid explicit release or pre-handover Sale cancellation; no settled payment conflict                                        |
| RESERVED           | SOLD        | Exact SaleItem handover; consume reservation, complete ownership claim, insert handover and guarantee atomically             |
| AVAILABLE          | IN_TRANSIT  | Valid transfer dispatch; no reservation/active Sale ownership                                                                |
| IN_TRANSIT         | AVAILABLE   | Valid destination receipt with acceptable condition, or approved origin-side cancellation before destination receipt         |
| IN_TRANSIT         | QUARANTINED | Valid destination receipt with recorded condition discrepancy/failure                                                        |
| AVAILABLE/RESERVED | QUARANTINED | Failed subsequent inspection/complaint disposition; any active reservation must be released or otherwise resolved atomically |
| SOLD               | QUARANTINED | Exact original SaleItem/unit physical return; ownership claim becomes RETURNED                                               |
| QUARANTINED        | AVAILABLE   | Passing subsequent inspection plus explicit RESTOCK                                                                          |
| QUARANTINED        | DISPOSED    | Explicit disposal with reason and employee evidence                                                                          |
| DISPOSED           | —           | Terminal; no outgoing transition                                                                                             |

The trigger must reject direct application updates that bypass the owning STOCK/SALES/REF command path. Status, current_shop_id, reservation/transfer/ownership rows and evidence must reconcile at transaction end. The initial registration exception is the only path to AVAILABLE without a prior passing inspection; later failed/incomplete inspections cannot leave the unit AVAILABLE.

### PostgreSQL test matrix additions

In addition to the concurrency scenarios above, cover:

- asset-code allocation is sequential and unique under concurrent registration; disposed codes are never reused;
- SaleItem may exist unreserved with no ownership claim; two concurrent reservations for the same unit yield one success;
- whole-Sale delivery validates quantity Product movements separately from exact-unit reservations, and atomically creates handover/guarantee rows for every refurbished SaleItem;
- payment settlement alone leaves the unit RESERVED and creates no handover or guarantee;
- Sale cancellation releases exact-unit reservations and ownership claims only when no settled payments exist;
- a returned unit's old ownership claim becomes RETURNED, remains historical, and does not block a later Sale after passing inspection and explicit RESTOCK;
- one unit can have multiple historical guarantees across distinct SaleItems after legitimate resale, but never two guarantees for one SaleItem/handover;
- dispatched serialized transfer cancellation before destination receipt returns the unit to AVAILABLE at origin; cancellation after receipt is rejected;
- identity-mismatch transfer discrepancy blocks receipt; condition discrepancy is recorded and a non-saleable unit is received into QUARANTINED;
- serialized-only physical return succeeds without a FIN refund; quantity-only return continues to require the existing refund prerequisite; mixed quantity/unit return headers are rejected;
- header deferred reconciliation sees both quantity and exact-unit child families and rejects empty or unresolved terminal aggregates.

#### Image original and processed representation contract

One uploaded photo is one logical `RefurbishedUnitImage`, regardless of how many binary representations are retained. The upload pipeline must retain the exact original upload as immutable evidence and create a separately stored, server-decoded and optimized display representation. Both representations are immutable `StoredImage` records; the logical unit-image ownership record must identify both the original and processed record explicitly. The 10-photo limit counts logical unit-image ownership records, not binary representations. The processed representation is used for routine display; historical Sale, handover, guarantee and complaint evidence must resolve to the original upload version. Content type, byte length and SHA-256 are recorded independently for each representation. No public URL or polymorphic owner key is introduced. The existing single-`StoredImageId` mapping is therefore insufficient and must be extended in the EF model and a future authorized migration before upload is enabled.
