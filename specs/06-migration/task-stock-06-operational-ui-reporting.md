# STOCK-06 — Stock operational UI and reporting

**Status:** IN PROGRESS — scope baseline recorded; implementation and validation pending  
**Depends on:** STOCK-01 through STOCK-05

## 1. Objective

Provide Shop-scoped operational visibility over quantity-tracked inventory, reservations, deficits and immutable stock movements. This is a read-only operational surface; existing stock-owning workflows remain responsible for every state change.

## 2. Scope

### 2.1 Inventory balances

- Show quantity-tracked Products belonging to the active Company and active Shop.
- Display on-hand quantity, reserved quantity and available quantity (on-hand minus reserved).
- Preserve negative on-hand and available values; do not clamp or silently normalize deficits.
- Make a deficit visible when reservations exceed on-hand stock, and distinguish it from a negative on-hand balance.
- Support product-name/SKU search and clear empty/loading/error states.
- Do not expose or aggregate another Shop's balances in this Shop-scoped screen.

### 2.2 Reservations

- Show reservation lines for the active Shop with Product, source type (Sale or ServiceOrder), source reference, requested, reserved, consumed, reversed and released quantities.
- Show remaining reserved quantity as reserved minus consumed, reversed and released.
- Include active and historically completed reservation states where needed for audit visibility; never mutate reservation data from this screen.
- Respect the existing shared reservation ledger and do not create a parallel reservation model.

### 2.3 Movement history

- Show immutable inventory movements for the active Shop, newest first.
- Include occurrence time, Product, movement kind, signed quantity delta, employee code, reason and available source references (Sale, SaleItem, reservation line or stock return).
- Support Product, movement-kind and date-range filters with bounded pagination.
- Treat movement history as append-only evidence. No edit/delete actions.

## 3. API and security

- All queries derive Company and Shop from the authenticated ShopSession; clients must not submit tenant or Shop identifiers as scope.
- Use read-only database transactions for multi-query snapshots where appropriate.
- Validate search/filter lengths, date ranges and page bounds.
- Return only the minimum fields required by the UI; do not expose credential, customer or unrelated personal data.
- Keep serialized refurbished-unit custody and transfers in their existing dedicated lifecycle. STOCK-06 quantity-tracked inventory views must not double-count serialized units.

## 4. Non-goals

- No stock adjustment, receipt, transfer, reservation, release, consumption, return or serialized-unit mutation commands.
- No automatic correction of negative balances or reservation inconsistencies.
- No cross-Shop stock aggregation or Company-wide stock dashboard unless separately approved.
- No export/report scheduling in this initial slice.

## 5. Acceptance criteria

- [ ] AC-01: A Shop sees only its own quantity-tracked inventory balances.
- [ ] AC-02: On-hand, reserved, available and deficit values are internally consistent and preserve negative values.
- [ ] AC-03: Reservation visibility uses the existing reservation ledger and reconciles with the aggregate reserved balance.
- [ ] AC-04: Movement history is Shop-scoped, filterable, paginated and read-only.
- [ ] AC-05: Movement rows expose signed deltas and source references without exposing unrelated personal data.
- [ ] AC-06: Serialized refurbished units are excluded from quantity-tracked balances and movement aggregation.
- [ ] AC-07: API, repository and frontend tests cover scope isolation, filtering, pagination, empty states and negative/over-reserved balances.
- [ ] AC-08: Build, tests and CI pass before STOCK-06 is marked complete.

## 6. Implementation sequence

1. Add read-only application contracts, validation and query handlers for balances, reservation lines and movements.
2. Implement Shop-scoped PostgreSQL read queries and API endpoints.
3. Add frontend API client and Stock workspace with balance, reservation and movement views.
4. Add backend integration and frontend component/API tests.
5. Review query plans and indexes against existing Shop/Product/time indexes; add no migration unless an evidenced query requirement needs one.
6. Update the migration backlog only after implementation and validation evidence exists.
