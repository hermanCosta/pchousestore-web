# DATA-05 — Refurbished physical-unit model review

**Status:** DESIGN REVIEW — no production DDL or migration is authorized by this document.  
**Branch:** `phase4/service-order-workspace-improvements`  
**Related:** `specs/04-features/refurbished-inventory-and-sales.md`, `specs/02-architecture/database-model.md`, `specs/02-architecture/domain-model.md`, `specs/02-architecture/stock-and-refurbishment.md`.

## 1. Purpose and boundary

Review the physical persistence requirements for REF-01 before implementation. Preserve the approved product rules and reuse the existing Company, Shop, Product/CatalogItem, Sale/SaleItem, FIN-01 and STOCK aggregates. This review is a gap register and candidate design direction, not an approval to generate migrations.

## 2. Existing model baseline

The current relational model already describes the core tables:

- `refurbished_unit`: one physical unit, Product reference, current Shop, Company-unique asset code, optional normalized manufacturer/serial identity, grade, functional status, lifecycle status, acquisition date/cost and asking price.
- `refurbished_unit_attribute_value`: typed category-specific attributes.
- `refurbished_unit_inspection`: append-only inspection snapshot.
- `refurbished_unit_image` and `stored_image`: private PostgreSQL-backed image evidence.
- `refurbished_unit_warranty`: commercial guarantee linked to unit and SaleItem.
- `inventory_reservation_line.refurbished_unit_id`: exact serialized-unit reservation target.
- `inventory_movement.refurbished_unit_id`: exact-unit movement target.
- `stock_transfer_line.refurbished_unit_id` and `stock_return_line.refurbished_unit_id`: exact-unit transfer and return references.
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
- A unit can be linked to at most one qualifying SaleItem for its sale lifecycle; cancelled pre-handover SaleItems remain historical and must not permit a second active sale of the same unit without a valid release path.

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
- One unit cannot be linked to multiple active or completed sales.
- SaleItem snapshots preserve asset identity, brand/model, grade, defects, accessories, sale price and other customer disclosures independently of later unit edits.
- A guarantee is unique per sold unit and unique per SaleItem. The current outline specifies `sale_item_id` unique but must also explicitly make `refurbished_unit_id` unique.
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
- The existing quantity-stock discriminator only proves PRODUCT/QUANTITY eligibility. It does not prove SERIALIZED_UNIT eligibility. DATA-05 must add a separate persisted, non-null, database-enforced serialized eligibility discriminator (or an equivalent stable candidate key) on `catalog_item`. A composite FK from `refurbished_unit(product_catalog_item_id, company_id, is_serialized_unit_product)` must target that candidate key with the discriminator fixed TRUE. The trigger/check must reject SERVICE and QUANTITY products. Keep the classification immutable once a unit or stock reference exists.
- Product category and unit Company must match through composite keys. ProductCategory must be Company-scoped in the physical model; avoid a simple FK that allows a cross-Company category.

### Shop and employee attribution

- `refurbished_unit(current_shop_id, company_id)` references the existing Shop candidate key `(id, company_id)` when current_shop_id is non-null.
- Every child carrying Company/Shop/Employee identifiers must use composite FKs to prove that all referenced records belong to the same Company. Where the event's historical Shop can differ from the unit's current Shop (for example, transfer history), reference the recorded Shop independently and do not force it to equal current_shop_id.
- Employee and grade references must expose Company-scoped candidate keys and use composite FKs. Do not rely on application-only tenant checks.

### Manufacturer serial uniqueness

Use a partial unique index over `(company_id, manufacturer_name_normalized, serial_number_normalized)` with predicate requiring both normalized values to be non-null and non-empty. Normalize consistently before persistence. This permits multiple units without a manufacturer serial while preventing duplicate populated manufacturer/serial pairs within the Company. Do not use a global serial-only unique index.

### Active reservation uniqueness

For a serialized reservation line, enforce quantity exactly one and exact source/target identity. A candidate partial unique index on `inventory_reservation_line(refurbished_unit_id)` for non-null units whose line still has unconsumed/unreleased reserved quantity can prevent two active holds, provided the line's remaining-active expression is represented in a PostgreSQL-indexable form. If the existing schema stores consumed/released quantities separately, DATA-05 must decide whether to add a persisted active discriminator/counter or use a trigger with a unit-row lock; do not assume a partial index can reference the parent reservation status through a join.

Every reserve/release/consume command must lock the RefurbishedUnit row first, then relevant reservation/source rows in a single documented order. The database trigger must re-read and validate canonical state after obtaining the lock. A unit's status must agree with the active reservation: RESERVED iff exactly one active reservation line exists; all other statuses must have none.

### Active transfer uniqueness and in-transit state

A unique index on the transfer-line unit ID alone would incorrectly prohibit legitimate later transfers. The database must instead enforce at most one open transfer per unit. Because a partial index cannot predicate on the parent StockTransfer status through a join, options for DATA-05 are:

1. a persisted line-level open/active discriminator maintained and validated transactionally with the parent transfer; or
2. a trigger that locks the RefurbishedUnit and validates that no other open transfer line exists before dispatch.

The unit must be set to IN_TRANSIT and current_shop_id cleared atomically with dispatch; receipt sets the destination Shop and a permitted resulting status; cancellation before dispatch leaves the unit at the origin. A dispatched transfer must not be considered closed while its exact unit has no accepted destination receipt or approved corrective resolution. The serialized-unit path must not inherit quantity partial-receipt semantics that allow a unit to be split.

### SaleItem and historical resale

Do not place a simple unique constraint on `sale_item.refurbished_unit_id`: a unit may have a cancelled pre-handover SaleItem in history and later be legitimately sold again. Instead, serialize SaleItem creation/reservation/handover by locking the RefurbishedUnit row and enforce that only one non-cancelled active/completed sale lifecycle can own it. A cancelled, pre-handover SaleItem remains immutable history but releases the unit for a later Sale. The exact active-sale ownership representation (e.g. current owner reference or trigger-validated state) must be selected during DATA-05; do not rely on a race-prone application pre-check.

A guarantee requires both `UNIQUE(refurbished_unit_id)` and `UNIQUE(sale_item_id)`, with composite Company-safe FKs. Its SaleItem must reference the same unit and the guarantee's Shop/Company must match the handover event context. Guarantee creation is atomic with the documented handover event; no guarantee may be created at reservation or payment-only settlement.

### Unit lifecycle and current Shop matrix

| Status | current_shop_id | Active reservation | Open dispatched transfer | Sale/handover relationship |
|---|---|---|---|---|
| AVAILABLE | Required | No | No | No reserved or handed-over SaleItem; any unreserved SaleItem association must follow the approved SALES creation flow |
| RESERVED | Required | Exactly one | No | One eligible SaleItem reservation |
| IN_TRANSIT | Null | No | Exactly one | No handover |
| QUARANTINED | Required | No | No | May have return provenance; not saleable |
| SOLD | Null | No | No | One completed SaleItem/handover |
| DISPOSED | Null after physical removal/disposal; preserve disposal Shop in immutable evidence | No | No | Terminal; no saleable ownership |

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

| Candidate table / record | Purpose | Key integrity requirements |
|---|---|---|
| `refurbished_unit_event` | Append-only unit registration, audited correction and lifecycle evidence not already owned by another aggregate | Unit + Company scope; actor employee; UTC timestamp; event type; reason; immutable before/after payload. Do not duplicate authoritative STOCK/SALES/FIN events. |
| `refurbished_unit_acquisition_cost_history` | Initial acquisition cost and later corrections | Unit + Company scope; previous/new EUR amount; actor; timestamp; mandatory reason for corrections; append-only. |
| `refurbished_unit_sale_price_history` | Initial asking price and each permitted price change | Unit + Company scope; previous/new EUR amount; actor; timestamp; mandatory reason for changes; append-only. |
| `refurbished_unit_accessory` | Current accessory inventory for one physical unit | Unit + Company scope; predefined/custom label; INCLUDED/MISSING state; auditable edits. SaleItem stores immutable sale-time accessory snapshot. |
| `refurbished_unit_inspection` | Existing append-only inspection evidence | Preserve checklist version/configuration and typed item results; no update/delete of historical inspections. |
| `refurbished_unit_attribute_value` | Current typed technical attributes | One value per unit/definition; type and Company/category integrity; historical SaleItem/inspection snapshots remain independent. |

Avoid a generic JSON-only audit table as the sole source for acquisition cost and sale price history: those are first-class operational values with explicit query and history requirements. A general unit event may additionally provide a unified timeline, but must not replace typed history records where queryability and integrity are required.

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
3. **Reservation extension:** preserve existing quantity columns and checks for quantity-tracked lines. Add a mutually exclusive exact-unit reservation mode with an exact refurbished_unit_id, quantity one, same Company/Product/Shop scope, and a database-enforced active-owner invariant. The current line's non-null shop_inventory_id and quantity counter requirements mean the proposed exact-unit path cannot be implemented by merely adding a nullable unit ID; a deliberate schema split or explicit mode-specific nullability/check/FK design is required. Preserve the current ServiceOrderItem/SaleItem source XOR and tenant-safe source keys.
4. **Movement separation:** do not add fake quantity_delta = -1/+1 rows for refurbished lifecycle. Transfer, handover, return and disposal need authoritative exact-unit events in their owning aggregates. If a later stock ledger extension is proposed, it must support a nullable quantity inventory reference and a distinct serialized identity contract, with explicit compatibility tests; it is not approved here.
5. **Transfer extension:** current stock_transfer_line uniquely aggregates one Product per transfer and supports partial quantities. A serialized line must identify one exact unit and enforce indivisible dispatch/receipt. Decide whether to add one exact-unit line per unit (allowing repeated Product across transfer lines) or a separate serialized transfer-line table; the current unique (transfer_id, product_catalog_item_id) prevents the former without a carefully scoped additive change.
6. **Return extension:** current return line identity is SaleItem/ServiceOrderItem plus Product and quantity. For refurbished returns, exact original SaleItem and unit must be paired, quantity one, and return must transition the unit to QUARANTINED exactly once. Existing partial quantity split behavior must remain limited to quantity-tracked items.
7. **Sale ownership:** current SaleItem has no refurbished_unit_id; the candidate active-sale lifecycle strategy remains necessary. A simple unique index on SaleItem unit ID would still be incorrect for cancelled pre-handover history. The source must be serialized under a unit-row lock and enforce one active lifecycle owner.
8. **Tenant safety:** the current EF model consistently uses composite (id, company_id) / Shop-scoped alternate keys for Customer, Product, Shop, Employee, Sale, and stock sources. Reuse that established mapping style for every REF child and exact-unit reference; do not regress to single-column FKs.

### Compatibility conclusion

The proposed REF-01 decomposition is compatible with the repository's architectural direction only as an **additive, parallel serialized-unit path**. The quantity-stock schema is not a reusable physical-unit ledger: shop_inventory, inventory_movement, current reservation lines, transfer lines and return lines all encode quantity semantics. The next DATA-05 task is to design exact-unit extensions across reservation, transfer, SaleItem and return, with explicit mode-specific constraints and migration ordering. No code or migration should be generated until that design is reviewed and DATA-05 is approved.
