# DATA-05 — RefurbishedUnit implementation progress

**Status:** DATA-05 RefurbishedUnit persistence, registration, protected inspection/re-inspection, inventory listing, read-only details and private image workflows are implemented in source. EF migration `20261230023815_AddRefurbishedPersistence` and its model snapshot are generated and committed. Application of this migration to PostgreSQL is not confirmed by this progress record.  
**Integration baseline:** `main` at `7cff59d6e2651997b7cbc163b8527d2335ea31d9`; current follow-up branch: `phase5/stock-06-operational-ui`.

## Implemented in source

- Core persistence records and EF mappings for Company-scoped A/B/C grades, Company asset-code counter and one physical RefurbishedUnit per device.
- Typed category attributes, unit accessories, append-only events, acquisition-cost and sale-price history.
- Immutable inspection snapshots and versioned, Company/category-scoped inspection checklist definitions. Checklist content and version lifecycle are controlled outside PcHouseStore; the application consumes the externally maintained active definition and snapshots its version, item names, required flags and submitted results for auditability. PcHouseStore does not provide checklist authoring, version creation, activation or retirement.
- Private BYTEA image storage and unit-image ownership metadata.
- The image upload repository revalidates the persistence boundary: original/processed byte lengths, SHA-256 metadata (recomputed and compared in constant time), supported content types, WebP derivative type and positive dimensions. Inconsistent metadata is rejected before any image record is persisted; PostgreSQL integration coverage verifies hash-mismatch rejection leaves both image tables empty. This test is committed but has not been executed locally.
- Protected multipart image upload and private retrieval endpoints require fresh employee credentials; upload persists original and processed BLOBs with one immutable ownership record, while retrieval selects only the requested representation and returns private no-store responses.
- Upload hardening also reads the bounded multipart file into one exact-size byte array (without the previous MemoryStream + ToArray duplicate), verifies the declared length against the stream, and applies a per-IP concurrency limiter allowing at most two simultaneous image uploads with no queue. The existing per-IP request-rate limit remains in place.
- Multipart and concurrency controls are centralized in `RefurbishedUnitImageUploadLimits` and covered by integration tests for accepted/rejected form shapes, excessive multipart headers, per-IP partitioning, and the two-request concurrency ceiling. These tests are committed but have not been executed locally.
- HTTP integration coverage now exercises the mapped upload route through ASP.NET TestServer: unauthenticated Shop requests, valid Shop session with fresh employee credentials, missing/invalid employee credentials, successful 201 response without credential disclosure, and the 5 MB upload boundary returning 413 before the command handler is invoked. These tests are committed but have not been executed locally.
- HTTP integration coverage also exercises private image retrieval through TestServer: default processed and explicit original selection, byte/content-type fidelity, SHA-256 ETag, `private, no-store`/`no-cache` headers, `nosniff`, missing fresh employee credentials, and rejection of unsupported representations before querying. Tests are committed but have not been executed locally.
- Multipart parsing is constrained to a 5 MB file plus bounded framing overhead, one file and two credential fields, bounded multipart headers/field lengths, and a 64 KiB in-memory form-buffer threshold. Malformed or over-limit multipart input returns a controlled 413 response; Kestrel's request-body limit is set when the hosting server exposes a writable limit feature.
- PostgreSQL image-persistence integration coverage for concurrent uploads at the 10-photo boundary, transaction rollback when ownership insertion fails, Company/Shop isolation, and database-trigger rejection of UPDATE/DELETE against both original/processed blobs and the immutable unit-image ownership record. The fixture installs the DATA-05 image-limit and evidence-immutability triggers; these tests are committed but have not been executed locally.
- Company-safe composite keys and foreign keys for Product, Shop, grade, Employee, unit, attribute definition, checklist and image ownership.
- Unit status/current-Shop checks, serialized Product eligibility marker, normalized manufacturer/serial uniqueness, typed-value shape checks, and relevant lookup/history indexes.
- DbContext guards against physical RefurbishedUnit deletion and mutation/deletion of append-only inspection, history and image evidence.
- Protected registration command and API endpoint (`POST /api/v1/refurbished-units`) using authenticated ShopSession and fresh employee credential challenge.
- Protected inspection/re-inspection command and API endpoint (`POST /api/v1/refurbished-units/{id}/inspections`) using authenticated ShopSession and fresh employee credentials; validates the employee profile and records employee attribution.
- Inspection submission locks the unit, resolves the currently active checklist for the Product category, requires exactly one result per active checklist item and persists version, item names, required flags, results and notes as immutable JSON snapshots.
- Inspection hardening validates null checklist entries at both HTTP and Application boundaries. The PostgreSQL inspection trigger now enforces an exact one-to-one match between the required-item configuration snapshot and result snapshot (including item name, required flag and display order), and verifies that the persisted functional status matches mandatory PASS/FAIL/NOT_TESTED outcomes before quarantining an AVAILABLE unit. Added unit validation tests and an HTTP regression test for null result entries; these tests are committed but not executed locally.
- Added PostgreSQL integration coverage in `RefurbishedUnitInspectionPersistenceTests`: failed required checks quarantine the unit; a later passing re-inspection on the quarantined unit records a new checklist version and full result snapshot while preserving the first inspection, existing cosmetic defects and missing-accessory snapshot; both snapshots reject UPDATE/DELETE through the append-only trigger. Additional direct-SQL tests verify that missing checklist results and a functional status inconsistent with mandatory results are rejected by the database trigger, and that an inactive checklist produces no inspection row or unit-state change. These integration tests are committed but have not been executed locally.
- Inspection submission records the condition grade, functional result, cosmetic-defect snapshot and missing-accessory snapshot atomically. Failed or incomplete mandatory checks quarantine an AVAILABLE unit; a passing re-inspection does not automatically release a QUARANTINED unit.
- Registration validates active Company-scoped serialized Product, active A/B/C grade, category-scoped active attribute definitions, required attributes and typed values; creates unit, initial cost/price history, registration event and accessories atomically.
- Database-generated Company-wide asset code is retrieved after insert; duplicate manufacturer/serial identity returns a conflict.
- Company-scoped inventory listing API (`GET /api/v1/refurbished-units`) with server-side search, status/grade/category/Shop/acquisition-date filters, deterministic sorting and pagination. SOLD and DISPOSED units remain searchable.
- Read-only details API (`GET /api/v1/refurbished-units/{id}`) returns identity, Product/category, grade, status/current Shop, acquisition and sale amounts, typed attributes, accessories, append-only event and price histories, inspection snapshots and private-image metadata (not image bytes).
- Added TestServer HTTP integration coverage for the details route: Shop-session authorization, camelCase JSON serialization of the details DTO including nested inspection employee/shop attribution and image metadata, Company-scoped not-found response, invalid identifier handling, and non-disclosure of internal exception details. These tests are committed but have not been executed locally.
- Expanded TestServer HTTP coverage for the registration and inspection write endpoints: authenticated ShopSession requirements, request-to-command mapping (including employee credentials and typed registration/checklist data), rejection of null nested registration entries, successful 201 responses, mapped employee-credential failures, and password non-disclosure. These tests are committed but have not been executed locally.
- The details query now also constrains each returned attribute definition to the Product category of the inspected unit, in addition to Company and unit ownership. PostgreSQL integration coverage verifies that attributes, accessories, events, acquisition-cost history, sale-price history and processed-image metadata exclude rows from another Company or another unit. The tests are committed but have not been executed locally.
- Reviewed the details HTTP DTO and React TypeScript contract: ASP.NET Core web JSON naming aligns with the camelCase frontend types; date-only, nullable, numeric, inspection and image metadata fields have matching representations. The image gallery now closes/revokes an existing processed preview before requesting employee credentials to retrieve the original evidence, avoiding overlapping dialogs.
- Inspection history UI refinement: fallback employee attribution (`Employee #ID`) is displayed once without a duplicated identifier suffix. Inspection timestamps use semantic `<time datetime>` markup. Component tests cover fallback attribution, machine-readable timestamps and the absence of mutation controls; tests are committed but have not been executed locally.
- Added PostgreSQL integration coverage for the read-only details query: Company and unit scoping of inspection history, deterministic newest-first ordering, employee-name attribution, fallback when Person is absent or belongs to another Company, Shop-name attribution, and not-found behavior across Company boundaries. The tests are committed but have not been executed locally.
- Read-only unit details now resolve each inspection's responsible employee name through the Company-scoped Employee/Person records and display the employee ID, Shop, inspection timestamp, grade, functional result and checklist version. The details screen exposes the immutable checklist configuration, complete results and notes, known cosmetic defects, missing-accessory snapshot and inspection notes for every historical inspection; no snapshot mutation controls are provided. The Shop is now resolved to its Company-scoped display name instead of showing only its numeric identifier.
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

- PostgreSQL application of `20261230023815_AddRefurbishedPersistence` and a verified clean-database migration run; do not infer that the migration is applied from its presence in source.
- Deferred required-attribute completeness enforcement at transaction commit.
- Full lifecycle/deferred integrity triggers for reservation, ownership, transfer, handover, return, restock and disposal.
- SaleItem exact-unit relationship, sale ownership, handover and warranty.
- Exact-unit reservation, transfer and return children, SaleItem identity/ownership, handover and guarantee evidence. These remain follow-up work subject to their STOCK/FIN dependencies.
- Customer-facing guarantee terms and warranty issuance remain gated by legal review.

## Checklist ownership boundary

Inspection checklists are defined and controlled externally, not administered by PcHouseStore. The application is responsible only for consuming the applicable externally maintained definition during inspection and preserving an immutable snapshot of the checklist version and results. No checklist-management UI, API, command or permission is in scope. The source of external definitions and the operational provisioning/synchronization mechanism are intentionally unresolved and must be decided before implementing that integration; do not assume an API, file import, seed process or other transport.

- Added an HTTP-level concurrency test for image uploads: two in-flight requests from the same client occupy both permits, while a third receives 429 with `Retry-After: 60` and never reaches the upload handler. Existing PostgreSQL concurrency, ten-image cap and rollback coverage remains in place. Tests are committed but have not been executed locally.

## Validation status

No local build, test, migration generation or database update is claimed by this implementation log. Validate the combined EF model and generated migration locally before applying it. Incorporate SQL support files into the migration and review generated SQL for PostgreSQL 16 before database update.

## Image representation contract

A photo is counted as one logical unit attachment. Each attachment retains two immutable private `StoredImage` records: the byte-for-byte original upload and a server-decoded, resized/compressed display derivative. The unit-image ownership record must explicitly reference both records; the 10-photo limit applies to the ownership record, not to the two blobs. Normal inventory display uses the processed derivative. Historical Sale/handover/guarantee/complaint references resolve to the original version. Both blobs retain independent content type, length and SHA-256 metadata. The EF model and upload/retrieval source now implement this two-blob ownership contract. The database schema is not yet deployed: generate and review the EF migration only after explicit authorization. Do not silently replace or delete either representation.
