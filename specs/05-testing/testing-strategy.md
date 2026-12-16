# Testing Strategy

**Status:** DRAFT

## Backend

- Unit tests for domain invariants, calculations, validation and state transitions.
- Application tests for use-case orchestration and authorization decisions.
- Integration tests against a disposable PostgreSQL instance or equivalent CI-managed database.
- API tests for HTTP contracts, validation errors, pagination, Shop isolation and feature-specific fresh employee credential validation.

## Frontend

- Component tests with Vitest and React Testing Library.
- Form validation and accessibility checks.
- Tests for loading, empty, success and error states.
- Critical end-to-end workflows after the feature flows are approved.

## Regression

Create a traceability matrix mapping each retained legacy workflow to its source evidence, SPEC requirement, test case and approval.

## Financial and transactional tests

- Decimal precision and rounding rules.
- Partial payments and remaining balances.
- Transaction rollback when any part of composite sale/order creation fails.
- Duplicate submissions and idempotency behavior where relevant.
- Approved Shop/date cash-closing reconciliation, including opening float, settled cash receipts/refunds, cash movements, safe drops, electronic-tender separation, variance and append-only corrections.

## ServiceOrder History persistence — DATA-05 integration matrix

These provider-specific tests must run against the supported PostgreSQL version (PostgreSQL 16+) using a disposable database and real Npgsql connections. EF Core InMemory and SQLite are not substitutes for PostgreSQL constraints, partial indexes, trigger behavior or transaction isolation. Keep this matrix separate from unit tests: application validation may be tested independently, but database-integrity cases must also attempt invalid writes directly through SQL or a lower-level persistence path that bypasses command validation.

### Relational integrity and source attribution

- Persist valid History entries for each supported source type: ServiceOrderEvent, PaymentTransaction, DepositApplication and ServiceOrderTransferEvent. Verify each source is linked to the same ServiceOrder and Company and that the History `shop_id` exactly matches the source action's immutable responsible/actor Shop.
- Reject each mismatched composite reference independently: another ServiceOrder, another Company, another Shop, and a source record whose responsible Shop differs from the History row. Include a transfer scenario proving that historical source-Shop attribution remains valid after the ServiceOrder's current Shop changes.
- Verify the ServiceOrderEvent candidate key `(id,service_order_id,company_id,shop_id)` and ServiceOrderTransferEvent candidate key `(id,service_order_id,company_id,actor_shop_id)` are enforced and usable by the History composite FKs.
- Verify the PaymentTransaction and DepositApplication candidate keys and History FK column order match the immutable processing-Shop attribution defined in `database-model.md`.
- Accept History rows with no source reference (manual notes/corrections) and with exactly one source reference. Reject rows with two or more non-null source columns using the `num_nonnulls(...) <= 1` CHECK.
- Reject a second History row referencing the same source action through each of the four source FK columns. Verify the partial unique indexes use the complete composite source tuple and nullable predicate.
- Reject cross-ServiceOrder and cross-Company correction references. Reject a correction referencing itself; permit multiple corrections to the same entry and correction-of-correction chains.
- Verify the correction self-FK is immediate and NOT DEFERRABLE. Attempt to insert mutually referencing rows in one transaction and verify the first unresolved reference is rejected; confirm append-only rows cannot later be updated to create a cycle. No recursive cycle-detection trigger is required.
- Verify all History source, parent, Shop, Employee and correction relationships use restrictive delete behavior. Attempt to delete referenced ServiceOrders, source events, Shops, Employees and History parents; each operation must be rejected.

### Append-only and atomicity

- Attempt UPDATE and DELETE of ServiceOrderHistory and ServiceOrderEvent using the ordinary application database role; verify database enforcement rejects both, independently of EF Core change tracking.
- Verify privileged migration/maintenance paths are explicitly separated from ordinary application permissions and cannot be reached by application code.
- For each user-visible action that produces both a source event and a History entry, commit both atomically. Force a failure after the first write and verify rollback leaves neither record.
- Verify failed validation, authorization rejection, optimistic-concurrency conflict and transaction rollback create no History entry.
- Verify a successful idempotent command replay returns the canonical prior result and does not create another source event or History entry. Replays must still pass current authentication and authorization checks.
- Verify each successful user-visible action creates exactly one History entry, including ServiceOrder creation and transfer lifecycle actions. Internal events that are not separate user-visible actions must not create duplicate timeline entries.

### Corrections, filtering and pagination

- Verify correction entries remain immutable and are displayed beneath the exact entry they correct. Corrections of corrections must form the complete nested chain; original entries remain visible.
- Verify multiple corrections to one entry are all returned, with deterministic chronological ordering and no uniqueness restriction on `corrects_history_entry_id`.
- Verify top-level pagination returns at most 50 roots, while including the complete correction subtree for each selected root even when the total returned row count exceeds 50.
- Verify keyset pagination with equal timestamps uses `(created_at,id)` deterministically and produces no duplicate or omitted roots across successive pages.
- Verify each filter independently and in combination: entry type, employee, responsible Shop, inclusive date range and normalized filter combinations. Resolve date boundaries in the responsible Shop's business time zone and verify UTC-boundary behavior, including daylight-saving transitions where applicable.
- Verify filtering preserves context: a matching correction includes its ancestor chain; a matching parent includes its complete correction subtree. Context-only ancestors must be distinguishable from entries that match the active filters.
- Verify the cursor is rejected or treated as invalid when reused with another ServiceOrder, Company, normalized filter set or ordering.
- Verify the query plan does not paginate after a one-to-many correction join. Compare returned roots and complete correction trees against a reference result for datasets with multiple corrections and deep correction chains.

### Cross-Shop History authorization

- Before any accepted transfer, verify a valid ShopSession for a different Shop in the same Company cannot read the ServiceOrder History.
- After at least one immutable `TRANSFER_RECEIVED` event exists, verify any valid ShopSession for an active Shop in the same Company can read the complete History, regardless of the ServiceOrder's current Shop and without Employee identity or a fresh employee credential challenge.
- Verify transfer acceptance evidence remains qualifying after the transfer later reaches `RETURN_IN_TRANSIT` and `RETURNED_TO_SOURCE`; do not infer eligibility solely from the current transfer status.
- Reject cross-Company sessions, inactive-Shop sessions and invalid sessions. Verify the Company scope is derived from the authenticated ShopSession, never from client-supplied identifiers.
- Verify this History read grant does not grant ServiceOrder detail, Customer/Device/line, payment/deposit ledger, stock or command access.
- Verify History filters and cursors cannot expand the authorized ServiceOrder/Company scope.

### EF Core/Npgsql and migration verification

- Inspect generated migration SQL and runtime EF model metadata to verify every History alternate key, composite FK, FK column order, nullability, CHECK, partial unique index, restrictive delete behavior and non-deferrable correction FK matches `database-model.md`.
- Verify the migration creates and removes database-level append-only enforcement in its owned lifecycle; do not rely only on application interceptors or EF change-tracking guards.
- Verify partial-index predicates and composite uniqueness against PostgreSQL catalogs after migration. Confirm FK-support indexes exist for mandatory and nullable History relationships without redundant duplicates.
- Apply migrations to an empty disposable PostgreSQL database and to a database containing representative pre-existing ServiceOrder data. Verify migration failure rolls back cleanly and leaves the schema at the prior version.
- Use separate PostgreSQL connections for concurrent command, idempotency and History writes. Assert transaction visibility and rollback behavior from a second connection rather than relying only on a single DbContext's change tracker.

## Exit criteria

All acceptance criteria pass; high-risk workflows have automated regression coverage; security review is complete; unresolved business-critical questions are closed or explicitly excluded by approval.

## Accepted domain decisions — mandatory coverage

- One Company with multiple Shops; Shop-scoped operations and attempts to tamper with the active Shop context.
- ShopSession never includes an Employee identity; different employees can use the same active Shop session.
- Each feature-protected operation validates the acting employee's own credentials freshly in the backend, including active status, Company membership and feature-specific permission. No EmployeeActionAuthorization token/entity/endpoint is created, persisted, consumed or reused. Raw credentials are excluded from logs, request hashes, idempotency snapshots and audit payloads.
- Product-only inventory, including rejection of Service stock movements.
- One PaymentTransaction with multiple PaymentAllocation rows for combined tender; no duplicate gross recognition.
- Positive-magnitude refund transactions linked to original transactions and protected against cumulative over-refund.
- Shop/date DailyClosing behavior: concurrent duplicate-close protection within one Shop and independent closes across different Shops on the same date.
