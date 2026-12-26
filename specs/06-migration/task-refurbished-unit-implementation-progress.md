# DATA-05 — RefurbishedUnit implementation progress

**Status:** DATA-05 persistence, registration, inventory listing and read-only details workflows implemented in source; no EF migration generated or applied.  
**Working branch:** `phase4/data-05-implementation`

## Implemented in source

- Core persistence records and EF mappings for:
  - Company-scoped A/B/C condition grades.
  - Company-scoped asset-code counter.
  - One physical `RefurbishedUnit` per device.
  - Typed category attribute definitions and unit values.
  - Unit accessories and INCLUDED/MISSING state.
  - Append-only unit events, acquisition-cost history and sale-price history.
  - Immutable inspection snapshots.
  - Private BYTEA image storage and unit-image ownership.
- Company-safe composite keys and foreign keys for Product, Shop, grade, Employee, unit, attribute definition and image ownership.
- Unit status/current-Shop checks, serialized Product eligibility marker, normalized manufacturer/serial uniqueness, typed-value shape checks, and relevant lookup/history indexes.
- DbContext guards against physical RefurbishedUnit deletion and mutation/deletion of append-only inspection, history and image evidence.
- Protected registration command and API endpoint (`POST /api/v1/refurbished-units`) using the authenticated ShopSession and fresh employee credential challenge.
- Registration validates active Company-scoped serialized Product, active A/B/C grade, category-scoped active attribute definitions, required attributes and typed values; creates the physical unit, initial cost/price history, registration event and accessories atomically.
- Database-generated Company-wide asset code is retrieved after insert; duplicate manufacturer/serial identity is returned as a conflict.
- Company-scoped inventory listing API (`GET /api/v1/refurbished-units`) with server-side search, status/grade/category/Shop/acquisition-date filters, deterministic sorting and pagination. SOLD and DISPOSED units remain searchable.
- Read-only details API (`GET /api/v1/refurbished-units/{id}`) returns identity, Product/category, grade, status/current Shop, acquisition and sale amounts, typed attributes, accessories, append-only event and price histories, inspection snapshots and private-image metadata (not image bytes).
- React Refurbished inventory page with search, status and grade filters, acquisition-date range, sorting, pagination and a details view. Acquisition cost and sale price are displayed to active Shop profiles as approved.

## PostgreSQL migration SQL support

The following SQL files are implementation sources to be incorporated into the generated EF migration in dependency order; they are not standalone deployment instructions:

1. `refurbished-condition-grade-seed.sql`
2. `refurbished-unit-asset-code.sql`
3. `refurbished-unit-attribute-image-integrity.sql`
4. `refurbished-unit-inspection-integrity.sql`
5. `refurbished-unit-history-append-only.sql`

They cover Company grade/counter seeding, atomic non-reusing asset-code allocation, typed attribute/category validation, ten-image limit, immutable image/history evidence, and the post-registration inspection quarantine gate. The initial registration path remains allowed to create an AVAILABLE unit without an inspection.

## Not yet implemented

- EF migration generation, model snapshot update, PostgreSQL application and integration tests.
- Actual image content-signature validation, image upload workflow and private image retrieval endpoint.
- Deferred required-attribute completeness enforcement at transaction commit; the registration command currently enforces completeness before inserting.
- Full lifecycle/deferred integrity triggers for reservation, ownership, transfer, handover, return, restock and disposal.
- SaleItem exact-unit relationship, sale ownership, handover and warranty.
- Exact-unit reservation, transfer and return children. These remain separate follow-up work subject to their STOCK/FIN dependencies.
- Customer-facing guarantee terms and warranty issuance remain gated by legal review.

## Validation status

No local build, test, migration generation or database update is claimed by this implementation log. Validate the combined EF model and generated migration locally before applying it. Incorporate the SQL support files into the migration and review the generated SQL for PostgreSQL 16 before database update.
