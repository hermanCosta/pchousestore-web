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
