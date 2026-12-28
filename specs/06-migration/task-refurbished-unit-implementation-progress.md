# DATA-05 — RefurbishedUnit implementation progress

**Status:** DATA-05 persistence, registration, inventory listing and read-only details workflows implemented in source; no EF migration generated or applied.  
**Working branch:** `phase4/data-05-implementation`

## Implemented in source

- Core persistence records and EF mappings for Company-scoped A/B/C grades, Company asset-code counter and one physical RefurbishedUnit per device.
- Typed category attributes, unit accessories, append-only events, acquisition-cost and sale-price history.
- Immutable inspection snapshots and versioned, Company/category-scoped inspection checklist definitions. Checklist content and version lifecycle are controlled outside PcHouseStore; the application consumes the externally maintained active definition and snapshots its version, item names, required flags and submitted results for auditability. PcHouseStore does not provide checklist authoring, version creation, activation or retirement.
- Private BYTEA image storage and unit-image ownership metadata.
- PostgreSQL image-persistence integration coverage for concurrent uploads at the 10-photo boundary, transaction rollback when ownership insertion fails, Company/Shop isolation, and database-trigger rejection of UPDATE/DELETE against both original/processed blobs and the immutable unit-image ownership record. The fixture installs the DATA-05 image-limit and evidence-immutability triggers; these tests are committed but have not been executed locally.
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
- Registered the DATA-05 EF entity/configuration/repository source files in the Infrastructure project and mapped the refurbished-unit listing, details, registration and inspection endpoints in the API startup. This is source wiring only; it does not create or apply a database migration.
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

- Checklist administration is explicitly outside the PcHouseStore scope. The external owner/process and the mechanism used to provision or synchronize checklist definitions into the database remain to be specified; do not add application CRUD, activation or retirement workflows.

- Application-level image upload validation checks JPEG, PNG and WebP signatures and enforces the DATA-05-specific 5 MB upload limit; the browser MIME header is not trusted.

- Infrastructure image processing uses SkiaSharp to decode the actual payload, reject corrupt data and images exceeding 20 megapixels or 8,000 pixels on either side, then downscale the display derivative proportionally to a maximum 2,560-pixel long edge. The exact original bytes are preserved. The derivative is encoded as WebP using descending quality fallback and must fit the 5 MB stored-image limit. SHA-256 and processed dimensions are recorded independently; re-encoding strips source metadata such as EXIF/GPS.
- Protected multipart image upload endpoint requires fresh employee credentials, validates file signature and actual decodability, locks the unit to enforce the 10-image limit, and persists original and processed BLOBs plus one immutable ownership record atomically. Both stored representations retain independent MIME, length and SHA-256 values.
- Private image retrieval endpoint streams only the requested original or processed BLOB after ShopSession, active-Shop ownership and fresh employee credential/profile validation. Responses are private, no-store and carry an ETag derived from the stored SHA-256.
- EF migration generation, model snapshot update, PostgreSQL application and integration tests for registration, checklist snapshot and re-inspection workflows.
- Deferred required-attribute completeness enforcement at transaction commit.
- Full lifecycle/deferred integrity triggers for reservation, ownership, transfer, handover, return, restock and disposal.
- SaleItem exact-unit relationship, sale ownership, handover and warranty.
- Exact-unit reservation, transfer and return children. These remain follow-up work subject to their STOCK/FIN dependencies.
- Customer-facing guarantee terms and warranty issuance remain gated by legal review.

## Checklist ownership boundary

Inspection checklists are defined and controlled externally, not administered by PcHouseStore. The application is responsible only for consuming the applicable externally maintained definition during inspection and preserving an immutable snapshot of the checklist version and results. No checklist-management UI, API, command or permission is in scope. The source of external definitions and the operational provisioning/synchronization mechanism are intentionally unresolved and must be decided before implementing that integration; do not assume an API, file import, seed process or other transport.

## Validation status

No local build, test, migration generation or database update is claimed by this implementation log. Validate the combined EF model and generated migration locally before applying it. Incorporate SQL support files into the migration and review generated SQL for PostgreSQL 16 before database update.

## Image representation contract

A photo is counted as one logical unit attachment. Each attachment retains two immutable private `StoredImage` records: the byte-for-byte original upload and a server-decoded, resized/compressed display derivative. The unit-image ownership record must explicitly reference both records; the 10-photo limit applies to the ownership record, not to the two blobs. Normal inventory display uses the processed derivative. Historical Sale/handover/guarantee/complaint references resolve to the original version. Both blobs retain independent content type, length and SHA-256 metadata. The current one-blob ownership mapping is not sufficient; update the EF model and obtain migration authorization before enabling upload. Do not silently replace or delete either representation.
