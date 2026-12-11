# Feature: Cross-Shop ServiceOrder Transfer

**Status:** DRAFT — BR-01 through BR-17 business rules and transfer lifecycle approved 2026-11-21; technical/data approval and audit governance remain OPEN
**Owner:** Product Owner

## 1. Objective and scope

Transfer an existing service order from one Shop to another within the same Company while preserving financial history and recording responsibility changes. This SPEC covers the Shop-to-Shop transfer command, custody, financial liability, parts/reservations and audit trail. It does not cover Product stock transfers, which have a separate lifecycle.

## 2. Legacy references

| Type | Path | Class/method | Evidence |
|---|---|---|---|
| Swing View | `views/modals/TransferingOrderModal.java` | transfer form/action | CONFIRMED by discovery: requests employee credential and target Company. |
| Controller | `controllers/ServiceOrderController.java` | `transferServiceOrderController` | CONFIRMED by discovery: delegates transfer to DAO. |
| DAO | `dao/ServiceOrderDAO.java` | `transferServiceOrderDAO` | CONFIRMED by discovery: changes Company reference on the existing order and persists an `OrderNote`. |
| Model | `models/ServiceOrder.java` | Company relationship | CONFIRMED by discovery: existing order is reassigned to destination Company. |
| Model | `models/OrderNote.java` | order note association | CONFIRMED by discovery: transfer note is persisted. |
| Enum/config | `enums/OrderStatus.java` | status values | See [service-order lifecycle discovery](../01-discovery/service-order-lifecycle.md); transfer-specific status effect is not established. |

Legacy source references are recorded in `specs/01-discovery/deep-dive-findings.md` from inspection of the legacy repository. Exact source line numbers and complete call-chain review remain to be added during final discovery.

## 3. Existing behavior (CONFIRMED)

- The desktop transfer dialog prompts for an employee credential and a target Company.
- The controller delegates to the DAO.
- The DAO changes the existing ServiceOrder's Company reference and writes an OrderNote.
- The target web requirement is transfer between Shops of one Company. The legacy Company target therefore cannot be carried over literally.

## 4. Business rules

| ID | Rule | Evidence | Status |
|---|---|---|---|
| BR-01 | Source and destination are Shops belonging to the same Company. | One-Company/multiple-Shop decision; transfer requirement | DECIDED |
| BR-02 | Destination assumes operational responsibility after an accepted transfer; future transactions use destination Shop. | Product-owner decision recorded in discovery | DECIDED |
| BR-03 | Settled transactions remain attributed to the source Shop. | Product-owner decision recorded in discovery | DECIDED |
| BR-04 | Outstanding balance and held/unapplied deposit liability move through an audited internal event and do not create a cash receipt. | Product-owner decision recorded in discovery | DECIDED |
| BR-05 | The source Shop records dispatch and the transfer enters `IN_TRANSIT`. The destination Shop must physically receive the device, record its condition and any observations, and confirm acceptance. Only then does the transfer enter `RECEIVED` and operational responsibility move to the destination. If the device does not arrive or a discrepancy is found, the transfer remains pending and responsibility does not change automatically. | Product Owner approval, 2026-11-21 | DECIDED |
| BR-06 | On transfer acceptance, release active service-part reservations at the source Shop; the destination may create new reservations only against its own available stock. Parts already physically received by the source remain there unless moved through a separately recorded physical Product stock transfer. Outstanding procurement requests remain attributed to the source Shop until formally amended with the supplier; they do not move automatically with the ServiceOrder. The destination Shop becomes responsible for arranging any parts still required to complete the service. | Product Owner approval, 2026-11-21 | DECIDED |
| BR-07 | A ServiceOrder may be transferred from lifecycle statuses `CREATED`, `IN_PROGRESS`, `AWAITING_PARTS`, `FIXED` or `NOT_FIXED`. Transfer is not allowed after physical customer handover (`PICKED`) or cancellation (`CANCELLED`). `FINISHED` is a legacy-only status and is not part of the target lifecycle. Existing payments (partial or full), deposits (held or applied), recorded refunds, open complaints and pending procurement activity do not by themselves block transfer; their existing financial and operational records remain governed by their owning feature rules and the approved transfer-liability rules. `REFUNDED` is a financial outcome/event, not a lifecycle status. | Product Owner approval, 2026-11-21; service-orders.md target lifecycle | DECIDED |
| BR-08 | EMPLOYEE, MANAGER and ADMIN may initiate a transfer from the source Shop. EMPLOYEE, MANAGER and ADMIN may accept it at the destination Shop. Each protected command requires a fresh direct credential challenge from the acting employee; the backend validates active status, Company membership, the employee's role and source/destination Shop context. | Product Owner approval, 2026-11-21; employee-management authorization model | DECIDED |
| BR-09 | Before dispatch, the source Shop may cancel the transfer. After dispatch, the source Shop cannot cancel it unilaterally. The destination Shop may reject physical receipt and must provide a reason; rejection does not automatically cancel the transfer or change ServiceOrder responsibility. The transfer remains pending until the source Shop records physical return of the device or both Shops complete and document an agreed resolution. No automatic cancellation or closure occurs due to timeout. | Product Owner approval, 2026-11-21 | DECIDED |
| BR-10 | Maintain an immutable, append-only audit history for the transfer. Each event records the transfer ID, ServiceOrder ID, source and destination Shop IDs, previous and resulting state/action, acting employee ID and employee-name snapshot, timestamp, and references to related financial-liability events. Rejection and cancellation events include the mandatory reason; destination receipt/acceptance events include the recorded device condition and observations; return or agreed-resolution events include their supporting references and outcome. Events cannot be edited or deleted. Transfer audit visibility is read-only for any authenticated user holding a valid ShopSession for an active Shop in the same Company, as defined by BR-16; the reader need not be an active employee and no employee identity/challenge is required. Events are append-only and not deletable/purgeable through the application; retain indefinitely by default with no automatic purge per BR-17. Legal retention limits and any required anonymization remain subject to separate legal/data-governance approval. | Product Owner approval, 2026-11-21; read-access scope approved 2026-12-01 | DECIDED — event payload and ShopSession read scope; OPEN — retention governance |
| BR-11 | Destination acceptance (`RECEIVED`) must atomically update the ServiceOrder's current Shop, transfer eligible outstanding balance and held/unapplied deposit liability through a non-cash internal financial event, release source-Shop service-part reservations, update transfer state and append the required audit/ServiceOrder history. If any operation fails, the complete transaction rolls back. Settled payments remain attributed to the source Shop and are not recreated or moved. | Product Owner approval, 2026-11-21 | DECIDED |
| BR-12 | For each ServiceDeposit, transfer only its actual outstanding held/unapplied liability at acceptance, derived from immutable deposit events and applications—not the original amount received or target amount. Previously applied, refunded or forfeited amounts are excluded. `RELEASED` means administrative unhold/release only and does not extinguish the financial obligation or reduce transferable liability. Actual extinguishment is recorded as `FORFEITED`, with a mandatory reason and the authorization required by the deposit lifecycle; it reduces the liability. Preserve immutable origin Shop and all receipt/payment history; update only current responsible Shop and transfer net outstanding liability. | Product Owner approval, 2026-11-21 | DECIDED — net-liability and RELEASED/FORFEITED distinction |
| BR-13 | Each deposit is transferred independently. Calculate and move only that deposit's own outstanding held/unapplied balance; do not pool, redistribute, offset or reallocate balances between deposits. Preserve every prior application against its original deposit and its original ServiceOrder allocation. Partial applications remain historical and are not recalculated or moved to another deposit as part of Shop transfer. | Product Owner approval, 2026-11-21 | DECIDED |
| BR-14 | At transfer acceptance, treat the ServiceOrder's outstanding customer balance and each ServiceDeposit's outstanding liability as separate financial components. Transfer the ServiceOrder balance exactly once using the authoritative `balance_due`/financial-ledger calculation, which already reflects settled payments and deposit applications credited to the order. Separately transfer only each deposit's remaining held/unapplied liability under BR-12/BR-13. Never add deposit applications to `balance_due` again, subtract them twice, or include the same amount in both components. Their combined values must reconcile to the underlying order and deposit ledgers without overlap. | Product Owner approval, 2026-11-21 | DECIDED |
| BR-15 | On successful acceptance, create one immutable `ServiceOrderTransferFinancialEvent` for the transfer, separate from cash/payment transactions. It records the source/destination Shops, ServiceOrder, acting employee ID and name snapshot, timestamp and currency, and has component detail for the transferred ServiceOrder outstanding balance and each independently transferred deposit liability, with references to the underlying financial ledger records. It must be uniquely linked to one transfer/acceptance and created in the same atomic transaction as Shop/liability reassignment. It does not create cash movement, drawer activity, a receipt or a `PaymentTransaction`. | Product Owner approval, 2026-11-21 | DECIDED — business record and audit requirements; unique transfer-ID constraint and aggregate-version concurrency strategy approved; remaining schema subject to technical approval |
| BR-16 | Any user with a valid `ShopSession` for any active Shop in the same Company may view the complete ServiceOrder transfer record, regardless of Shop and without proving active employee status or performing a fresh employee credential challenge. The read-only record includes operational history, rejection/return reasons, device condition/observations, financial transfer header and component amounts, deposit-level details and source-ledger references. The backend derives `CompanyId` from the authenticated `ShopSession`; client-supplied Company/Shop scope is ignored or rejected. This grant does not provide ServiceOrder detail/customer/device/line access, payment or deposit commands, stock access, transfer commands, or permission to alter/delete events. Transfer initiation, dispatch, acceptance, rejection, return and cancellation remain protected by BR-08 and require fresh direct employee credential validation. | Product Owner approval, 2026-12-01 | DECIDED — Company-wide ShopSession read access; retention policy remains OPEN |
| BR-17 | Transfer operational, financial and audit events are append-only and must not be edited, deleted or purged by application users or ordinary application jobs. Keep them in the database indefinitely by default; do not implement automatic expiry/purge. Any legally required retention limitation, restriction or personal-data anonymization must follow a separately approved legal/data-governance process, preserve financial and operational traceability to the greatest extent lawfully permitted, and never silently rewrite event history. Exact legal retention periods and anonymization procedures are not established by this product decision. | Product Owner approval, 2026-11-21 | DECIDED — no application deletion/automatic purge; legal retention/anonymization governance remains OPEN |

### 5.1 Approved relational-integrity strategy (technical review 1)

The Product Owner approved the following PostgreSQL relational-integrity strategy on 2026-11-21. These are schema-design requirements; they do not authorize production DDL or application implementation:

- Store `company_id` on the transfer aggregate. Enforce composite FKs `(service_order_id,company_id) -> service_order(id,company_id)`, `(source_shop_id,company_id) -> shop(id,company_id)` and `(destination_shop_id,company_id) -> shop(id,company_id)`. Every non-null lifecycle actor column must reference `(employee_id,company_id) -> employee(id,company_id)`. Enforce distinct source/destination Shops with a CHECK constraint.
- At transfer creation, lock the ServiceOrder row in the same transaction and verify that its current Shop is the declared source Shop and that its Company matches the transfer. This is a creation-time invariant; do not bind the transfer permanently to the mutable current `service_order.shop_id`.
- Expose the transfer's stable candidate key `(id,service_order_id,source_shop_id,destination_shop_id,company_id)`. Transfer-event and financial-event header rows carry `company_id` and reference this exact tuple; their employee actor references are Company-scoped composite FKs.
- Carry `service_order_id` on financial-event component lines and use composite FKs to ensure the line belongs to its event and any referenced deposit belongs to that same ServiceOrder. Include `currency_code` in the financial-event header candidate key and line FK so currency equality is enforced by the FK rather than an invalid cross-table CHECK.
- Enforce line shape and non-negative amount with CHECK constraints; use partial unique indexes to prevent duplicate order-balance and per-deposit liability lines. A deferred transaction-end constraint must ensure exactly one `ORDER_BALANCE` line exists, including when its amount is zero. Deposit-liability lines represent only deposits with positive remaining held/unapplied liability.

The relational review additionally requires `service_order_transfer_event` to expose the candidate key `UNIQUE(id,service_order_id,company_id,actor_shop_id)`. The `actor_shop_id` column is part of this key because each ServiceOrderHistory transfer reference must prove that its immutable `shop_id` matches the ShopSession responsible for that exact transfer action. Add a partial unique index on `(service_order_transfer_id) WHERE event_type='TRANSFER_RECEIVED'` and a B-tree index on `(service_order_id,event_type)`. Each accepted transition appends exactly one immutable `TRANSFER_RECEIVED` event; later return transitions do not remove that evidence. The ServiceOrderHistory row for each user-visible transfer action references its exact transfer event through `service_order_transfer_event_id`, allowing one History entry per transfer action. The complete physical schema, trigger implementation and final PostgreSQL integration verification remain DATA-05 gates; the approved `READ COMMITTED`/canonical row-lock/version/idempotency strategy is not open. See [Proposed Relational Database Model](../02-architecture/database-model.md), section 4, for the candidate constraints.

For the accepted transfer event, store an explicit nullable `financial_event_id` rather than a generic/untyped financial reference. The `TRANSFER_RECEIVED` event must reference the one `service_order_transfer_financial_event` created by that acceptance; enforce a composite FK/candidate-key relationship that proves the financial header belongs to the same transfer, ServiceOrder, Company, source Shop and destination Shop. A row-local CHECK must require `financial_event_id` for `TRANSFER_RECEIVED` and prohibit it for event types that do not create the acceptance financial snapshot. The financial-event header remains unique per transfer. This relationship is part of the approved logical design; exact column ordering, candidate-key names and PostgreSQL DDL remain DATA-05 implementation details.

### 5.1.1 Approved financial-event linkage and snapshot immutability (technical review 3)

The Product Owner approved the following rules on 2026-12-01. They are logical/schema-design requirements and do not authorize application implementation or migrations:

- `service_order_transfer_event` has an explicit nullable `financial_event_id`. The immutable `TRANSFER_RECEIVED` event references exactly the `service_order_transfer_financial_event` created by that acceptance. A composite FK/candidate key must prove the financial event belongs to the same transfer, ServiceOrder, Company, source Shop and destination Shop. `TRANSFER_RECEIVED` requires this reference; other event types must not carry it. The financial-event header is unique per transfer, so one acceptance cannot create or reference multiple financial snapshots.
- The transfer's original identity (`service_order_id`, `company_id`, `source_shop_id`, `destination_shop_id`) is immutable from creation. Once acceptance commits, the financial snapshot values (`open_balance_transferred` and `held_deposit_liability_transferred`) are immutable as well. The same applies to every field in the financial-event header and its component lines, including currency, component type, deposit identity, amount and source-ledger references.
- After acceptance, the transfer aggregate may still change only to support its approved post-acceptance lifecycle/version metadata (for example, return dispatch and return receipt actor/timestamps and resulting status). Such lifecycle changes must not rewrite transfer identity or accepted financial snapshots. Corrections, if ever required, must be represented by a separately approved, append-only compensating/audit mechanism; never update or delete the original accepted financial event or lines.
- Enforce these invariants in the application command boundary and at the database boundary (trigger, privileges or equivalent). EF change tracking/SaveChanges guards alone are not sufficient. Financial-event headers, lines and transfer audit events reject UPDATE/DELETE by ordinary application roles/jobs. The precise PostgreSQL enforcement mechanism and integration tests remain DATA-05 gates.

### 5.1.2 Approved source-ledger reference and deposit-currency strategy (technical review 4)

The Product Owner approved the following logical design on 2026-12-01. It extends the four core transfer entities with one normalized source-reference table; it does not authorize production DDL, EF Core implementation or migrations.

- Add `service_order_transfer_financial_event_line_source`, a child of a financial component line. A component line may have multiple source-reference rows; each row identifies exactly one source record through explicit nullable FK columns, never a polymorphic `source_type + source_id` pair.
- Supported source kinds:
  - `ORDER_PAYMENT`: one settled `PAYMENT` PaymentTransaction targeting this ServiceOrder and using the same currency.
  - `ORDER_DEPOSIT_APPLICATION`: one committed DepositApplication belonging to the exact ServiceDeposit and ServiceOrder, in the same currency. This represents an application already included in the canonical order balance; it must not also be counted as a deposit liability source.
  - `DEPOSIT_LEDGER_EVENT`: one immutable ServiceDepositEvent belonging to the exact ServiceDeposit and ServiceOrder, in the same currency. Include the complete set of events used to derive that deposit's accepted held-liability snapshot, including receipts and applicable dispositions; RELEASED events may be retained as audit evidence but have zero financial effect.
- The source row carries `financial_event_line_id`, `company_id`, `service_order_id`, `currency_code`, `source_kind`, nullable `payment_transaction_id`, nullable `deposit_application_id`, nullable `service_deposit_event_id`, and nullable `service_deposit_id`. A row-local CHECK enforces exactly the allowed FK shape for its source kind. The owning line/header/Company/order/currency scope is proven by composite FKs. Application-source references preserve the application's immutable processing-Shop attribution; deposit-event references preserve the event's immutable processing-Shop attribution.
- For `ORDER_PAYMENT`, the payment FK must prove same ServiceOrder and currency; deferred/source-integrity validation must additionally require kind `PAYMENT`, target ServiceOrder, and status `SETTLED`. For `ORDER_DEPOSIT_APPLICATION`, composite FKs prove the application and deposit belong to the same ServiceOrder and Company; validation requires a committed application and preserves its immutable processing-Shop attribution. For `DEPOSIT_LEDGER_EVENT`, composite FKs prove event/deposit/order/Company identity; the event's immutable processing-Shop attribution is retained as part of the source evidence. Validation confirms the event's source, type, amount, currency and committed status against the authoritative deposit ledger.
- Add source candidate keys as required to the referenced financial tables; do not weaken existing tenant, aggregate or currency constraints. Add partial unique indexes per nullable source FK so one source record cannot be attached more than once to transfer component lines. The source-reference table and its rows are append-only and immutable after acceptance.
- An `ORDER_BALANCE` line references every settled PAYMENT transaction and every committed DepositApplication included in its canonical calculation. A `DEPOSIT_LIABILITY` line references the ServiceDepositEvent records used to calculate that exact deposit's remaining liability. Source rows explain the snapshot; they are evidence only and must never be summed as additional transfer amounts.
- Extend the ServiceDeposit candidate keys to include `UNIQUE(id,service_order_id,currency_code)` for transfer-line currency integrity and `UNIQUE(id,service_order_id,company_id)` for Company-scoped deposit references. DepositApplication exposes `UNIQUE(id,service_order_id,company_id,shop_id)`, `UNIQUE(id,service_deposit_id,service_order_id,company_id)` and `UNIQUE(id,service_deposit_id,service_order_id,company_id,shop_id)` so History and transfer source rows can preserve its immutable processing-Shop attribution and exact deposit/order/Company identity. ServiceDepositEvent carries `company_id`, `service_order_id` and immutable `shop_id`, and exposes `UNIQUE(id,service_deposit_id,service_order_id,company_id)`; its source references prove exact deposit/order/Company identity while retaining the event Shop as audit evidence. These Shop fields are historical attribution and must not be constrained to the deposit's mutable current Shop.
- The source table, candidate keys, composite FKs, partial unique indexes, source-shape CHECK constraints and any deferred source-integrity triggers are DATA-05 requirements. Exact PostgreSQL DDL, candidate-key ordering and trigger implementation remain subject to physical-model verification.

### 5.2 Approved concurrency and atomicity strategy (technical review 2)

The Product Owner approved the following PostgreSQL concurrency baseline on 2026-11-21:

- Use `READ COMMITTED` with explicit row-level locks; do not use global `SERIALIZABLE` isolation for this workflow.
- Every transfer lifecycle command that depends on or changes a ServiceOrder must lock the ServiceOrder row first, then the `service_order_transfer` row. A preliminary unlocked read may discover the ServiceOrder ID, but all state must be reread/revalidated after locks are acquired.
- Continue the canonical lock order for affected rows: ServiceOrder, transfer, deposits by ascending ID, existing payment transactions by ascending ID when needed, reservation rows by ascending ID, then ShopInventory rows by ascending ID. Acquire only relevant rows and never reverse this order.
- After locks are held, recalculate canonical `balance_due`, each deposit's remaining held/unapplied liability and active source reservations from authoritative persisted state. Do not use pre-lock reads or client-submitted financial/stock values.
- Every transfer state mutation must compare the expected aggregate `version` and increment it conditionally. Stale versions return a conflict; they are not silently reapplied.
- The idempotency claim/result, transfer state, financial event and lines, Shop/deposit ownership changes, reservation release and audit/history records commit in one transaction. An identical committed replay returns the original result; changed-payload reuse is rejected.
- A deadlock or retryable database failure may trigger a bounded retry of the entire transaction with fresh reads and the same idempotency key. Never retry only part of the workflow. Business and stale-version conflicts are not automatically retried.

The same ServiceOrder-first lock convention must be used by related payment, deposit, refund, reservation and Pickup commands; otherwise the transfer lock cannot prevent races with commands that bypass the aggregate synchronization point. Exact provider implementation and retry limits remain in DATA-05 review.

The approved ServiceOrder refund/balance rule also applies before and after a Shop transfer: settled `REFUND` and `DEPOSIT_REFUND` records do not directly change the canonical `balance_due`. A transfer snapshots the current canonical balance and each deposit's separate remaining liability after applying all qualifying credits/applications and deposit events; it must not subtract refund transactions from the order balance or count refunded deposit amounts as held liability. Any future balance-adjustment workflow requires separate Product Owner and technical approval.

## 5. Proposed redesign (REDESIGN)

Use the following approved candidate lifecycle for the transfer aggregate:

| Current state | Command / condition | Next state |
|---|---|---|
| `DRAFT` | Source dispatches the device | `IN_TRANSIT` |
| `DRAFT` | Source cancels before dispatch | `CANCELLED` |
| `IN_TRANSIT` | Destination physically receives, inspects and accepts | `RECEIVED` |
| `IN_TRANSIT` | Destination physically receives/inspects but rejects, with mandatory reason | `REJECTED` |
| `REJECTED` | Both Shops document an agreed resolution and destination still has custody; destination completes acceptance | `RECEIVED` |
| `REJECTED` | Device is dispatched back to source | `RETURN_IN_TRANSIT` |
| `RETURN_IN_TRANSIT` | Source physically receives and records the returned device | `RETURNED_TO_SOURCE` |

No other state transitions are allowed. In particular, the source cannot cancel after dispatch; a rejection alone does not return the device or change responsibility; and a rejected transfer can be accepted later only while the destination retains physical custody and both Shops record the agreed resolution. Once return dispatch begins, the destination cannot accept that same transfer. No timeout automatically changes or closes a transfer.

Only transition to `RECEIVED` transfers operational responsibility, changes the ServiceOrder's current Shop and moves the outstanding balance/held deposit liability. Those changes must commit atomically. `CANCELLED` and `RETURNED_TO_SOURCE` leave the ServiceOrder and its financial liability with the source. Preserve one ServiceOrder identity and all settled transaction attribution. Business lifecycle and the PostgreSQL `READ COMMITTED`/row-lock/version/idempotency strategy are approved. Physical DDL, provider-specific implementation and the remaining technical/data approval are still pending.

## 6. Data requirements

### Immutable acceptance evidence for cross-Shop History access

Every successful transition into `RECEIVED`, including acceptance after a documented rejection resolution, must append an immutable `service_order_transfer_event` with event type `TRANSFER_RECEIVED`. The event records the transfer ID, ServiceOrder ID, source and destination Shop IDs, acting employee identity/name snapshot and server UTC timestamp, in addition to the approved acceptance evidence (device condition/observations and related financial-event reference).

This event is durable evidence that the transfer was accepted. A later transition to `RETURN_IN_TRANSIT` or `RETURNED_TO_SOURCE` must not edit, delete or supersede it. Cross-Shop ServiceOrder History authorization uses an existence check for at least one `TRANSFER_RECEIVED` event for the ServiceOrder within the authenticated ShopSession's Company; it must not rely solely on the transfer aggregate's current status. An order with no such accepted-transition event remains ineligible for cross-Shop History access.

### Deposit liability calculation (BR-12)

For each deposit linked to the ServiceOrder, calculate the outstanding liability from authoritative, immutable deposit ledger records inside the acceptance transaction. Do not use `target_amount` or the original receipt amount as the transfer amount.

- Use the approved per-deposit formula from [Financial Model](../02-architecture/financial-model.md): `available_held = settled_receipts - applied - settled_refunds - approved_forfeitures`. Start from deposit receipts whose linked `DEPOSIT_RECEIPT` transactions are `SETTLED`; subtract committed applications, settled deposit refunds and valid authorized forfeitures for this exact deposit. Pending/failed/voided transactions do not count.
- The deposit event ledger is the reconciliation trail. Its referenced transaction/application validates the event and must not be counted a second time. Currency must match; result must be non-negative. Any duplicate, missing, inconsistent or unsupported ledger evidence blocks transfer acceptance.
- Include only the remaining amount that is still held/unapplied and represents an outstanding obligation. A materialized held-balance mismatch also blocks acceptance pending explicit reconciliation; do not auto-correct.
- `RELEASED` is an administrative unhold/release only. It does not extinguish the obligation and must not reduce the deposit's outstanding liability or transferable amount.
- Reconcile each deposit independently; never pool, offset or reallocate between deposits. `RELEASED` has zero financial effect and is never subtracted from liability.
- `FORFEITED` records actual extinguishment of the customer's deposit entitlement/obligation. It requires a mandatory reason and the authorization required by the deposit lifecycle; its amount reduces outstanding liability.
- Never use `RELEASED` as a synonym for forfeiture. Preserve both events in the immutable ledger.
- Transfer each deposit's net outstanding liability and update its current responsible `shop_id` to the destination; preserve immutable `origin_shop_id`, original receipt transaction, applications, refunds, forfeitures and all historical events.
- The sum of per-deposit outstanding liabilities must reconcile to the deposit-liability component recorded in the transfer's internal non-cash liability event. The ServiceOrder outstanding balance is transferred once from the canonical `balance_due`/financial-ledger result, which already reflects any deposit applications credited to the order. The remaining held/unapplied liability is calculated separately per deposit. Do not add applied amounts to `balance_due` again or include any amount in both components. Each deposit is calculated independently: never pool, offset, redistribute or reallocate one deposit's balance to another. Existing partial/full applications remain attached to the original deposit and retain their original allocation; transfer does not rewrite or replay them.

If the ledger is inconsistent, contains unresolved events, or cannot determine the outstanding liability unambiguously, acceptance must fail and roll back; it must not guess or silently write off the difference.
The transfer acceptance command must also fail closed if the ServiceOrder balance or any linked deposit has an unresolved reconciliation finding, or if its required reconciliation scope is `INCOMPLETE`. A previous `PASSED` run is evidence only for its recorded scope/check-set version; the acceptance transaction must still recalculate and validate authoritative ledgers under the approved locks.

### Internal financial transfer event (BR-15)

Create one `ServiceOrderTransferFinancialEvent` header per successfully accepted transfer, with one or more component detail rows:

- Header: transfer ID (unique), ServiceOrder ID, source and destination Shop IDs, acting employee ID and immutable employee-name snapshot, occurrence timestamp and currency code.
- Component details: component type (`ORDER_BALANCE` or `DEPOSIT_LIABILITY`), amount, optional ServiceDeposit ID (required for a deposit-liability component), and references to the authoritative source ledger records used in the calculation.
- Exactly one `ORDER_BALANCE` component represents the canonical ServiceOrder `balance_due` transferred. Each deposit-liability component represents one deposit's own net outstanding liability; do not aggregate multiple deposits into one detail row.
- The sum of detail amounts must reconcile to the header totals and source ledger snapshots. Keep source references sufficient to explain the calculation later.
- The event is an internal reassignment of responsibility, not a payment: it must not create a `PaymentTransaction`, cash receipt, cash movement, drawer entry, invoice payment or provider transaction.
- Enforce one financial transfer event per accepted transfer (unique transfer ID) and append-only immutability. Link it from the transfer acceptance audit event and retain the financial event ID in the transfer record or event payload.

Create the header and detail rows inside the same acceptance transaction described above. If any event/header/detail insert or reconciliation check fails, roll back the entire acceptance. A retry must resolve to the same accepted transfer/event and must never create a second financial event.

### Atomic acceptance and liability handoff (BR-11)

The destination's acceptance command is one database transaction. The implementation must:

1. Begin a transaction. If necessary, perform an unlocked read only to discover the ServiceOrder ID; then lock the `service_order` row first and the `service_order_transfer` row second using `SELECT ... FOR UPDATE`, following the approved canonical lock order. Re-read and validate all transfer/order state after both locks are held.
2. Validate the current transfer state and allowed transition, expected version, source/destination relationship to the same Company, current ServiceOrder ownership/status, destination Shop context, fresh employee credential authorization, and recorded physical receipt/condition/explicit acceptance.
3. Recalculate two non-overlapping components from authoritative records inside the transaction: (a) the ServiceOrder outstanding balance exactly once from canonical `balance_due`/financial-ledger data, including settled payments and deposit applications already credited; and (b) each deposit's remaining held/unapplied liability independently under BR-12/BR-13. Never add applied deposit amounts to `balance_due` again or count any amount in both components. Do not trust client-supplied totals. Preserve settled PaymentTransactions and their source-Shop attribution.
4. Record a non-cash, immutable internal liability-transfer event with source/destination, amounts and references to the underlying balance/deposit records. Do not create a cash receipt, cash movement or new payment transaction.
5. Release active service-part reservations at the source Shop as required by BR-06.
6. Update the ServiceOrder's current `shop_id` to the destination and update the current Shop ownership of eligible held/unapplied deposits, without changing their immutable origin or rewriting historical receipt/payment attribution.
7. Append the transfer acceptance event and the corresponding ServiceOrder history/Note, including the acting employee and financial-event references; set the transfer to `RECEIVED` and persist the resulting version.
8. Commit only after every operation succeeds. Any validation, persistence, concurrency or audit failure must roll back all changes, leaving the transfer unaccepted and all operational/financial responsibility at the source.

The command must be safe under retries and concurrent requests: a repeated acceptance must not duplicate the liability event, release stock twice, or transfer the Shop twice. Use the `service_order_transfer.id` as the stable identity for the single financial handoff event, enforced by a unique constraint on `service_order_transfer_financial_event.service_order_transfer_id`. Protect transfer state changes with optimistic concurrency using the aggregate `version`: every command supplies/uses the expected version and performs a conditional update that increments it; if no row matches, reject as stale/concurrent and reload current state. The acceptance transaction must also enforce the unique event constraint; the unique key is the final database safeguard against duplicate financial handoff. Use the shared `idempotency_record` for request replay protection where applicable, without storing credentials/secrets in its request hash. The financial event is a liability reassignment, not a cash transaction. Only outstanding balance and held/unapplied deposit liability move; settled payments and historical transactions remain with the source.

Candidate records: `ServiceOrderTransfer` (order, Company, source Shop, destination Shop, status, lifecycle timestamps, server-resolved employee actor references, `version`) and append-only transfer events. Employee actors are resolved through fresh direct credential validation for each protected command; do not create or persist employee-action authorization tokens or authorization records. Each event retains the approved BR-10 audit payload, including immutable employee attribution and links to related financial-liability events. Financial liability movement is represented separately from cash transactions and linked to the source balance/deposit ledger evidence. The relational-integrity and concurrency strategies in Sections 5.1 and 5.2 are approved; physical DDL/provider implementation and final technical/data approval remain pending.


### Physical persistence model — technical proposal (DATA-05)

The following five-table model (four core transfer entities plus one normalized source-reference table) is the approved direction for detailed technical review. It does not authorize production DDL, EF Core implementation or migrations. The feature remains DRAFT until technical and data-model approval is recorded.

#### 1. Transfer aggregate — `service_order_transfer`

Retain the existing aggregate as the mutable lifecycle record:

- Primary key `id`; scope and ownership columns `company_id`, `service_order_id`, `source_shop_id`, `destination_shop_id`.
- Current `status`, `version`, lifecycle actor IDs and UTC timestamps.
- The stable candidate key is `UNIQUE(id, service_order_id, source_shop_id, destination_shop_id, company_id)`.
- Composite FKs enforce ServiceOrder, source Shop, destination Shop and every non-null lifecycle actor within the same Company. Enforce `source_shop_id <> destination_shop_id`.
- The aggregate remains mutable only through version-checked lifecycle commands. It is not an append-only event table.
- `open_balance_transferred` and `held_deposit_liability_transferred` are acceptance snapshots, not authoritative ledgers. They are populated atomically on acceptance, reconcile to the financial detail rows, and become immutable once the transfer reaches `RECEIVED`.

#### 2. Operational audit — `service_order_transfer_event`

Create one immutable row for every successful lifecycle transition:

- `id`, `company_id`, `service_order_transfer_id`, `service_order_id`, `source_shop_id`, `destination_shop_id`, `actor_shop_id`.
- Event type, previous/resulting state, acting `employee_id`, immutable employee-name snapshot and server UTC timestamp. `actor_shop_id` is derived from the authenticated `ShopSession` at command time; the session Shop must be either the transfer's source or destination Shop, as appropriate for that action.
- Mandatory reason for rejection/cancellation; physical condition and observations for receipt/acceptance; return and agreed-resolution evidence where applicable.
- Nullable `financial_event_id`, populated exactly for `TRANSFER_RECEIVED` and NULL for all other event types.
- Composite FK to the transfer's complete candidate key, composite FK `(actor_shop_id, company_id)` to Shop, and composite FK from actor `(employee_id, company_id)` to Employee. A CHECK requires `actor_shop_id` to equal `source_shop_id` or `destination_shop_id`; application authorization validates the session Shop against the endpoint required by the specific action.
- Composite FK `(financial_event_id, service_order_transfer_id, service_order_id, company_id)` to the matching financial-header candidate key, proving that the acceptance event references the financial header for the same transfer/order/Company.
- Candidate key `UNIQUE(id, service_order_id, company_id, actor_shop_id)` so a ServiceOrderHistory row can enforce that its `shop_id` equals the Shop responsible for this transfer action.
- Business indexes: partial unique `(service_order_transfer_id) WHERE event_type = 'TRANSFER_RECEIVED'` and B-tree `(service_order_id, event_type)` for accepted-transfer evidence lookup. These do not replace FK-support indexes.
- FK-support indexes: B-tree `(service_order_transfer_id, service_order_id, source_shop_id, destination_shop_id, company_id)` for every event row; B-tree `(actor_shop_id, company_id)` for the Shop FK; and partial B-tree `(financial_event_id, service_order_transfer_id, service_order_id, company_id) WHERE financial_event_id IS NOT NULL` for the optional financial-header FK. All referenced relationships use `ON DELETE RESTRICT`.
- A later return does not delete or replace the original `TRANSFER_RECEIVED` event.

#### 3. Financial handoff header — `service_order_transfer_financial_event`

Create exactly one immutable header for a successfully accepted transfer:

- `id`, `company_id`, `service_order_transfer_id`, `service_order_id`, source/destination Shop IDs.
- Receiving employee ID and immutable name snapshot, server UTC occurrence timestamp and `currency_code`.
- Unique `service_order_transfer_id` to enforce one financial handoff per transfer.
- Composite FK to the complete transfer candidate key with `ON DELETE RESTRICT`; employee FK is Company-scoped and restrictive.
- Candidate keys `UNIQUE(id, service_order_id, company_id, currency_code)` for component-line Company/order/currency integrity and `UNIQUE(id, service_order_transfer_id, service_order_id, company_id)` for the acceptance-event reference.
- This record is a transfer of financial responsibility only. It must never create a `PaymentTransaction`, receipt, cash movement, drawer entry or provider transaction.

#### 4. Financial components — `service_order_transfer_financial_event_line`

Create component detail rows in the same transaction as the header:

- `id`, `financial_event_id`, `company_id`, `service_order_id`, `currency_code`, component type, amount and nullable `service_deposit_id`.
- Expose candidate key `UNIQUE(id, company_id, service_order_id, currency_code)` for source-reference rows.
- `ORDER_BALANCE` requires a null deposit reference; `DEPOSIT_LIABILITY` requires a non-null deposit reference. Amounts are non-negative.
- Composite FK `(financial_event_id, service_order_id, company_id, currency_code)` references the financial-header candidate key with `ON DELETE RESTRICT`.
- Deposit-liability rows use `(service_deposit_id, service_order_id, company_id, currency_code)` to reference the exact deposit/order/Company/currency tuple with `ON DELETE RESTRICT`. Add the corresponding combined candidate key to `service_deposit`. `service_deposit_id` is nullable only for `ORDER_BALANCE` and required for `DEPOSIT_LIABILITY`.
- Business uniqueness: partial unique indexes enforce at most one `ORDER_BALANCE` row per event and at most one `DEPOSIT_LIABILITY` row per event/deposit. FK-support: add `(service_deposit_id, service_order_id, company_id, currency_code) WHERE service_deposit_id IS NOT NULL`.
- Exactly one `ORDER_BALANCE` row is required, including when its amount is zero. Each deposit with positive outstanding held/unapplied liability has exactly one row; deposits with zero liability have none.
- Keep one row per deposit; never pool deposit liabilities.

#### History relationship

`service_order_history.service_order_transfer_event_id` must be a real composite FK `(service_order_transfer_event_id, service_order_id, company_id, shop_id)` to `service_order_transfer_event(id, service_order_id, company_id, actor_shop_id)`, with restrictive delete behavior. This enforces that the History entry's immutable `shop_id` is the same Shop session that performed the transfer action. A partial unique index on the non-null source column enforces one History entry per transfer event/action. Manual notes and corrections may continue to have no source event, as defined by the ServiceOrder History rules.

#### 5. Financial component source references — `service_order_transfer_financial_event_line_source`

Create one row per exact source record used to derive a component snapshot; a component line may have multiple source-reference rows:

- `id`, `financial_event_line_id`, `company_id`, `service_order_id`, `currency_code`, `source_kind`, nullable `payment_transaction_id`, nullable `deposit_application_id`, nullable `service_deposit_event_id`, nullable `service_deposit_id`.
- Allowed source kinds are `ORDER_PAYMENT`, `ORDER_DEPOSIT_APPLICATION` and `DEPOSIT_LEDGER_EVENT`. A CHECK requires exactly the corresponding FK shape: `ORDER_PAYMENT` populates only `payment_transaction_id`; `ORDER_DEPOSIT_APPLICATION` requires both `deposit_application_id` and `service_deposit_id`; `DEPOSIT_LEDGER_EVENT` requires both `service_deposit_event_id` and `service_deposit_id`. All unrelated source FKs are NULL; generic/untyped source IDs are prohibited.
- `ORDER_PAYMENT` references a settled `PAYMENT` transaction targeting the same ServiceOrder and currency. `ORDER_DEPOSIT_APPLICATION` references a committed application and its exact deposit/order. `DEPOSIT_LEDGER_EVENT` references an immutable event and its exact deposit/order; event currency is enforced through the referenced deposit's currency key.
- Composite FK `(financial_event_line_id, company_id, service_order_id, currency_code)` references the component-line candidate key `(id, company_id, service_order_id, currency_code)` with `ON DELETE RESTRICT`. Composite FKs to PaymentTransaction, DepositApplication, ServiceDepositEvent and ServiceDeposit use `ON DELETE RESTRICT`. Composite FKs prove the source row belongs to the same financial component line, Company, ServiceOrder, exact deposit and currency. Add the required combined ServiceDeposit candidate key `UNIQUE(id,service_order_id,company_id,currency_code)`, the ServiceOrder-targeted PaymentTransaction key `UNIQUE(id,service_order_id,company_id,currency_code)`, and the deposit-targeted PaymentTransaction key `UNIQUE(id,service_deposit_id,shop_id,company_id,currency_code)`. Partial unique indexes on each populated source FK prevent one source fact from being attached more than once, but do not prove source completeness. Add non-unique FK-support indexes `(financial_event_line_id, company_id, service_order_id, currency_code)` and `(service_deposit_id, service_order_id, company_id, currency_code) WHERE service_deposit_id IS NOT NULL`; these are separate from business uniqueness.
- An ORDER_BALANCE line references all settled PAYMENT transactions and committed DepositApplications included in its balance calculation. A DEPOSIT_LIABILITY line references the complete set of ServiceDepositEvents used to calculate that deposit's net held liability. RELEASED events may be referenced for audit completeness but contribute zero.
- Source references are immutable evidence and are never added as separate monetary components. Deferred validation confirms source kind, target, settlement/commit state, currency and amount against authoritative records, and compares the complete persisted source-reference set with the full eligible ledger set. For ORDER_BALANCE, this means every settled ServiceOrder PAYMENT and every committed DepositApplication included in canonical balance_due. For each DEPOSIT_LIABILITY line, it means every qualifying ServiceDepositEvent for that exact deposit. Reject omitted, extra, duplicate, wrong-target or ineligible sources even if totals match. Do not count a payment/application twice when its corresponding deposit event is also referenced.

### PostgreSQL enforcement and immutability — technical proposal (DATA-05)

Use declarative constraints first; reserve triggers for cross-row invariants that cannot be expressed by CHECK, FK or UNIQUE constraints.

| Enforcement | Tables / timing | Required behavior |
|---|---|---|
| Append-only guard | `service_order_transfer_event`, `service_order_transfer_financial_event`, `service_order_transfer_financial_event_line`, `service_order_transfer_financial_event_line_source`, `service_order_event`, `service_order_history`; BEFORE UPDATE OR DELETE | Reject mutation/deletion for ordinary application/database roles. Corrections are new History rows, never edits. No ordinary job or user can purge events. |
| Financial completeness | Financial-event header, detail and source-reference rows; AFTER INSERT/UPDATE/DELETE constraint triggers, `DEFERRABLE INITIALLY DEFERRED` | At transaction end, require exactly one ORDER_BALANCE row; reconcile it to the transfer's accepted order-balance snapshot; reconcile deposit-line sum to the held-deposit-liability snapshot; verify each positive-liability deposit has exactly one matching line while zero-liability deposits have none; and compare each line's persisted source-reference set with the complete eligible ledger set, not merely aggregate totals. Validate Company, currency and ServiceOrder ownership through composite keys. |
| Accepted snapshot integrity | `service_order_transfer`; transition to RECEIVED | Once accepted, prevent changes to the two transferred amount snapshots and the transfer's immutable identity/source/destination. Lifecycle state/version and subsequent return events remain governed by the approved state machine. |

The deferred financial-completeness validator must recalculate each deposit independently from authoritative persisted ledger evidence using BR-12/BR-13, including settled receipts less committed applications, settled refunds and approved forfeitures; RELEASED has no liability effect. It must compare the complete source-reference set with the eligible ledger set and fail closed on omitted, extra, duplicate, wrong, inconsistent or unresolved source evidence, even when aggregate totals match. It validates the acceptance snapshot at commit and does not replace the command's ServiceOrder-first locks or authoritative calculation.

Trigger functions must be deterministic, safe to execute more than once per transaction, inspect affected OLD/NEW aggregate identities as applicable and validate final persisted state rather than relying on statement order. Their locking behavior must preserve the approved canonical lock order. Under PostgreSQL READ COMMITTED, DATA-05 must prove that deferred validation sees competing committed state after lock waits; do not assume MVCC visibility without a concurrency test.

Trigger creation and teardown must be owned by versioned EF Core/Npgsql migrations. Any exceptional maintenance bypass is outside ordinary application operation, must use a separately controlled privileged role/process and preserve audit evidence; no application-level bypass flag or ordinary job permission is permitted.

### Required PostgreSQL verification before DATA-05 approval

Run integration tests against the supported PostgreSQL 16+ version with separate database connections where concurrency is involved. At minimum verify:

- Composite FK rejection for cross-Company Shop, Employee, ServiceOrder and deposit references.
- Duplicate accepted-event and duplicate financial-header rejection.
- History source FK and one-entry-per-event uniqueness.
- Rejection of UPDATE/DELETE against every append-only table, including direct SQL using the ordinary application role.
- Deferred trigger rejection for missing/duplicate ORDER_BALANCE rows, missing/extra deposit-liability rows, incorrect component totals, currency mismatch, duplicate/missing source references and inconsistent source ledgers.
- Successful zero-valued ORDER_BALANCE row with no zero-liability deposit rows.
- Atomic rollback when header, detail, audit, History or reconciliation validation fails.
- Concurrent acceptance, stale aggregate version, repeated idempotent replay and deadlock/transient retry behavior.
- Runtime EF Core/Npgsql metadata and generated SQL agree with the approved candidate keys, FKs, checks, indexes and triggers.

SQLite and EF InMemory are not substitutes for these PostgreSQL-specific checks. Do not generate or apply production migrations until the technical/data approval and DATA-05 gates are complete.

## 7. API contracts

Candidate commands: create transfer request, dispatch, accept/receive, reject, agree-and-accept after rejection, dispatch return, confirm return receipt, and cancel before dispatch. Every command must validate current transfer state, physical-custody preconditions and Shop ownership on the server and be idempotent under duplicate submission. The transition table in Section 5 is exhaustive; invalid transitions must be rejected. DTO fields, routes and error codes remain OPEN pending technical approval.

**Read authorization:** any transfer read endpoint or screen that returns the complete transfer record (including operational events, financial header/components and source-ledger references) must accept any valid `ShopSession` for an active Shop in the same Company. Derive Company scope only from the session. Do not require employee identity, active-employee proof or a fresh employee credential challenge for reads. This is read-only and does not broaden command authorization. Exact route/DTO/error contracts remain open for technical approval.

## 8. UI flows and states

Source-Shop flow: create, review and dispatch; cancel only while `DRAFT`; track all in-transit, rejected and return states. Destination-Shop flow: inspect physical device, record condition/observations, then accept or reject with a reason. After rejection, both Shops may document an agreement and destination may accept only if it still has custody, or destination may dispatch the device back. Source confirms physical return. Only `RECEIVED` moves Shop and financial responsibility.

## 9. Acceptance criteria

- [ ] AC-01: Transfer is restricted to two Shops in the same Company.
- [ ] AC-02: Historical settled transactions remain attributed to their original Shop.
- [ ] AC-03: Outstanding balance and eligible held deposit liability are reconciled through a non-cash audited event.
- [x] AC-04: Physical custody, device condition/observations and explicit destination acceptance are recorded before destination operational ownership begins.
- [ ] AC-05: Parts, procurement and authorization behavior match approved policies.
- [x] AC-06: Duplicate or concurrent commands cannot create multiple transfers or move liability twice; the financial event is unique by transfer ID and state changes use the aggregate version for optimistic concurrency.
- [x] AC-08: Transfer lifecycle follows only the approved transitions in Section 5; cancellation is pre-dispatch only, rejection requires a reason, and no timeout auto-closes a transfer.
- [x] AC-09: A rejected transfer can be accepted only after documented agreement while destination retains custody, or returned through `RETURN_IN_TRANSIT` and source-confirmed `RETURNED_TO_SOURCE`.
- [x] AC-10: Only `RECEIVED` changes current Shop and transfers outstanding balance/held deposit liability atomically; cancellation and return to source leave responsibility at source.
- [x] AC-11: Acceptance recalculates liability from authoritative records and commits Shop reassignment, liability event, eligible deposit ownership, source reservation release, transfer state and audit/history records in one transaction; any failure rolls back all changes.
- [x] AC-12: Retries/concurrent acceptance cannot duplicate financial liability events or stock reservation release; the unique transfer-ID constraint and version-checked state transition protect the handoff; settled payment history remains attributed to source.
- [x] AC-13: Each deposit transfers only its ledger-derived outstanding held/unapplied liability; applied, refunded and forfeited amounts are excluded, origin and historical records remain unchanged, and unresolved ledger inconsistencies block acceptance.
- [x] AC-14: `RELEASED` is administrative only and does not reduce liability; only a valid `FORFEITED` event with mandatory reason and required authorization extinguishes liability.
- [x] AC-15: Each deposit's liability is calculated and transferred independently; no pooling, offsetting, redistribution or reallocation between deposits occurs, and historical applications remain attached to their original deposit.
- [x] AC-16: ServiceOrder `balance_due` and each deposit's outstanding held/unapplied liability are transferred as separate, non-overlapping components. Deposit applications already credited to `balance_due` are never counted again in the deposit transfer or added to the order balance.
- [x] AC-17: One immutable non-cash financial transfer event is created per accepted transfer, with an order-balance component and a separate detail for each transferred deposit; it references source ledger records and creates no payment, receipt or drawer movement.
- [x] AC-18: Every active Company employee, regardless of role or Shop, can view the complete operational and financial transfer history in read-only mode; view access does not grant command or mutation permissions.
- [x] AC-19: Transfer audit and financial events cannot be edited/deleted by application users or purged by ordinary application jobs; no automatic purge is implemented. Legal retention/anonymization is handled only through a separately approved governance process.
- [ ] AC-07: Every transition is attributable to an employee authorization and timestamp.

## 10. Test scenarios

Test the exhaustive transition matrix, including invalid transitions; cancel-before-dispatch; prohibited cancel-after-dispatch; reject with mandatory reason; agreed acceptance after rejection while destination retains custody; prohibit acceptance after return dispatch; return dispatch and source receipt; no timeout closure; atomic Shop/liability handoff only on `RECEIVED`; forced rollback on failure at each transaction stage; retry/concurrent acceptance idempotency; unique financial-event transfer ID; expected-version conditional update and stale-version rejection; immutable `TRANSFER_RECEIVED` evidence is appended on every successful acceptance and remains present after return-to-source; cross-Shop History authorization succeeds after a prior acceptance regardless of the transfer's current status and fails without an acceptance event; no duplicate liability event or reservation release; settled history preservation; per-deposit net liability reconciliation (including partial applications, refunds, forfeitures, administrative `RELEASED` events and authorized `FORFEITED` events); verify `balance_due` already reflects credited deposit applications and no amount is double-counted or omitted across the two components; verify no pooling, offset, redistribution or reallocation and preservation of historical application-to-deposit links; audit event completeness and stale-state handling; company-wide read visibility for all employee roles with no mutation rights; immutability/no app delete/no automatic purge; exactly one financial transfer event per accepted transfer; component-to-ledger reconciliation; no PaymentTransaction/cash/drawer side effects;

## 11. Open questions

- [x] What exact event establishes physical custody and destination acceptance? Destination records physical receipt, device condition and observations, then explicitly confirms acceptance; this transitions the transfer to `RECEIVED`.
- [x] Which source-Shop reservations, parts and procurement requests move, release or remain behind? Release source reservations; destination can reserve its own available stock; received parts stay at source unless physically transferred through the stock-transfer workflow; open procurement requests remain at source until supplier amendment; destination arranges remaining parts.
- [x] Which ServiceOrder statuses and financial states are eligible? Eligible lifecycle statuses: `CREATED`, `IN_PROGRESS`, `AWAITING_PARTS`, `FIXED`, `NOT_FIXED`; `PICKED` and `CANCELLED` are excluded. Payments, deposits, refunds, open complaints and procurement activity do not independently block transfer.
- [x] Who can initiate/accept, and does each side require a fresh employee challenge? All three profiles may initiate at source and accept at destination; each command requires a fresh direct employee credential challenge.
- [x] Can a dispatched transfer be rejected, cancelled or timed out, and how are liabilities reversed? Source may cancel only before dispatch; destination may reject receipt with a mandatory reason; after dispatch there is no unilateral source cancellation and no automatic timeout closure. The transfer remains pending until physical return is recorded or both Shops document an agreed resolution. Financial liability does not move before destination acceptance.
- [x] What is the approved event/audit payload? Every immutable event records transfer/order IDs, both Shop IDs, action and previous/resulting state, employee ID/name snapshot, timestamp, relevant financial-event references, and action-specific reasons, device condition/observations or return/resolution references. Events cannot be edited or deleted.
- [x] What transfer states and transitions govern dispatch, acceptance, rejection and physical return? See the exhaustive lifecycle table in Section 5.
- [x] How is Shop and financial responsibility handed over? In one atomic destination-acceptance transaction as specified in BR-11 and Section 6; settled payments remain attributed to source.
- [x] Which deposit amount moves? Only each deposit's actual outstanding held/unapplied liability, net of applied/refunded/forfeited amounts. `RELEASED` is administrative and preserves liability; `FORFEITED` extinguishes it with reason and required authorization.
- [x] Are deposits pooled or reallocated during transfer? No. Each deposit is transferred independently; prior applications remain attached to the original deposit and are not redistributed.
- [x] How are ServiceOrder balance and deposit liability reconciled? Transfer canonical `balance_due` once, separately transfer each deposit's remaining held/unapplied liability, and never count applied amounts in both components.
- [x] What records the financial handoff? One immutable non-cash financial transfer event per accepted transfer, with separate order-balance and per-deposit detail components, source-ledger references, employee snapshot and timestamp; it is not a payment or cash event.
- [x] Who may view transfer and financial audit details? All active employees in the Company (`EMPLOYEE`, `MANAGER`, `ADMIN`) may view the complete record; this is read-only and does not expand command permissions.
- [x] What is the application-level retention behavior? Keep events append-only and immutable indefinitely by default; no application-user deletion or automatic purge.
- [ ] What legal retention periods, restrictions or anonymization procedures are required? These remain separate legal/data-governance decisions and must preserve traceability to the greatest extent lawfully permitted.

## 12. Approval

- Product approval: BUSINESS RULES APPROVED — BR-01 through BR-12, transfer state lifecycle, atomic acceptance and net deposit-liability principle, RELEASED/FORFEITED distinction and independent per-deposit treatment, non-overlapping order-balance/deposit-liability reconciliation and immutable non-cash financial transfer event and company-wide read access through any valid same-Company ShopSession approved 2026-12-01; legal retention/anonymization governance remains open
- Technical approval: PENDING
- Data-model approval: PENDING
