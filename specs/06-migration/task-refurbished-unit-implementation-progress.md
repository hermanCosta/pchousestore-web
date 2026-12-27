# DATA-05 — RefurbishedUnit implementation progress

**Status:** DATA-05 persistence, registration, inventory listing and read-only details workflows implemented in source; no EF migration generated or applied.  
**Working branch:** `phase4/data-05-implementation`

## Implemented in source

- Core persistence records and EF mappings for Company-scoped A/B/C grades, Company asset-code counter and one physical RefurbishedUnit per device.
- Typed category attributes, unit accessories, append-only events, acquisition-cost and sale-price history.
- Immutable inspection snapshots and versioned, Company/category-scoped inspection checklist definitions. Exactly one active checklist per category; checklist item definitions are validated and inspection commands must snapshot the selected version and required flags.
- Private BYTEA image storage and unit-image ownership metadata.
- Company-safe composite keys and foreign keys for Product, Shop, grade, Employee, unit, attribute definition, checklist and image ownership.
- Unit status/current-Shop checks, serialized Product eligibility marker, normalized manufacturer/serial uniqueness, typed-value shape checks, and relevant lookup/history indexes.
- DbContext guards against physical RefurbishedUnit deletion and mutation/deletion of append-only inspection, history and image evidence.
- Protected registration command and API endpoint (`POST /api/v1/refurbished-units`) using authenticated ShopSession and fresh employee credential challenge.
- Protected inspection/re-inspection command and API endpoint (`POST /api/v1/refurbished-units/{id}/inspections`) using authenticated ShopSession and fresh employee credentials; validates the employee profile and records employee attribution.
- Inspection submission locks the unit, resolves the currently active checklist for the Product category, requires exactly one result per active checklist item and persists version, item names, required flags, results and notes as immutable JSON snapshots.
- Inspection submission records the condition grade, functional result, cosmetic-defect snapshot and missing-accessory snapshot atomically. Failed or incomplete mandatory checks quarantine an AVAILABLE unit; a passing re-inspection does not automatically release a QUARANTINED unit.
- Registration validates active Company-scoped serialized Product, active A/B/C grade, category-scoped active attribute definitions, required attributes and typed values; creates unit, initial cost/price history, registration event and accessories atomically.
- Database-generated Company-wide asset code is retrieved after insert; duplicate manufacturer/serial identity returns a conflict.
- Company-scoped inventory listing API (`GET /api/v1/refurbished-units`) with server-side search, status/grade/category/Shop/acquisition-date filters, deterministic sorting and pagination. SOLD and DISPOSED units remain searchable.
- Read-only details API (`GET /api/v1/refurbished-units/{id}`) returns identity, Product/category, grade, status/current Shop, acquisition and sale amounts, typed attributes, accessories, append-only event and price histories, inspection snapshots and private-image metadata (not image bytes).
- React Refurbished inventory page with search, status and grade filters, acquisition-date range, sorting, pagination and details view.

## PostgreSQL migration SQL support

The following SQL files are implementation sources to be incorporated into the generated EF migration in dependency order; they are not standalone deployment instructions:

1. `refurbished-condition-grade-seed.sql`
2. `refurbished-unit-asset-code.sql`
3. `refurbished-unit-attribute-image-integrity.sql`
4. `refurbished-unit-inspection-integrity.sql`
5. `refurbished-unit-history-append-only.sql`
6. `refurbished-inspection-checklist-integrity.sql`

## Not yet implemented

- Inspection checklist administration (version creation, activation and retirement) remains pending.
- Actual image content-signature validation, image upload workflow and private image retrieval endpoint.
- EF migration generation, model snapshot update, PostgreSQL application and integration tests for registration, checklist snapshot and re-inspection workflows.
- Deferred required-attribute completeness enforcement at transaction commit.
- Full lifecycle/deferred integrity triggers for reservation, ownership, transfer, handover, return, restock and disposal.
- SaleItem exact-unit relationship, sale ownership, handover and warranty.
- Exact-unit reservation, transfer and return children. These remain follow-up work subject to their STOCK/FIN dependencies.
- Customer-facing guarantee terms and warranty issuance remain gated by legal review.

## Validation status

No local build, test, migration generation or database update is claimed by this implementation log. Validate the combined EF model and generated migration locally before applying it. Incorporate SQL support files into the migration and review generated SQL for PostgreSQL 16 before database update.
