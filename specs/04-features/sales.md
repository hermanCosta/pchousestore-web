# SALES-01 — Sales and Sale Payments

**Status:** IMPLEMENTATION IN PROGRESS — common-sale creation, Sale stock reservations, shared-ledger payment receipts, full-settlement stock consumption and employee-confirmed delivery are implemented and CI-validated on `phase4/fin-01-payment-receipts`. Remaining: cancellation after settled payments or delivery, refunds and physical return workflows. This SPEC is subordinate to the approved shared financial and stock contracts; it does not introduce a parallel payment ledger.
**Type:** Shop-scoped commercial workflow.
**Depends on:** AUTH-01/AUTH-02, CAT-01, DATA-02, Employee Management, STOCK-01/02, FIN-01.
**Related work:** [Financial Model](../02-architecture/financial-model.md), [Stock and Refurbishment](../02-architecture/stock-and-refurbishment.md), [Employee Management](employee-management.md), [STOCK-02 Sale reservation extension](../06-migration/task-sales-stock-reservation-extension.md), REF-01.

## 1. Objective and scope

Provide a Shop-scoped workflow to create and manage common sales of Company catalogue Products, record SaleItems and customer association, show the amount due, accept payment through the shared financial ledger, explicitly reserve/release stock, and record customer delivery only after full settlement.

This feature owns Sale and SaleItem identity, commercial snapshots, lifecycle and delivery. FIN-01 owns PaymentTransaction, PaymentAllocation, settlement, refunds and the canonical financial balance. STOCK owns reservations, movements, consumption and returns. Do not create a second payment table or stock ledger.

Refurbished-unit sales and instalment plans are handled by REF-01 / FIN-01 and are not implicitly enabled by this common-sale workflow.

## 2. Legacy references

Legacy repository: https://github.com/hermanCosta/pchousestoremvn, branch `main`.

| Type       | Source path                                                              | Class / method             | Evidence                                                                                                           |
| ---------- | ------------------------------------------------------------------------ | -------------------------- | ------------------------------------------------------------------------------------------------------------------ |
| Swing view | `src/main/java/com/pchouse/pchousestoremvn/views/NewSaleView.java`       | sale form and `createSale` | Customer/contact capture, Product/Service selection, quantities, line totals, total/due display and sale creation. |
| Swing view | `src/main/java/com/pchouse/pchousestoremvn/views/OrderSaleListView.java` | sale listing               | Legacy sale listing and operational entry point.                                                                   |
| Controller | `.../controllers/SaleController.java`                                    | Sale operations            | Legacy Sale orchestration.                                                                                         |
| DAO        | `.../dao/SaleDAO.java`                                                   | create/update Sale         | Legacy transactional persistence.                                                                                  |
| Models     | `.../models/Sale.java`, `SaleProdServ.java`, `SalePayment.java`          | Sale, lines and payments   | Legacy data structures; legacy payment model is not reused.                                                        |
| Enum       | `.../enums/SaleType.java`                                                | `COMMON`, `REFURB`         | Legacy sale classification.                                                                                        |

## 3. Existing behavior (CONFIRMED)

The inspected legacy form supports a customer, multiple Product/Service lines, whole-number quantities, unit/line totals, total and remaining amount. Customer lookup uses phone; email is optional. The legacy create path sets status `PICKED` and type `COMMON`. This status behavior is not copied: the target separates payment settlement from physical delivery. Legacy payment persistence is not authoritative and must not be reused.

## 4. Approved target business rules

| ID    | Rule                                                                                                                                                                                                                                                                                                   | Source                                                           | Status  |
| ----- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ---------------------------------------------------------------- | ------- |
| BR-01 | Each Sale belongs to one Company and one Shop. Company/Shop are derived from authenticated ShopSession; never trust client-supplied ownership.                                                                                                                                                         | domain-model.md; DATA-02                                         | DECIDED |
| BR-02 | Customer and catalogue definitions are Company-shared. Validate all references against the active Shop's Company.                                                                                                                                                                                      | CAT-01; DATA-02                                                  | DECIDED |
| BR-03 | A Sale contains one or more immutable-at-settlement line snapshots. Product quantities are positive whole numbers; Service lines do not create stock movements.                                                                                                                                        | stock-and-refurbishment.md                                       | DECIDED |
| BR-04 | Persist currency as EUR and monetary values as C# `decimal` / PostgreSQL `NUMERIC(19,2)`. Preserve unit-price and description snapshots so catalogue changes do not rewrite historical sales.                                                                                                          | financial-model.md                                               | DECIDED |
| BR-05 | Payment is recorded only through FIN-01 PaymentTransaction / PaymentAllocation. Only SETTLED incoming PAYMENT transactions contribute to the Sale balance. PENDING, FAILED, VOIDED and REVERSED transactions do not settle the Sale.                                                                   | financial-model.md                                               | DECIDED |
| BR-06 | Partial payments are allowed and recorded. A Sale with a positive outstanding balance is not eligible for delivery.                                                                                                                                                                                    | Product Owner confirmation 2026-12-14; financial-model.md        | DECIDED |
| BR-07 | A common Sale may be delivered only when its canonical outstanding balance is exactly zero after settled payments. The delivery command must revalidate settlement under the shared transaction/locking rules; the UI state is not authoritative.                                                      | Product Owner confirmation 2026-12-14                            | DECIDED |
| BR-08 | Creating a Sale does not implicitly reserve stock. Reservation is an explicit employee-authorized STOCK operation tied to the Sale and exact SaleItem.                                                                                                                                                 | stock-and-refurbishment.md                                       | DECIDED |
| BR-09 | Partial payment does not consume stock. When the Sale balance reaches zero through settled payments, all Product stock for the Sale is consumed atomically; active reservations are consumed first. Quantity-tracked stock may become negative; serialized refurbished units may not.                  | stock-and-refurbishment.md                                       | DECIDED |
| BR-10 | Reservation, delivery, settlement and stock consumption are separate concepts. Full payment enables delivery but does not itself assert that physical handover has occurred. Delivery is a separate explicit, idempotent, employee-authorized command.                                                 | Product Owner confirmation 2026-12-14; stock/financial contracts | DECIDED |
| BR-11 | Payment refunds are separate outgoing transactions under FIN-01, with fresh MANAGER/ADMIN challenge, original-tender constraints and per-allocation refund caps. A refund does not itself assert physical return or restock.                                                                           | financial-model.md                                               | DECIDED |
| BR-12 | Physical returns and restocking use STOCK's selected return and inspection/disposition workflow. A Sale refund/cancellation never automatically creates a stock return.                                                                                                                                | stock-and-refurbishment.md                                       | DECIDED |
| BR-13 | Every employee-protected operation derives Company, Shop and employee identity on the backend and validates a fresh direct employee code/password challenge. `EMPLOYEE`, `MANAGER` and `ADMIN` may create/edit sales, reserve/release Sale stock, cancel an eligible unpaid Sale, and record delivery. | Product Owner confirmation 2026-12-14; employee-management.md    | DECIDED |
| BR-14 | Every successful Sale command that changes business state commits its structured record, immutable event/history and applicable stock/financial effects atomically. Retries use idempotency keys; failed operations create no partial effects.                                                         | architecture conventions; FIN-01/STOCK contracts                 | DECIDED |

## 5. Proposed target workflow

1. Create a common Sale for the active Shop and a Company customer, with one or more Product/Service lines and price/description snapshots.
2. Sale creation does not reserve stock. An employee may explicitly reserve eligible Product quantities through STOCK.
3. Record one or more partial/full payments through FIN-01. Multiple tender allocations belong to one PaymentTransaction when submitted as one payment operation.
4. While the canonical balance is positive, the Sale remains awaiting payment and delivery is blocked.
5. Once the canonical balance is zero, Product stock consumption is committed atomically with the settlement operation, consuming active reservations first and recording any permitted quantity-stock deficit.
6. A separate employee-authorized delivery command records actual customer handover. It is unavailable until full settlement is verified server-side.
7. Refunds and physical returns remain separate workflows. No refund, cancellation or return silently rewrites prior payments or stock movements.

## 6. Data requirements

Initial Sale aggregate requires CompanyId, ShopId, CustomerId, currency code, lifecycle/delivery state, created/updated timestamps and immutable event attribution. SaleItem requires SaleId, catalogue item reference, item-kind snapshot, description/name snapshot, integer quantity, unit-price snapshot and line-total snapshot. Monetary precision is NUMERIC(19,2). Enforce tenant-safe composite foreign keys and Shop/Company scope consistent with existing persistence conventions.

The shared financial ledger owns payment and balance facts. The Stock module owns Sale-linked InventoryReservation / InventoryReservationLine and InventoryMovement. Avoid polymorphic source IDs where concrete Sale/SaleItem foreign keys can be added. Preserve immutable processing-Shop attribution on every payment and stock movement.

## 7. API contracts

Exact routes and DTOs are to be implemented alongside the owning command slices. Required command semantics:

- Create Sale: `POST /api/v1/sales`. ShopSession, Company-scoped customer/catalogue validation, fresh employee challenge, `Idempotency-Key`, atomic Sale/SaleItem/event persistence. All three profiles are permitted. Implemented; no stock reservation or movement is created by this command.
- Read/list Sale: `GET /api/v1/sales`. Shop-scoped; never accept CompanyId/ShopId as authority from the client. Supports search, status, created-date range and bounded page/pageSize. All three profiles are permitted. The financial balance projection remains FIN-01-owned and is not duplicated in this response.
- Initial UI: the authenticated Sales workspace exposes Shop-scoped listing, Sale creation and expandable Sale details. Quantity-tracked Product lines expose explicit reserve/release controls with fresh employee challenge and idempotency; other line types do not. The details panel shows settled amount and balance due, accepts CASH/CARD receipts through FIN-01, and exposes a two-stage employee-confirmed delivery action only after full settlement. Unpaid cancellation requires a reason, fresh employee challenge and explicit confirmation; settled or delivered Sales cannot be cancelled through this flow.
- Reserve/release: STOCK-owned commands reference the exact SaleItem through `POST /api/v1/sales/{saleId}/items/{saleItemId}/reservations` and `POST /api/v1/sales/{saleId}/items/{saleItemId}/reservation-releases`. Both require a fresh employee challenge and `Idempotency-Key`; Company/Shop and employee identity are backend-derived. All three profiles are permitted. Reservation is partial up to currently available stock and the uncommitted SaleItem quantity; release cannot exceed remaining active reservation. Both operations use the shared reservation ledger/counter and append a SaleEvent. They do not change on-hand quantity or create inventory movements.
- Record payment/settlement: `POST /api/v1/sales/{saleId}/payments`; FIN-01-owned command, shared CASH/CARD allocations, fresh employee challenge, Shop-enabled tender validation and `Idempotency-Key`. The canonical balance is calculated from settled shared-ledger PAYMENT transactions. Full settlement consumes all quantity-tracked Product stock atomically through the Stock-owned consumer, consuming active reservations first and recording permitted negative quantity-stock balances. The Sales details UI exposes this receipt workflow. No Sale-specific payment table.
- Cancel unpaid Sale: `POST /api/v1/sales/{saleId}/cancellations`; mandatory reason, fresh employee challenge and idempotency. Only OPEN Sales with no settled/pending payments or consumed stock can be cancelled. Active reservations are released atomically without changing on-hand quantity; a `SALE_CANCELLED` event stores reason, employee snapshot, timestamp and released quantity. Sales with settled payments require a separately authorized refund; consumed/delivered stock requires a separate return workflow.
- Deliver: `POST /api/v1/sales/{saleId}/deliveries`; fresh employee challenge, idempotency key, zero-balance guard, verified Product stock-consumption ledger, concurrency-safe atomic `SALE_DELIVERED` event and delivery timestamp. All three profiles are permitted. The UI requires an explicit final confirmation and displays the employee/time returned by the command.
- Cancel: all three profiles may cancel an unpaid Sale, releasing active reservations atomically. Cancellation after any settled payment remains a separate unresolved business flow and must not be inferred.
- Refund/return: FIN-01 and STOCK-owned commands respectively. Refund authorization remains governed by FIN-01 (MANAGER/ADMIN); this SALES-01 permission decision does not override it.

## 8. UI flows and states

Common Sale workspace: create Sale, select/search Customer and catalogue entries, edit line quantities before settlement, view immutable price snapshots and totals, show settled amount and outstanding balance from the shared financial ledger, and expose explicit stock reservation actions. The details panel accepts CASH/CARD receipts with cash tender/change or external card-terminal approval reference and a fresh employee challenge. Unpaid Sales expose a reasoned, employee-confirmed cancellation action that releases active reservations without changing on-hand stock; cancellation is blocked after any settled payment or stock consumption. Delivery is available only at zero balance; the UI first asks the employee to begin delivery, then requires a final confirmation and fresh credentials. Successful delivery records and displays employee/time. Loading, empty, validation, conflict and retry states must be explicit.

## 9. Acceptance criteria

- [x] AC-01: Sale creation derives Company/Shop from ShopSession and rejects cross-Company customer/catalogue references.
- [x] AC-02: Sale creation persists Sale and SaleItems atomically with immutable price/description snapshots.
- [x] AC-03: Creating a Sale does not reserve or consume stock.
- [x] AC-04: Partial payments are recorded through FIN-01 and do not consume stock or permit delivery.
- [x] AC-11: SaleItem reserve/release commands use the shared STOCK ledger, require fresh employee challenge and idempotency, preserve SaleItem quantity limits, and do not change on-hand stock or create movements.
- [x] AC-12: Shop-scoped Sale details expose SaleItem identifiers and current stock reservation availability; the Sales UI allows explicit reserve/release for quantity-tracked Products only.
- [x] AC-05: Full settlement consumes Product stock exactly once, atomically with settlement; active reservations are consumed first. Quantity-tracked deficits may become negative and are represented in the inventory movement ledger.
- [x] AC-06: Delivery is rejected while balance is positive, including stale requests; the delivery aggregate lock serializes delivery against settlement and concurrent deliveries.
- [x] AC-07: Successful delivery is a separate employee-attributed, timestamped, idempotent event and cannot be duplicated; PostgreSQL integration coverage verifies concurrent same-key delivery replay.
- [ ] AC-08: Refunds do not automatically restock; physical returns use STOCK's selected inspection workflow.
- [x] AC-09: No Sale-specific payment ledger or duplicate balance formula is introduced; paid amount and balance are projected from settled FIN-01 PaymentTransactions.
- [x] AC-10: The authenticated Sales workspace lists Shop-scoped Sales and creates a Sale through the existing HTTP contract; frontend API contract tests cover authentication, payload fields, idempotency and absence of client-supplied Shop/Company scope.
- [x] AC-13: Unpaid cancellation requires a reason, fresh employee challenge and idempotency; active reservations are released exactly once without on-hand movement. Cancellation is blocked after settled payment or stock consumption; the event and persistent Sale details retain reason, employee and timestamp.

## 10. Test scenarios

Unit tests: Sale line and money validation, quantity whole-number validation, settlement/delivery eligibility, snapshot immutability.
Integration tests: tenant isolation; transactional Sale/SaleItem/event creation; no implicit reservation or stock movement; catalogue/customer snapshots; idempotent replay and request-key conflict; Shop-scoped listing, filters, pagination and Sale details; SaleItem reservation/release controls, SaleEvent attribution, shared reserved-counter reconciliation, no on-hand movement, quantity caps and replay; partial/full settlement; atomic stock consumption; negative quantity-stock balance; serialized-unit non-negativity; delivery balance guard under concurrency; no implicit restock on refund.
Frontend tests: Sale creation validation, line editing, payment/balance projection, explicit reservation controls, delivery disabled until server-confirmed settlement, confirmation and error/conflict states.

## 11. Open questions

- [ ] Cancellation after any settled payment or delivery remains blocked until separately approved refund/return commands exist; do not infer automatic reversal.
- [ ] Exact treatment of Service catalogue lines on a Sale (billing-only is assumed; no stock effect) and any service-specific tax snapshot details require final technical reconciliation.

## 12. Approval

- Product approval for common-sale full-payment-before-delivery: CONFIRMED 2026-12-14.
- Product approval for equal `EMPLOYEE`, `MANAGER` and `ADMIN` access to Sale creation/editing, stock reservation/release, unpaid cancellation and delivery: CONFIRMED 2026-12-14.
- Refund authorization remains FIN-01-owned; payment authorization follows its own approved financial feature rules.
- Technical approval: IN PROGRESS.
