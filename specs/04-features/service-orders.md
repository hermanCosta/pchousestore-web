# SO-01 — Service Orders

**Status:** PRODUCT DECISIONS COMPLETE — TECHNICAL RECONCILIATION IN PROGRESS (2026-11-21). Implementation authorization granted by the Product Owner in this conversation (2026-12-07); implementation remains subject to reconciliation against this SPEC and applicable approved contracts. Pickup HTTP behavior, idempotency/concurrency persistence and regression coverage are specified. Current domain/database models reflect the `EMPLOYEE` / `MANAGER` / `ADMIN` profiles and direct per-operation employee credential validation; older ADRs and authentication-persistence material are explicitly marked as historical or superseded.
**Type:** Shop-scoped operational workflow.  
**Depends on:** AUTH-01/AUTH-02, CAT-01, DATA-02, [Employee Management](employee-management.md), stock and financial policies.  
**Related work:** Stock and Refurbishment (inventory and explicit reservations), FIN-01 (payments/deposits/refunds), SO-XFER-SPEC (cross-Shop transfer), REP-01 (documents and receipts).

## 1. Objective and scope

Define the end-to-end Service Order workflow used to receive a customer's device, record the reported faults, diagnose and perform work, identify required Product parts, track technical progress, record service notes, and hand the device back to the customer.

A ServiceOrder is an operational record owned by one Shop. Customers and catalogue definitions remain Company-shared master data. The active Shop is always derived from the authenticated ShopSession.

This SPEC is limited to the Service Order workflow and its integration points. It does not redefine the financial ledger, stock ledger, cross-Shop transfer or document-generation modules. The former supplier-procurement queue is superseded; Parts to Buy is a visibility list only.

## 2. Legacy references

| Type | Source path | Class / method | Evidence |
|---|---|---|---|
| Enum | src/main/java/com/pchouse/pchousestoremvn/enums/OrderStatus.java | OrderStatus | Legacy values: CREATED, IN_PROGRESS, FIXED, NOT_FIXED, FINISHED, PICKED, REFUNDED, CANCELLED. |
| Swing view | .../views/NewServiceOrderView.java | getOrderFields, getOrderFault, getOrderProdServ, btn_save_orderActionPerformed | Booking form, required-field checks, customer/device selection, faults, Product/Service lines, optional deposit and creation note. |
| Swing view | .../views/CreatedServiceOrderView.java | updateOrderStatus, btn_save_orderActionPerformed, btn_fixActionPerformed, btn_not_fixActionPerformed, btn_depositActionPerformed, btn_transfer_orderActionPerformed | Edit existing order, add notes/deposits, mark Fixed/Not Fixed, open transfer workflow. |
| Swing view | .../views/FixedServiceOrderView.java | updateOrderStatus, payServiceOrder, btn_undo_fixed1ActionPerformed | Revert to In Progress, accept payment and open receipt flow. |
| Swing view | .../views/NotFixedOrderView.java | updateOrderStatus, pickServiceOrder, btn_pick_upActionPerformed, btn_undo_fixedActionPerformed | Revert to In Progress or record physical pickup. |
| Swing view | .../views/PickedOrderView.java | refundServiceOrder | Legacy full-refund entry point. |
| Controller | .../controllers/ServiceOrderController.java | getServiceOrderById, getAllOrders, searchOrder, addServiceOrder, updateServiceOrder, updateServiceOrderStatus, transferServiceOrderController | Read/search/create/update/status/transfer operations. |
| DAO | .../dao/ServiceOrderDAO.java | getAllOrderDAO, searchOrderDAO, addServiceOrderDAO, updateServiceOrderDAO, updateServiceOrderStatusDAO, transferServiceOrderDAO | Company-scoped legacy reads and transaction boundaries. |
| DAO | .../dao/ServiceOrderPaymentDAO.java | addOrderPaymentDAO | Payment persistence and legacy status side effect. |
| Models | .../models/ServiceOrder.java, Device.java, ServiceOrderFault.java, ServiceOrderProdServ.java, OrderNote.java, Deposit.java | Entity fields and relationships | Legacy order, device, fault, line, note and deposit structures. |

The legacy repository is https://github.com/hermanCosta/pchousestoremvn, branch main. The full package prefix for the abbreviated paths above is src/main/java/com/pchouse/pchousestoremvn/.

## 3. Existing behavior (CONFIRMED)

### 3.1 Booking and editing

- The inspected booking form requires first name, last name, contact number, device brand, device model, serial number, at least one Product/Service line and at least one Fault.
- The form can populate an existing customer or construct a new Person/Customer record.
- The form requests an employee password before creating the order. This is legacy behavior only. In the target, every protected command requires a fresh employee code + password challenge; the backend resolves and validates the employee directly. No EmployeeActionAuthorization token, entity or endpoint is used.
- The legacy order is initially created with status IN_PROGRESS, a creation timestamp, total, due amount, bad-sector integer and free-text note. The product owner has selected CREATED as the initial status for the target system.
- Device records contain brand, model and serial number. The legacy booking UI marks the brand, model and serial-number fields as required; it searches for an existing Device by serial number and reuses it when found. No serial-number uniqueness constraint was confirmed by this source inspection.
- The order can contain multiple Fault references and multiple Product/Service lines. Legacy line quantity is an integer and the persisted line stores a total amount.
- An optional initial deposit opens a payment dialog and creates a Deposit record alongside the order. The order, faults, Product/Service lines, deposit, payment rows and creation note are persisted through one DAO transaction.
- The existing-order screen permits edits to customer/device details, faults and Product/Service lines, plus an optional deposit and an update note.
- The DAO's edit implementation deletes and recreates the existing fault and Product/Service child rows. This is not an acceptable target history strategy; the web implementation must follow the target model's audit and immutable-history requirements.

### 3.2 Search and service actions

- Legacy order search matches customer first/last name, contact number, email, device brand/model, serial number and ServiceOrder ID.
- The Created/In Progress view exposes Fixed, Not Fixed, ServiceOrderHistory, Deposit, Print and Transfer actions.
- The Fixed view exposes payment, deposit, notes and an action to return the order to In Progress.
- The Not Fixed view exposes notes, deposit, pickup and an action to return the order to In Progress.
- The Picked view exposes payment history, notes, deposits and refund.
- Legacy transfer changes the Company association through transferServiceOrderDAO; the target cross-Shop transfer is handled by the separate SO-XFER-SPEC and must not copy this implementation.

### 3.3 Legacy inconsistencies that must not be copied

- ServiceOrderPaymentDAO.addOrderPaymentDAO sets the order status to PICKED and sets the picked timestamp when a payment is persisted. Payment completion and physical customer handover are different business events in the approved target model.
- NotFixedOrderView.pickServiceOrder sets the picked timestamp without changing the status. The legacy representation of pickup is therefore inconsistent across screens.
- Some legacy status-update paths set the finished timestamp while moving between work statuses. The target must use explicit event timestamps and must not treat every status change as completion.
- The legacy status and note writes are not consistently committed in one transaction. The target must persist the state change, event and required note atomically.
- CREATED, FINISHED and CANCELLED are present in the enum, but their complete active UI transitions were not established in the inspected screens.

### 3.4 Bad-sector field — legacy evidence and owner clarification

- The legacy UI labels the field `Bad Sectors`, uses an integer spinner and shows a required-field marker.
- The product owner clarified that this field represents the count of defective/bad sectors on the device HDD. It is relevant only to certain services, with operating-system installation given as an example; it must be required when one of those services is selected, not treated as universally mandatory.
- The target requirement is conditional. The exact catalogue services that trigger the requirement, how that requirement is configured, and the accepted numeric range remain open decisions.

## 4. Approved target business rules

| ID | Rule | Source | Status |
|---|---|---|---|
| BR-01 | Each ServiceOrder belongs to exactly one Shop; derive ShopId from the active ShopSession, never from browser-supplied ownership. | domain-model.md; database-model.md | DECIDED |
| BR-02 | The customer and catalogue definitions are Company-shared; all ServiceOrder writes must verify that the referenced customer/catalogue records belong to the Company that owns the active Shop. | product-owner-decisions.md; CAT-01 | DECIDED |
| BR-03 | Each employee-protected command requires the acting employee's own fresh employee-code/password challenge. The backend validates active status, Company membership and action permission at the start of command processing. Do not cache/reuse employee authentication or issue/consume an EmployeeActionAuthorization token, entity or endpoint. Once authorized, an in-flight operation may complete if the employee is subsequently deactivated. | employee-management.md | DECIDED |
| BR-04 | `EMPLOYEE`, `MANAGER` and `ADMIN` may perform ServiceOrder Pickup from either `FIXED` or `NOT_FIXED`. `EMPLOYEE` may perform the operational ServiceOrder actions defined here; `MANAGER` has the full ServiceOrder access, including cancellation and financial actions assigned to managers by FIN-01; `ADMIN` inherits the full `MANAGER` permission set. The retired `TECHNICIAN` profile is not used. | employee-management.md; Product-owner decision 2026-11-20 | DECIDED |
| BR-05 | A part requirement is linked to a Product ServiceOrderItem and uses a positive whole-unit quantity. SERVICE catalogue lines never create stock requirements. Recording or increasing a requirement never reserves stock; reservation and release are separate explicit employee-authorized stock actions, except for release as an atomic consequence of another explicit operation such as requirement removal or the approved Pickup disposition. | stock-and-refurbishment.md; ADR-013 | DECIDED |
| BR-06 | An order may enter `AWAITING_PARTS` only through an explicit status-change command initiated by an operator; an uncovered or partially reserved blocking part requirement does not change lifecycle status automatically. The operator may make this transition from `CREATED` or `IN_PROGRESS` when at least one blocking requirement is not fully reserved. The command requires fresh employee credentials and records the acting employee in the immutable event and `ServiceOrderHistory`. | Product-owner decision 2026-11-23; ADR-013; domain-model.md | DECIDED |
| BR-07 | An order in `AWAITING_PARTS` may return to `IN_PROGRESS` only through an explicit operator-initiated resume command and only when every blocking part requirement is fully reserved. Receipt or reservation alone never changes lifecycle status or restarts repair. The command requires fresh employee code/password credentials and records the server-resolved employee in the immutable event and `ServiceOrderHistory`. | Product-owner decision 2026-11-23; ADR-013 | DECIDED |
| BR-08 | FIXED requires all blocking requirements to be fully reserved and retains active reservations while the repaired device awaits payment/collection. | ADR-006; stock-and-refurbishment.md | DECIDED |
| BR-09 | Actual Product-part consumption may be recorded through an explicit employee-authorized action during `IN_PROGRESS`, limited to quantities covered by active reservations; each committed consumption immediately decreases physical Product `qty` and the corresponding active reserved quantity exactly once. For a `FIXED` ServiceOrder, when settled payments and explicitly applied deposits reduce the balance to zero, consume any remaining active reserved quantities atomically with settlement; partial payments and unapplied deposits do not. For a `NOT_FIXED` ServiceOrder, financial settlement never consumes or releases parts. At Pickup, the employee records any additional actual usage from the still-active reserved quantities, and the system consumes that quantity and releases the unused remainder atomically. Previously consumed quantities are historical and must never be consumed again. | Product-owner decisions 2026-11-23; stock-and-refurbishment.md | DECIDED |
| BR-10 | Physical pickup is a separate event from payment completion and stock consumption. PICKED must not be set merely because a payment was recorded. | ADR-006; product-owner-decisions.md | DECIDED |
| BR-11 | Financial deposits, applications, refunds and forfeitures follow FIN-01/financial-model.md. This SPEC must not introduce a parallel balance or deposit ledger. | financial-model.md | DECIDED |
| BR-12 | Financial refund and physical stock return are separate. Only selected, physically returned quantities may enter the stock-return workflow; inspection/disposition rules apply. | architecture-decisions.md; stock-and-refurbishment.md | DECIDED |
| BR-13 | The Shop has a simple, Shop-scoped Parts to Buy list with two visibly distinct sources: automatically calculated uncovered Product-part requirements from ServiceOrders and manually added reminders not planned on an order. Label each row/group as `ServiceOrder demand` or `Manual entry`; never merge manual quantities into calculated demand totals. Sort both sections by creation date descending (newest first): manual entries by their creation timestamp; ServiceOrder demand groups by the newest creation timestamp among their contributing ServiceOrders, with the contributing orders also listed newest first. Provide one search that searches Product names in ServiceOrder demand and Product-backed manual entries, and searches free-text descriptions in manual entries; update results automatically as the user types, without requiring Enter or a separate submit action. Search is case-insensitive and supports partial matches within Product names and free-text descriptions (for example, `mem` matches `Memória RAM`). When a search returns no matches, display the empty-state message `No parts found`. If both sources contain no items, display `No parts to buy yet` and keep the manual-entry action available. If only one source is empty, retain its section and show a concise `No items` message within that section. Keep results source-labeled and quantities separate. Automatic demand is grouped by Product and retains originating ServiceOrders and per-order quantities. Manual entries may select an existing Product or describe a free-text part, default quantity `1` (editable positive whole number), and use Product-catalogue URLs or entry-owned URLs as applicable. Manual entries may be duplicated, including entries referencing the same Product or using the same free-text description. Each manual entry remains independent, with its own quantity and reference URLs; do not automatically merge, group or deduplicate manual entries. A manual entry remains in the list until the operator explicitly deletes it, regardless of current stock availability or ServiceOrder reservations. Stock changes affect only calculated ServiceOrder demand, never manual reminders. Manual entries can be edited and permanently deleted. Quantity can be changed directly in the normal edit flow to any positive whole number, without a separate justification or additional confirmation; deletion is a separate explicit action. Trim leading/trailing whitespace from free-text descriptions and URL values; ignore blank URL rows rather than saving empty references. Do not create an edit-audit entry when the submitted edit makes no effective change. Deleting affects only the selected manual entry and its own URLs, never ServiceOrder requirements, events or ServiceOrderHistory. Links are informational only. An unavailable or unreachable reference URL must not hide or disable its associated part entry; the user can edit or remove the URL. The URL field is a simple operator-managed text field: the operator is responsible for entering and removing links. Do not add URL availability checks, reachability checks or special URL validation rules. No supplier, purchase, receipt or delivery tracking. | Product-owner decisions 2026-11-20 | DECIDED |
| BR-14 | Cross-Shop ServiceOrder transfer follows SO-XFER-SPEC and is not implemented as a Company reassignment shortcut. | service-order-shop-transfer.md | DECIDED |
| BR-15 | A newly created ServiceOrder starts in `CREATED`, not `IN_PROGRESS`. | Product-owner decision 2026-11-19 | DECIDED |
| BR-16 | Device serial number is mandatory at ServiceOrder booking. Brand and model remain required as in the inspected legacy booking form. Serial-number uniqueness across the Company is not decided by this rule. | Product-owner decision 2026-11-19; NewServiceOrderView | DECIDED |
| BR-17 | `badSector` represents the device HDD bad-sector count. Each Service catalogue record has a `requiresBadSectorCount` flag, defaulting to `false`. The field is mandatory when at least one selected Service has this flag set to `true`; otherwise it is optional. The count must be a whole number greater than or equal to zero. No additional upper bound is defined in this SPEC. | Product-owner clarification 2026-11-19; legacy `spn_bad_sectors` | DECIDED |
| BR-18 | ServiceOrder workflows must not edit the linked Customer's master data. Equipment and service information may be edited through the ServiceOrder edit workflow; Customer master-data changes remain in the Customers feature. Payment and handover actions must not modify those details and may only append ServiceOrderHistory. | Product-owner decision 2026-11-19 | DECIDED |
| BR-19 | Payment and customer-handover actions must not modify Customer, Device, Fault or ServiceOrder line details. They may append a separate Note; financial and handover records remain their own immutable events. | Product-owner decision 2026-11-19 | DECIDED |
| BR-20 | Pickup is allowed from either technical outcome, `FIXED` or `NOT_FIXED`, and changes lifecycle status to `PICKED` while preserving the technical outcome independently. Stock disposition differs by outcome and is defined in the Pickup command section below. | Product-owner decision 2026-11-20 | DECIDED |
| BR-21 | `EMPLOYEE`, `MANAGER` and `ADMIN` may mark a ServiceOrder `NOT_FIXED` and perform Pickup from either `FIXED` or `NOT_FIXED`. Cancellation and financial actions remain restricted to `MANAGER`/`ADMIN` where specified by this SPEC and FIN-01. | Product-owner decision 2026-11-20; employee-management.md | DECIDED |
| BR-22 | Every successfully committed user-visible action in the ServiceOrder context must append exactly one chronological, employee-attributed `ServiceOrderHistory` entry. `History` is the user-facing interface label; `ServiceOrderHistory` is the persisted entity. `ServiceOrderEvent` remains the separate internal, structured and immutable domain/audit record. Supplied free text is represented as a history-entry type, not a parallel Notes stream. The history entry and originating action commit atomically; rejected or rolled-back actions create no history entry. | Product-owner decision 2026-11-19; architecture reconciliation | DECIDED |
| BR-23 | A payment `REFUND` for a ServiceOrder is eligible only when the order has a settled incoming `PAYMENT`, a positive refundable remainder, technical outcome `NOT_FIXED`, and lifecycle status `NOT_FIXED` or `PICKED`. A `DEPOSIT_REFUND` is a separate operation for an eligible refundable held deposit under its lifecycle rules. Refund is always explicit, never automatic on Pickup, requires a fresh `MANAGER` or `ADMIN` credential challenge, follows original-tender-only and refundable-balance rules, and must be recorded in `ServiceOrderHistory`. | Product-owner decision 2026-11-19/21; FIN-01 | DECIDED |
| BR-24 | A `NOT_FIXED` device may be handed over even when the ServiceOrder has an outstanding balance or held deposit. Handover changes the lifecycle status to `PICKED` but does not settle, waive or automatically refund the outstanding amount. The financial balance and deposit remain governed by FIN-01; any eligible refund is a separate explicit `MANAGER`/`ADMIN` action. | Product-owner decision 2026-11-20 | DECIDED |
| BR-25 | Each ServiceOrder is associated with exactly one Device. Device serial number is mandatory but is not Company-unique; duplicate serial values are allowed. The operator may explicitly select/reuse an existing Device record during booking. | Product-owner decision 2026-11-20 | DECIDED |
| BR-26 | Product/Service lines cannot be added, edited, removed or repriced after the first stock reservation for the order or after any payment has been recorded (including partial payment), whichever occurs first. Before either event, line changes are permitted and must preserve the required history; issued document snapshots remain governed by REP-01. | Product-owner decision 2026-11-20 | DECIDED |
| BR-27 | `NOT_FIXED` is resumable to `IN_PROGRESS` while the device has not been handed over. `FINISHED` is not used in the target lifecycle. Cancellation is permitted only from `CREATED`, `IN_PROGRESS` or `AWAITING_PARTS`, including when payments or reservations exist; any required financial and stock adjustments must be completed through FIN-01 and the stock module. Cancellation is not permitted from `FIXED`, `NOT_FIXED` or `PICKED`. | Product-owner decision 2026-11-20 | DECIDED |
| BR-28 | ServiceOrder cancellation does not automatically refund payments, retain/forfeit deposits or create other financial adjustments. All refunds, deposit applications/forfeitures and related financial consequences are explicit actions governed exclusively by FIN-01. Cancellation releases applicable stock reservations; parts already consumed follow the inventory module's separate physical-return workflow. | Product-owner decision 2026-11-20 | DECIDED |
| BR-29 | Each Shop has its own sequential ServiceOrder display-number sequence. Every order also has a globally unique internal identifier. Display numbers are never reused, including after cancellation. Sequence allocation must be concurrency-safe. Version 1 UI language is English only; localization must remain centralized for future translations. | Product-owner decision 2026-11-20 | DECIDED |
| BR-30 | A `FIXED` ServiceOrder may return to `IN_PROGRESS` only while its balance due is greater than zero. The transition retains its active stock reservations and does not reverse financial or inventory postings. Once the balance reaches zero and reserved parts are consumed, direct reversal from `FIXED` is prohibited. Any later rework requires a separate corrective workflow and must not undo settled payments or stock movements. | Product-owner decision 2026-11-20; legacy `Undo Fixed` action constrained by target settlement model | DECIDED |
| BR-31 | Booking creates the ServiceOrder in `CREATED`; this does not mean repair work has started. An explicit start-work action moves it to `IN_PROGRESS` and requires a fresh employee code/password challenge so the acting employee is identified and recorded in the immutable event and `ServiceOrderHistory`. If diagnosis/booking identifies an unfulfilled blocking part requirement before work starts, an operator may explicitly move the order from `CREATED` to `AWAITING_PARTS` through the authorized status-change command; the shortage itself never changes status automatically. Receipt/reservation of parts does not automatically change status or start work; an explicit operator-initiated resume action is required to move from `AWAITING_PARTS` to `IN_PROGRESS`, also with fresh employee authentication. | Product-owner decision 2026-11-20 | DECIDED |
| BR-32 | Product-part requirements may be reserved partially as stock becomes available. The order remains `AWAITING_PARTS` while any blocking requirement is not fully reserved. It may resume to `IN_PROGRESS` only after every blocking requirement is fully reserved; partial reservation never permits resumption. | Product-owner decision 2026-11-20; stock reservation model | DECIDED |
| BR-33 | Parts to Buy combines an automatically recalculated projection of uncovered ServiceOrder part requirements with persisted manual entries. Automatic demand is grouped by Product with contributing ServiceOrders and per-order quantities, and changes as requirements, stock availability and reservations change. Manual entries are Shop-scoped and may reference an existing Product or use a free-text description for a part not yet catalogued. During editing, the user may change the selected Product or switch between a Product-backed entry and free text; a Product-backed entry displays that Product's catalogue reference links, while a free-text entry maintains its own links. For an existing Product, display its Product-catalogue reference links; for a free-text entry, allow the operator to add or remove reference URLs directly on that entry. Treat links as operator-maintained text; do not check URL availability or reachability. These URLs are informational only. Manual entries can be edited after creation, including changing the Product reference or switching between Product-backed and free-text modes, as well as changing quantity and applicable reference URLs; edits are audited with timestamp and acting-employee attribution. They can also be removed from the active list through a separate explicit delete action, without changing ServiceOrder data or history. Quantity changes are ordinary edits and require no separate justification or confirmation. No supplier, purchase-order, external-purchase, receipt or delivery-tracking workflow is created. | Product-owner decisions 2026-11-20 | DECIDED |
| BR-34 | `EMPLOYEE`, `MANAGER` and `ADMIN` may add, edit and remove manual Parts to Buy entries within the active Shop. All operations derive Shop scope from ShopSession and require a fresh employee code/password challenge; the backend resolves the acting employee and enforces active status, Company membership and role permission. Removal permanently deletes the manual entry and its entry-owned reference URLs; no removal history or restoration feature is required. The delete command remains Shop-scoped and requires the standard employee authorization challenge. | Product-owner decision 2026-11-20; employee-management.md | DECIDED |
| BR-35 | ServiceOrder lines support an optional fixed monetary discount per line. The discount defaults to zero, is non-negative and cannot exceed the pre-discount line amount (`quantity × unit_price`). `line_total = (quantity × unit_price) − discount`. Percentage discounts and ServiceOrder-header discounts are not supported in v1. Any permitted line edit must preserve before/after snapshots including the discount in the ServiceOrderEvent. | Product-owner decision 2026-11-24 | DECIDED |





## 5. Proposed redesign (REDESIGN)

### 5.1 Main workflow

1. Find or register the Company customer using CAT-01. The ServiceOrder workflow references the Customer and must not edit the Customer master record.
2. Register or select the device associated with the job. Brand, model and serial number are required; serial-number uniqueness is still to be decided.
3. Create the ServiceOrder in the active Shop with initial status `CREATED`, reported Faults, Product/Service lines, customer-facing description and work notes.
4. Capture the HDD bad-sector count when at least one selected Service has `requiresBadSectorCount = true` (operating-system installation is a confirmed example). The flag defaults to `false` for every Service; validate the count as a whole number greater than or equal to zero.
5. For each required Product part, create a ServicePartRequirement. Creating or increasing a requirement records demand only and never reserves stock. An employee must separately select the requirement and explicitly request a reservation quantity. Stock replenishment increases availability but does not reserve or allocate stock automatically. Partial reservations are supported. If a blocking requirement remains short, an operator may explicitly move the order to `AWAITING_PARTS`; the shortage never triggers a lifecycle transition automatically. The Parts to Buy view automatically reflects uncovered quantity; no purchase request or supplier workflow is created.
6. Record diagnosis, work notes and technical findings as append-only events/notes attributed to the employee who authorized each action. Every successfully committed ServiceOrder action (creation, edit, diagnosis, technical result, status change, part-requirement/reservation action, payment/deposit/refund, handover, cancellation or transfer) must append a human-readable `ServiceOrderHistory` entry with the action, timestamp, employee and concise result/reference. Entries cannot be edited or deleted. The corresponding structured event/financial record remains authoritative; the Note and action commit atomically. Equipment and service information may be edited through the ServiceOrder's edit workflow; Customer master data may not. Product/Service lines may be added, edited, removed or repriced only until the first stock reservation or first recorded payment, whichever happens first; after that point all line and price changes are blocked. Payment and handover actions remain notes-only with respect to order details.
7. When blocking requirements are fully reserved, explicitly resume the order to `IN_PROGRESS`.
8. When repair is complete, an authorized `EMPLOYEE`, `MANAGER` or `ADMIN` may record `FIXED` or `NOT_FIXED`. `FIXED` is rejected while a blocking requirement remains short.
9. Receive payments, record deposits, apply deposits and process refunds through FIN-01. Each committed financial action associated with the ServiceOrder appends a `ServiceOrderHistory` entry; financial ledger records remain authoritative. Payment/refund actions must not edit Customer, Device, Fault or ServiceOrder line details. When a `FIXED` order becomes fully settled, consume reserved Product parts in the same transaction as settlement. For `NOT_FIXED`, payment settlement alone never consumes or releases parts; stock usage is recorded separately during handover.
10. Perform Pickup from either `FIXED` or `NOT_FIXED`. Apply outcome-specific stock handling, fresh employee authentication, explicit confirmation, atomic event/Note persistence, idempotency and concurrency rules defined in the Pickup command section below. Pickup changes lifecycle status to `PICKED`, preserves technical outcome and never changes financial balances.
11. For a `NOT_FIXED` order, an authorized `MANAGER` or `ADMIN` may separately initiate a payment `REFUND` only when a settled incoming `PAYMENT` exists, a refundable remainder is positive, and the order's lifecycle status is `NOT_FIXED` or `PICKED` while its technical outcome remains `NOT_FIXED`. A refundable deposit balance may instead be returned through the distinct `DEPOSIT_REFUND` operation under FIN-01. Refunds are optional and explicit, never automatic on Pickup. Apply original-tender-only, refundable-balance and deposit-lifecycle rules; never refund the same funds twice. Record each committed financial action in `ServiceOrderHistory`. Physical return/stock handling remains separate and follows the stock-return policy.
12. `NOT_FIXED` may return to `IN_PROGRESS` for another repair attempt, provided the device has not been handed over. Cancellation is allowed only while the order is `CREATED`, `IN_PROGRESS` or `AWAITING_PARTS`; it may still be cancelled when payments or stock reservations exist, but all required financial and stock adjustments must be handled through FIN-01 and the stock module. Cancellation is not allowed from `FIXED`, `NOT_FIXED` or `PICKED`. Physical stock return remains a separate, permission-gated workflow.


## 5.2 Target status vocabulary

A newly created order starts in `CREATED`. `REFUNDED` is a financial event/outcome, not a ServiceOrder lifecycle status. The target lifecycle vocabulary is:

- CREATED
- IN_PROGRESS
- AWAITING_PARTS
- FIXED
- NOT_FIXED
- PICKED
- CANCELLED

`FINISHED` is a legacy status and is not used in the target lifecycle. `REFUNDED` is a financial event/outcome, not a lifecycle status. The approved lifecycle transition matrix is:

| Current status | Allowed next status | Condition |
|---|---|---|
| `CREATED` | `IN_PROGRESS` | Explicit start-work command. |
| `CREATED` | `AWAITING_PARTS` | Explicit operator-initiated status-change command, and at least one blocking Product-part requirement is not fully reserved. No automatic transition. |
| `CREATED` | `CANCELLED` | Explicit cancellation by an authorized `MANAGER` or `ADMIN`; financial and stock consequences remain separate FIN-01/stock operations. |
| `IN_PROGRESS` | `AWAITING_PARTS` | Explicit operator-initiated status-change command, and at least one blocking Product-part requirement is not fully reserved. No automatic transition. |
| `IN_PROGRESS` | `FIXED` | Technical work is complete and every blocking part requirement is fully reserved. |
| `IN_PROGRESS` | `NOT_FIXED` | The technical outcome is explicitly recorded as not fixed. |
| `IN_PROGRESS` | `CANCELLED` | Explicit cancellation by an authorized `MANAGER` or `ADMIN`; financial and stock consequences remain separate FIN-01/stock operations. |
| `AWAITING_PARTS` | `IN_PROGRESS` | Every blocking part requirement is fully reserved and an explicit resume command is authorized. Receipt/reservation alone does not resume work. |
| `AWAITING_PARTS` | `CANCELLED` | Explicit cancellation by an authorized `MANAGER` or `ADMIN`; financial and stock consequences remain separate FIN-01/stock operations. |
| `FIXED` | `IN_PROGRESS` | Only while `balance_due > 0`; active reservations remain in place. After full settlement consumes reserved parts, direct reversal is prohibited and later rework requires a separate corrective workflow. |
| `FIXED` | `PICKED` | Explicit physical customer handover. |
| `NOT_FIXED` | `IN_PROGRESS` | Explicitly resume another repair attempt before physical handover. |
| `NOT_FIXED` | `PICKED` | Explicit physical customer handover; an outstanding balance or held deposit does not block it. |
| `PICKED` | — | Terminal lifecycle status; no direct undo or cancellation. |
| `CANCELLED` | — | Terminal lifecycle status. |

All transitions not listed above are rejected. Payment settlement does not automatically change lifecycle status to `PICKED`; Pickup is a separate physical handover command. Refunds and deposit refunds are financial operations and never change lifecycle status. Each successfully committed transition must atomically persist its structured event and append-only employee-attributed `ServiceOrderHistory` entry. Authorization, stock effects, financial consequences, idempotency and concurrency rules remain governed by the relevant command contracts and FIN-01/stock specifications.

### 5.3 Proposed UI

- **Service Orders list:** search automatically (without requiring Enter) by global internal ID, Shop-scoped sequential display number, customer name/contact/email, and device brand/model/serial. Support status and creation-period filters, stable sorting and paginated results. The frontend debounces text input by approximately 300 ms; the backend remains authoritative for search, filtering, ordering, pagination and Shop isolation.
- **Create Service Order:** select or create a Customer through CAT-01, capture required device brand/model/serial, select one or more Faults, add Product/Service lines, and record initial notes. Display the HDD bad-sector count and require it only when a selected Service is configured to require it.
- **Service Order detail:** show customer/device identity, order status, reported faults, line items, payment/deposit summary supplied by FIN-01, part requirements/reservations and one chronological `History` timeline. Do not render `ServiceOrderEvent` as a second timeline.
- **Technical actions:** diagnosis, technical note, add/update part requirement, resume from AWAITING_PARTS, Fixed/Not Fixed outcomes and customer handover as separately authorized actions.
- **Settings/navigation:** proposed primary navigation entry is Service Orders; the exact placement/order must be confirmed against the current application shell before UI implementation.
- All user-facing labels, localization and date/number formats must follow the product's global language/localization decision; this feature does not introduce a new language policy.

Loading, empty, validation, conflict, authorization-denied and retry states must be specified for each command before implementation.

## 6. Data requirements

Use the logical entities already recorded in domain-model.md and database-model.md; do not create a competing physical schema in this feature SPEC.

- ServiceOrder: globally unique internal ID, Shop ownership, immutable Shop-scoped sequential display number, Customer, exactly one non-null Device, initial status `CREATED`, lifecycle status, independently persisted nullable technical outcome (including `NOT_FIXED` after status becomes `PICKED`), UTC `created_at`, nullable `picked_at` for physical handover, currency, and the nullable non-negative integer HDD bad-sector count (`badSector` in the legacy model), conditionally required by selected Service. Other lifecycle transition timestamps are derived from append-only `ServiceOrderEvent` records rather than duplicated on `ServiceOrder`.
- Financial summary: `balance_due` follows the canonical formula in [Financial Model](../02-architecture/financial-model.md): order total minus settled `PAYMENT` amounts targeting the order and committed `DepositApplication` credits. Unapplied deposit receipts, refunds, deposit refunds and internal transfer events are excluded. Payment/application commands cannot exceed the outstanding balance; any stored-vs-ledger mismatch blocks financial commands pending reconciliation.
- ServiceOrderItem: Product/Service line, whole-unit quantity for Product items, and monetary snapshot values as finalized by DATA-05. Line additions, edits, removals and repricing are blocked after the first stock reservation or first recorded payment, whichever occurs first. Before that lock, edits must preserve before/after values in the append-only ServiceOrderEvent history; removal is logical and must not hard-delete the original line. Issued document snapshots follow REP-01.
- Service catalogue configuration: each `Service` has `requiresBadSectorCount BOOLEAN NOT NULL DEFAULT FALSE`; selecting any Service with this flag enabled makes the order's HDD bad-sector count mandatory.
- ServiceOrderFault: links the order to Company-shared Fault catalogue entries. Removal of a Fault link is logical and must preserve its prior association in the append-only ServiceOrderEvent history.
- ServicePartRequirement: durable Product demand, required quantity, blocking flag and reservation state.
- ServiceOrderEvent: append-only status and operational event history with Shop, server-resolved actor Employee, previous/new state, event type/description, structured before/after payload where data is edited, and timestamp. No employee action-authorization token or authorization foreign key is stored.
- ServiceOrderHistory: the sole append-only employee-attributed user-visible timeline associated with the ServiceOrder. The interface label is `History`; the persisted entity name is `ServiceOrderHistory`. Exactly one history entry is appended for every successfully committed user-visible ServiceOrder action, including creation and linked financial/handover actions; it records the server-resolved employee name snapshot, action, timestamp and concise result/reference. Supplied free text is represented as a `MANUAL_NOTE` History entry and does not create a separate Notes stream. Entries are created atomically with their originating action and cannot be edited or deleted. `EMPLOYEE`, `MANAGER` and inherited `ADMIN` may append a note after a fresh direct credential challenge. Incorrect information is clarified by a new note; no correction, edit or delete operation is available. Keep any existing correction rows and their relationships/read-tree behavior for historical compatibility, but reject new correction references. Each History row may reference zero or one source action; manual notes have no source-action FK. Transfer lifecycle History entries reference the exact immutable `ServiceOrderTransferEvent` through `service_order_transfer_event_id`, not merely the mutable transfer aggregate, so each transfer action can have its own timeline entry. ServiceOrderEvent remains internal domain/audit evidence and is not a second user-visible timeline. No parallel BusinessNote/ServiceOrderNote/Notes stream or employee action-authorization token/foreign key is stored.
- Financial records are owned by FIN-01; stock reservation/movement records are owned by the Stock module. Parts to Buy is a visibility list only and creates no procurement records.

Money uses C# decimal and PostgreSQL NUMERIC(19,2) in EUR. Store event timestamps in UTC. Allocate a sequential display number per Shop using a concurrency-safe mechanism; never reuse numbers after cancellation. Retain a globally unique internal identifier independently of the display number. Version 1 user-facing UI is English only, with centralized localization resources to support future translations. All Shop-scoped records must have same-Shop composite FK/integrity enforcement where specified by DATA-02.

## 7. API contracts

| Method / route | Purpose | Authorization |
|---|---|---|
| GET /api/v1/service-orders | Shop-scoped paginated list and search | ShopSession |
| GET /api/v1/service-orders/{serviceOrderId} | Read order detail and history | ShopSession; same-Shop check |
| GET /api/v1/service-orders/{serviceOrderId}/history | Read the History timeline without exposing order details | Valid ShopSession for an active Shop in the same Company; allow same-Shop access, or cross-Shop access only when an immutable `TRANSFER_RECEIVED` event exists for that ServiceOrder and Company, regardless of the transfer's current status (including return-to-source) |
| POST /api/v1/service-orders | Create order and initial related records | Fresh employee code/password; EMPLOYEE, MANAGER or ADMIN |
| PUT /api/v1/service-orders/{serviceOrderId} | Update permitted order/device/line data (never Customer master data) | Fresh employee code/password; EMPLOYEE, MANAGER or ADMIN, subject to edit-state rules |
| POST /api/v1/service-orders/{serviceOrderId}/status-transitions | Execute an allowed status command | Fresh employee code/password; action-specific profile |
| POST /api/v1/service-orders/{serviceOrderId}/start-work | Explicitly start work: CREATED → IN_PROGRESS | ShopSession plus fresh employee code/password in the request; EMPLOYEE, MANAGER or ADMIN; `Idempotency-Key` header required |
| POST /api/v1/service-orders/{serviceOrderId}/mark-not-fixed | Record the NOT_FIXED technical outcome: IN_PROGRESS → NOT_FIXED | ShopSession plus fresh employee code/password in the request; EMPLOYEE, MANAGER or ADMIN; `Idempotency-Key` header required |
| POST /api/v1/service-orders/{serviceOrderId}/notes | Add a technical/operational note | Fresh employee code/password; EMPLOYEE, MANAGER or ADMIN |
| POST /api/v1/service-orders/{serviceOrderId}/diagnosis | Append a technical diagnosis observation while IN_PROGRESS | ShopSession plus fresh employee code/password in the request; EMPLOYEE, MANAGER or ADMIN; `Idempotency-Key` header required |
| POST /api/v1/service-orders/{serviceOrderId}/part-requirements | Add/update required Product parts | Fresh employee code/password; EMPLOYEE, MANAGER or ADMIN |
| POST /api/v1/service-orders/{serviceOrderId}/resume | Explicitly resume from AWAITING_PARTS | Fresh employee code/password; EMPLOYEE, MANAGER or ADMIN |
| POST /api/v1/service-orders/{serviceOrderId}/pickup | Record physical customer handover from FIXED or NOT_FIXED | ShopSession plus fresh employee code/password in the request; EMPLOYEE, MANAGER or ADMIN; `Idempotency-Key` header required |

Creation, Start Work, Diagnosis, manual History notes, Mark Not Fixed and Pickup have approved contracts. Other lifecycle transitions and remaining routes are candidates and must be approved by their owning feature specifications before implementation. FIN-01 owns payment/deposit/refund APIs; the Stock module owns inventory reservation, consumption and physical returns; SO-XFER-SPEC owns cross-Shop transfer.

### 7.1 List and detail read contracts

The two read endpoints are defined as follows. Both require a valid authenticated `ShopSession`. The active Shop and Company scope are derived exclusively from that session; client-supplied Shop/Company identifiers must never widen or override the query scope.

#### List ServiceOrders

`GET /api/v1/service-orders`

**Query parameters**

| Parameter | Type | Required | Default / rule |
|---|---|---:|---|
| `search` | string | No | Trim leading/trailing whitespace; case-insensitive partial match. Empty/whitespace-only values are treated as no search term. |
| `status` | comma-separated lifecycle status values | No | One or more of `CREATED`, `IN_PROGRESS`, `AWAITING_PARTS`, `FIXED`, `NOT_FIXED`, `PICKED`, `CANCELLED`. Invalid values are rejected. |
| `createdFrom` | ISO 8601 timestamp with offset | No | Inclusive lower bound on `createdAtUtc); normalize to UTC. |
| `createdTo` | ISO 8601 timestamp with offset | No | Exclusive upper bound on `createdAtUtc); normalize to UTC. Must be later than `createdFrom` when both are supplied. |
| `page` | positive integer | No | Default `1`. |
| `pageSize` | positive integer | No | Default `20`; maximum `100`. |
| `sortBy` | enum | No | `createdAt` or `displayNumber`; default `createdAt`. |
| `sortDirection` | enum | No | `asc` or `desc`; default `desc`. |

The `search` term must match any of the following fields within the active Shop's ServiceOrders: globally unique internal ServiceOrder ID, Shop-scoped display number, Customer name, Customer phone/contact, Customer email, Device brand, Device model or Device serial number. Text matching is case-insensitive and partial. The internal ID is matched against its canonical textual representation; the display number is matched against its decimal textual representation. A search term is applied as one OR expression across the supported fields.

When multiple statuses are supplied, the filter matches any of those statuses. Status and creation-period filters are combined with AND semantics and are applied before sorting and pagination. The date interval is half-open: `createdFrom <= createdAtUtc < createdTo`. A request with no filters returns all ServiceOrders belonging to the active Shop, subject to pagination.

Default ordering is newest first (`createdAt DESC`). `sortBy=displayNumber` orders by the Shop-scoped display number. Every ordering must include the globally unique ServiceOrder ID as a deterministic final tie-breaker in the same direction, so records do not move unpredictably between pages when primary sort values are equal. Pagination is page-based and applied after filtering and sorting. The frontend resets to page 1 whenever search, status or date filters change. The frontend debounces text input by approximately 300 ms; debounce is a client interaction detail and does not alter the HTTP contract.

**Successful response — HTTP 200 OK**

Return a page envelope:

```json
{
  "items": [
    {
      "id": "service-order-uuid",
      "displayNumber": 125,
      "status": "IN_PROGRESS",
      "technicalOutcome": null,
      "createdAtUtc": "2026-11-23T10:30:00Z",
      "customer": {
        "id": "customer-uuid",
        "name": "John Smith",
        "phone": "+353...",
        "email": "john@example.com"
      },
      "device": {
        "brand": "Dell",
        "model": "Inspiron 15",
        "serialNumber": "ABC123"
      },
      "balanceDue": 50.00
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalItems": 1,
  "totalPages": 1
}
```

The example is illustrative. `items` contains only the fields required by the list view; it must not include the full History timeline, detailed line collections or internal `ServiceOrderEvent` records. Customer email may be `null` because it is optional. `balanceDue` is the authoritative read projection from FIN-01; this endpoint must not recalculate or mutate the financial ledger. An empty result returns `items: []`, `totalItems: 0` and `totalPages: 0`, preserving the requested `page` and effective `pageSize`.

#### Read ServiceOrder detail

`GET /api/v1/service-orders/{serviceOrderId}`

The backend must resolve the identifier only within the active Shop. A missing identifier and an identifier belonging to another Shop both return the same `404` not-found response; do not disclose cross-Shop existence.

**Successful response — HTTP 200 OK**

Return the canonical ServiceOrder detail projection, including:
- ServiceOrder identity (`id`, `displayNumber`), lifecycle status, independent technical outcome, `createdAtUtc` and optional `pickedAtUtc`, currency and `badSector`.
- Customer and Device references and approved display fields. Customer and Device remain independent Company-level records; this read does not mutate either master record.
- Current, non-logically-removed ServiceOrder lines with immutable catalogue snapshots, quantities and monetary/tax snapshots, plus current Fault links with immutable display-name snapshots. The response may include `removedAtUtc` for historical line/fault rows only when the UI explicitly requests audit detail; removed rows must not be presented as current billable lines.
- The current payment/deposit summary supplied by FIN-01, including the authoritative `balanceDue`; do not create a competing financial calculation in SO-01.
- Part requirements and their current reservation/consumption projections supplied by the Stock module.
- A paginated `history` object backed exclusively by `ServiceOrderHistory`, initially containing the 50 newest top-level entries and their complete nested correction subtrees where legacy correction rows exist. Each entry exposes only approved user-facing fields: identifier, entry type, description/content, employee name snapshot, responsible Shop display name, timestamp, `isContextOnly` and nested corrections. Order top-level entries by `createdAtUtc DESC`, then History identifier DESC. The first page contains the 50 newest roots; subsequent pages retrieve strictly older roots using the stable keyset boundary `(createdAtUtc, id)` and `historyCursor`. Legacy corrections appear immediately beneath the entry they reference, retain their own original chronological metadata and keep their existing correction ordering. Include `nextCursor` when another top-level page exists; otherwise return `null`. The cursor is opaque to the client. Page size is fixed at 50 top-level entries. A complete legacy correction subtree is returned with its parent even if the response contains more than 50 total History rows.
- Do not expose `ServiceOrderEvent` as a second timeline or return internal audit payloads, credential information, authorization details or security metadata.

The detail DTO is a read projection, not an EF entity serialization. Build it from the ServiceOrder aggregate and explicit projections/joins to the Company-level `Customer`/`Person` and `Device`, the persisted ServiceOrder line/Fault snapshots, the FIN-01 financial read model, Stock read projections and the History query. Resolve the customer display name from `Person.first_name` + `Person.last_name`; phone comes from `Customer.phone_e164`, and optional email from `Person.email`. Resolve device display values from the independent `Device` row. Use ServiceOrder-owned line snapshots rather than current catalogue values. Do not add a Customer FK to Device or infer a persistent Customer/Device relationship.

The detail response is a read-only projection. It must not trigger reservation, consumption, financial, status or history writes. If a dependent module cannot provide its summary, follow the application's standard dependency/error behavior; never substitute fabricated zero balances or empty financial/stock records for unavailable data.

#### Read ServiceOrder History across Shops after transfer

`GET /api/v1/service-orders/{serviceOrderId}/history`

This endpoint returns only the paginated `ServiceOrderHistoryPageDto`; it never returns the ServiceOrder detail DTO, customer/device details, line items, financial summary, stock data or internal `ServiceOrderEvent` payloads.

**Authorization and scope**

- Require a valid `ShopSession`. Derive `CompanyId` exclusively from that session; ignore/reject client-supplied Company or Shop scope.
- If the ServiceOrder's current `shop_id` is the active Shop, allow the request under the ordinary same-Shop read rule.
- If the order belongs to another Shop, allow only when it belongs to the same Company and immutable transfer audit history proves that at least one transfer for that ServiceOrder reached the accepted state (`RECEIVED`). The qualifying evidence is a persisted `service_order_transfer_event` with event type `TRANSFER_RECEIVED`; do not authorize solely from the transfer aggregate's current status. A pending, in-transit, rejected or cancelled transfer without a prior acceptance event does not grant cross-Shop History access. A later return transfer does not erase the fact that a prior transfer was accepted.
- For a missing order, an order belonging to another Company, or an order outside the active Shop with no completed transfer, return the same `404` response. Do not disclose whether an out-of-scope order or transfer exists.
- This cross-Shop grant is read-only and Company-scoped. It does not grant access to the ServiceOrder detail endpoint, operational commands, payments, deposits, stock records or transfer commands. Those retain their own feature authorization and scope rules.
- Read access follows the `ShopSession` policy and does not require a fresh employee credential challenge or identify an individual employee. Any user with a valid `ShopSession` for any active Shop in the same Company may read the complete History of an eligible transferred ServiceOrder through this endpoint. The permission is Company-wide and read-only; it does not imply that the user is an active employee, does not establish an employee actor, and grants no access to the ServiceOrder detail endpoint, Customer/Device data, lines, financial summary, payment/deposit records, stock data or commands. Because `ShopSession` intentionally carries no employee identity, the API derives Company scope only from the authenticated Shop context. The same read-authorization principle applies to the complete transfer record under SO-XFER-SPEC BR-16, including operational events, financial transfer header/components and source-ledger references; that transfer read does not grant access to ServiceOrder detail or other separately protected resources.

**Query parameters**

| Parameter | Type | Required | Default / rule |
|---|---|---:|---|
| `historyCursor` | opaque string | No | Omit for the first page; subsequent requests use the exact `nextCursor` returned by the previous page. |
| `entryType` | one or more entry types | No | Optional filter; multiple values use OR semantics. |
| `employeeId` | identifier | No | Filter by the employee attributed to the original History entry. |
| `shopId` | identifier | No | Filter by the historically responsible Shop, not the ServiceOrder's current Shop. |
| `fromDate` | ISO date | No | Inclusive lower date bound. |
| `toDate` | ISO date | No | Inclusive upper date bound; must not precede `fromDate`. |

Filters are optional and combinable with AND semantics across filter categories. Date bounds are inclusive and interpreted using the business time zone of the Shop attributed to each History entry, preserving the original Shop attribution across transfers. For query execution, resolve each responsible Shop's local date boundaries to UTC instants and compare those instants directly with the indexed `created_at` column; do not apply a per-row timezone conversion to `created_at`. When a request spans multiple responsible Shops, apply the matching Shop-specific UTC interval to each entry while retaining the same local-date semantics. Apply filters before top-level keyset pagination. For legacy correction rows, when a correction matches, include its ancestor entries as contextual parents; when a parent matches, include its complete correction subtree. Clearly distinguish contextual entries from entries matching the active filters. No new correction rows may be written. The top-level page size remains fixed at 50; include each selected legacy correction subtree even when the response contains more than 50 total rows.

**Response and consistency**

- Return HTTP 200 with the same `ServiceOrderHistoryPageDto` shape and ordering/correction semantics as the detail endpoint.
- The cursor is bound to the ServiceOrder, Company scope and active filter set; reject a cursor reused with a different order or filter set with HTTP 400.
- Query History separately from the ServiceOrder aggregate. Do not load order details as an intermediate authorization shortcut or join multiple one-to-many collections.
- Use the application's standard error envelope. A missing/invalid ShopSession returns 401; out-of-scope or ineligible History returns 404; malformed filters/cursor return 400.
- The endpoint is read-only and must not change History, transfer state, employee attribution or any ServiceOrder data.

#### DTO and read-model boundaries

Use explicit API DTOs; never serialize EF Core entities or navigation properties directly. The following are contract-level DTO shapes, not new database tables or a mandate to create a generic repository:

- `ServiceOrderListItemDto`: `id`, `displayNumber`, `status`, `technicalOutcome`, `createdAtUtc`, `customer` (`id`, `displayName`, `phone`, optional `email`), `device` (`brand`, `model`, `serialNumber`) and `balanceDue`.
- `ServiceOrderListResponseDto`: `items`, `page`, `pageSize`, `totalItems`, `totalPages`.
- `ServiceOrderDetailDto`: the canonical order identity/status/timestamps/currency/badSector fields, customer and device summaries, current line and Fault DTO collections, financial summary, Stock requirements/reservations projection and the paginated History envelope.
- `ServiceOrderHistoryEntryDto`: `id`, `entryType`, `description`, `employeeName`, `shopName`, `createdAtUtc`, `isContextOnly`, and recursively nested `corrections` for any retained legacy correction data. Do not include `metadata_json`, raw event payloads or internal source identifiers unless a separately approved UI requirement needs them.
- `ServiceOrderHistoryPageDto`: `items` (top-level entries with nested correction trees) and nullable `nextCursor`.

Data-source mapping and query rules:
- Customer display name is projected from the linked `Customer` to `Person`; phone is read from `Customer.phone_e164`; optional email is read from `Person.email`. Email is not unique and must not be treated as an identifier. No Customer master-data mutation is permitted.
- Device fields are projected from `Device` independently of Customer. Do not join Device through Customer or add a Customer identifier to Device.
- List and detail line values come from persisted `ServiceOrderItem` snapshots. Current list/detail totals and tax values must not be recomputed from today's catalogue prices or descriptions.
- `balanceDue` is read from the canonical FIN-01 balance projection/authoritative ServiceOrder balance field and is never recomputed independently in the ServiceOrder query handler. Any stale/mismatched materialized balance follows FIN-01 reconciliation behavior; the read API must not silently repair it.
- History is queried separately from the main order projection to avoid row multiplication from joining multiple one-to-many collections (lines, Faults, requirements and History) into one paginated SQL result. Fetch page metadata and detail collections with bounded queries, preserve deterministic ordering, and enforce the active Shop scope on the order before loading child data. The History read follows the approved keyset/correction-tree rules above.
- The list query must use a projection and must not eager-load full lines, Faults, part requirements or History. Count and page results use the same active-Shop and filter predicates.

#### Shared read error and consistency rules

Both endpoints use the application-wide error envelope and HTTP status semantics in `specs/02-architecture/backend-guidelines.md`. Malformed query parameters or unsupported enum values return `400` with stable field-level errors where applicable. Missing/invalid ShopSession returns `401 shop_session_required`. The detail endpoint returns `404` for missing or out-of-scope orders. List queries always apply the active Shop predicate before search, count, ordering and pagination; neither total counts nor search results may include another Shop's records.

The list count and page items must represent the same consistent filtered query result. Prefer a single SQL statement that returns the page and total count from the same statement snapshot. If count and page are separate SQL statements, execute both in a PostgreSQL `REPEATABLE READ` transaction so concurrent inserts/updates cannot make `totalItems` and `items` observe different snapshots; the default `READ COMMITTED` isolation is not sufficient for this two-statement guarantee. Keep the transaction read-only where supported. Read endpoints do not require fresh employee credentials because they do not execute employee-protected commands; ShopSession authorization and Shop isolation are mandatory.

### 7.2 Create ServiceOrder — customer reference

The create command must receive the identifier of an existing Customer (`customerId`) selected from the Company-shared customer directory.

### 7.3 Create ServiceOrder — Device identification

The create command must reference exactly one Device. Device `brand`, `model` and `serialNumber` are all required.

### 7.4 Create ServiceOrder — Fault selection

The create command must include at least one Fault identifier and may include multiple Faults from the Company-shared CAT-01 Fault catalogue.

### 7.5 Create ServiceOrder — Product and Service lines

The create command must include at least one Product or Service catalogue line and may include multiple lines.

### 7.6 Create ServiceOrder — HDD bad-sector count

The create request field `badSector` represents the HDD bad-sector count and, when supplied, must be a whole number greater than or equal to zero.

### 7.7 Create ServiceOrder — optional initial Note

The create request may include an optional `initialNote` free-text field.

### 7.8 Create ServiceOrder — deposits are separate financial commands

ServiceOrder creation must not accept or process an initial deposit, payment amount, payment method, tender allocation or any other financial receipt data.

### 7.9 Create ServiceOrder — Shop-scoped display number

The ServiceOrder display number is generated exclusively by the backend from a sequential counter scoped to the active Shop. The client must not submit or override the display number. Allocate the next number atomically within the ServiceOrder creation transaction so concurrent creations in the same Shop cannot receive the same number. A number allocated to a committed ServiceOrder is immutable and is never reused, including after cancellation. The global internal ServiceOrder identifier remains separate from this human-facing Shop-scoped display number. The ServiceOrder is created first; any deposit receipt is recorded afterward through the dedicated FIN-01 financial workflow and its own authorized transaction. This separation preserves independent financial transaction identity, tender/method attribution, ledger integrity and audit history. ServiceOrder creation must not create a Payment, DepositReceipt, DepositApplication or cash-drawer movement as a side effect. The server trims leading and trailing whitespace. ServiceOrder creation always appends one mandatory `ServiceOrderHistory` creation entry linked to the mandatory internal `ServiceOrderEvent`, even when no free-text Note is supplied. If the optional value is omitted, `null`, empty or whitespace-only after trimming, no additional manual-note entry is created. If non-empty, create exactly one additional append-only, employee-attributed manual-note history entry as part of the same atomic creation transaction, using the server-resolved employee identity/name snapshot and server timestamp. Neither history entry can be edited or deleted. Raw employee credentials must not be included in either entry. It is conditionally required when at least one selected Service has `requiresBadSectorCount = true`; otherwise it may be omitted or sent as `null`. Negative, fractional and non-numeric values are rejected. No additional upper bound is defined. The server must evaluate the requirement against the current Service catalogue configuration during creation; the client cannot override the `requiresBadSectorCount` rule. Every selected catalogue item must exist, be active and belong to the same Company as the active Shop; inactive or foreign-Company items are rejected. Product lines require a positive whole-unit quantity. Service lines always have quantity `1`; fractional or multiple quantities for a Service line are not supported in v1. The ServiceOrder line must preserve immutable creation-time snapshots of the catalogue item name/description and unit price, plus the submitted quantity and calculated line total. Subsequent catalogue edits must not change the committed order-line snapshots. Every selected Fault must exist, be active and belong to the same Company as the active Shop. Inactive or foreign-Company Faults must be rejected. Duplicate Fault identifiers within one create request are invalid; each Fault may be linked to the ServiceOrder only once. During booking, the operator may explicitly select/reuse an existing independent Device record or register a new Device. A Device has no `customer_id` and is not linked to a Customer master record. The ServiceOrder stores the selected Customer and Device as two independent references; the backend verifies that each belongs to the same Company as the active Shop. Serial numbers are not unique within the Company; duplicate serial values are allowed. ServiceOrder creation must not silently merge Device records based on matching serial numbers. It must not create, update, merge or otherwise mutate Customer master data as part of ServiceOrder creation. If the customer does not yet exist, the operator must create the Customer through CAT-01 and then select that record when creating the ServiceOrder. The backend must verify that the referenced Customer belongs to the active Shop's Company and is active/selectable for new operations; reject missing, inactive or foreign-Company Customer references.



**PostgreSQL allocation and concurrency contract**

- The authoritative counter is shop.next_service_order_display_number; do not introduce a PostgreSQL SEQUENCE for this value. PostgreSQL sequence increments are not rolled back and would consume numbers on failed transactions, contrary to the approved rule.
- Inside the same transaction that creates the ServiceOrder, atomically allocate the current value and increment the Shop counter with one parameterized PostgreSQL statement equivalent to: UPDATE shop SET next_service_order_display_number = next_service_order_display_number + 1 WHERE id = @shopId RETURNING next_service_order_display_number - 1. Verify exactly one Shop row was updated.
- The row-level update lock serializes allocations for the same Shop. Different Shops allocate independently. The unique database constraint on (shop_id, display_number) is the final integrity safeguard.
- If the transaction rolls back, the counter increment rolls back and the number remains available. Once the ServiceOrder transaction commits, its display number is immutable and is never reused, including after cancellation.
- A display-number allocation race is not a client-visible conflict. Handle transient database concurrency failures through the bounded whole-transaction retry policy in §7.13; do not retry domain validation or business-rule conflicts.
### 7.10 Create ServiceOrder — authorization

Every ServiceOrder creation attempt is a protected employee command and requires a fresh employee credential challenge in the create request:
- Required fields: `employeeCode` and `employeePassword`. They are supplied for this attempt only and must not be cached or reused.
- `EMPLOYEE`, `MANAGER` and `ADMIN` may create ServiceOrders. `ADMIN` inherits the `MANAGER` permission set.
- The backend must validate the credentials directly, resolve the employee, and verify that the employee is active, belongs to the Company that owns the active ShopSession, and is authorized to create ServiceOrders.
- The active Shop and Company scope are derived from the authenticated ShopSession, never from client-supplied ownership fields.
- The server-resolved employee is the actor for the mandatory creation event and creation-history entry, and for the optional manual-note entry. The client cannot supply or override the actor identity.
- Invalid credentials, inactive or foreign-Company employees, and unauthorized profiles must reject the command without creating a ServiceOrder, display number, event or Note.
- Never persist, echo or log the raw employee password. Credential fields must be excluded from request snapshots, idempotency payload hashes and application/audit logs.



### 7.11 Create ServiceOrder — canonical HTTP response contract

**Request**
`POST /api/v1/service-orders`

The request is executed within the authenticated active `ShopSession` and includes the fresh `employeeCode` and `employeePassword` challenge defined in section 7.10. The Shop and Company scope and acting employee are resolved by the server; the client cannot submit or override them.

**Successful response — HTTP 201 Created**

Return the complete canonical ServiceOrder resource as committed by the database. The response must be sufficient for the frontend to render the newly created order. Do not return a `Location` header until a matching ServiceOrder GET endpoint exists.

Response JSON shape:

```json
{
  "id": "service-order-uuid",
  "displayNumber": 125,
  "status": "CREATED",
  "technicalOutcome": null,
  "createdAtUtc": "2026-11-23T10:30:00Z",
  "customer": {
    "id": "customer-uuid",
    "name": "John Smith",
    "phone": "+353..."
  },
  "device": {
    "id": "device-uuid",
    "brand": "Dell",
    "model": "Inspiron 15",
    "serialNumber": "ABC123"
  },
  "lines": [
    {
      "id": "service-order-line-uuid",
      "itemType": "PRODUCT",
      "catalogueItemId": "product-uuid",
      "name": "SSD 500GB",
      "description": null,
      "quantity": 1,
      "unitPrice": 50.00,
      "lineTotal": 50.00
    }
  ],
  "faults": [
    {
      "id": "fault-uuid",
      "name": "Hard drive failure"
    }
  ],
  "badSector": null,
  "totalAmount": 50.00,
  "balanceDue": 50.00,
  "history": [
    {
      "id": "note-uuid",
      "content": "Service order created by John.",
      "employeeName": "John",
      "createdAtUtc": "2026-11-23T10:30:00Z",
      "entryType": "CREATION"
    }
  ]
}
```

The example values are illustrative. The response must follow these rules:

- `id`, child identifiers, `displayNumber`, timestamps, status and technical outcome come from the committed server-side state. The globally unique internal ID and Shop-scoped display number are distinct.
- `customer` and `device` contain the two independently persisted Company-level records referenced by the new order, limited to the fields needed by the ServiceOrder detail/booking UI. `Device` has no Customer FK; this ServiceOrder alone associates the selected Customer and Device. Both records must belong to the active Shop's Company. Do not return or mutate Customer or Device master data beyond this read.
- `lines` contains every committed Product/Service line, including its persisted identifier, catalogue reference, immutable `itemType`, name and optional description snapshots, quantity, unit price and calculated line total. Values must reflect the committed snapshots, not a fresh catalogue lookup.
- `faults` contains every Fault linked to the committed order, with its identifier and immutable creation-time display-name snapshot.
- `badSector` is the persisted whole-number value or `null`.
- `totalAmount` is calculated by the server from the committed lines. `balanceDue` is the initial outstanding amount and therefore equals the order total at creation, because creation does not record or apply any payment or deposit.
- `history` contains the mandatory creation-history entry and, when optional free text was supplied, the additional manual-note history entry. It is never empty for a successfully created ServiceOrder. Each item includes its History identifier, entry type, content, server-resolved employee name snapshot and server timestamp. Internal `ServiceOrderEvent` is not returned as a Note or duplicated in this array.
- The initial lifecycle status is `CREATED`; `technicalOutcome` is `null`.
- The response represents only the committed ServiceOrder and its operational children. It must not include fabricated Payment, DepositReceipt, DepositApplication, refund or cash-drawer records.

The response must never include `employeePassword`, raw credentials, credential hashes, internal authorization data, or server-side security details. Do not echo the request body. Employee identity is exposed only as the approved actor/name snapshot on the returned ServiceOrderHistory entries.

The backend must send the response only after the entire creation transaction commits. If any part of creation fails, no partial resource is returned and the transaction must roll back the ServiceOrder, display-number allocation, mandatory creation event, mandatory creation-history entry and optional manual-note history entry.

The response is the canonical result of creation. The frontend must use the returned resource as the newly created order state; it must not reconstruct server-generated values or assume that submitted values were persisted unchanged.


### 7.12 Create ServiceOrder — error contract

The create endpoint follows the application-wide HTTP error response standard defined in `specs/02-architecture/backend-guidelines.md`. Use the same envelope and status semantics across all HTTP contracts unless an owning feature SPEC documents a justified exception.

**Error response envelope**

Every error response must contain:
- `code`: stable machine-readable error identifier.
- `message`: concise, safe, human-readable explanation.
- `errors`: optional array of field-level details; omit it when no field-specific details apply. Each item contains `field`, `code` and `message`.

Example:

```json
{
  "code": "business_rule_violation",
  "message": "The ServiceOrder cannot be created.",
  "errors": [
    {
      "field": "badSector",
      "code": "required",
      "message": "Bad-sector count is required for the selected service."
    }
  ]
}
```

**HTTP status mapping and stable error codes**

- `400 Bad Request`
  - `invalid_request`: malformed JSON/body, missing required non-credential fields, invalid request shape, or missing/malformed `Idempotency-Key`.
  - `validation_failed`: request-boundary validation failure for an invalid primitive type or format. Include field-level `errors` when applicable.
  - Missing `employeeCode` or `employeePassword` is an authentication failure, not an ordinary body-validation failure; return `401 invalid_employee_credentials`. A supplied but invalid challenge uses the same response.
- `401 Unauthorized`
  - `shop_session_required`: authenticated ShopSession is missing, invalid, expired or revoked.
  - `invalid_employee_credentials`: employee code/password challenge is invalid or the employee is inactive. Do not distinguish unknown employee codes from incorrect passwords.
- `403 Forbidden`
  - `action_not_permitted`: employee credentials are valid, but the employee is not authorized for ServiceOrder creation or does not belong to the Company associated with the active ShopSession.
- `404 Not Found`
  - `customer_not_found`: referenced Customer does not exist within the applicable Company scope.
  - `device_not_found`: explicitly selected Device does not exist within the applicable Company scope.
  - `fault_not_found`: one or more referenced Faults do not exist within the applicable Company scope.
  - `catalogue_item_not_found`: one or more referenced Product/Service catalogue items do not exist within the applicable Company scope.
  - Do not disclose whether an out-of-scope/foreign-Company record exists; present it as not found within the caller's authorized scope.
- `409 Conflict`
  - `idempotency_key_reused`: the same key is already committed within the same Shop + operation + resource scope with a different normalized business payload. Scope is part of the unique key: using the same UUID in another Shop or another operation is an independent idempotency scope and does not by itself produce this conflict.
  - `idempotency_request_in_progress`: a bounded PostgreSQL lock/statement wait or request deadline expires before the server can determine whether the competing same-key transaction committed or rolled back. This is a retryable timeout condition, not the normal response to an ordinary concurrent duplicate; the client may retry with the same key.
  - `service_order_creation_conflict`: a genuine persisted-state or concurrency conflict prevents creation after safe server-side retry/reconciliation.
  - Display-number allocation races must be handled and retried internally where possible; do not expose an ordinary sequence-allocation race as a client conflict.
- `422 Unprocessable Entity`
  - `business_rule_violation`: structurally valid request rejected by a domain/business rule, including inactive or non-selectable Customer/Device/Fault/catalogue references, conditional `badSector` requirement failure, negative/fractional `badSector`, invalid Product quantity, Service quantity other than one, or invalid Product/Service combination.
  - Include field-level `errors` whenever the violated rule can be associated with a request field or collection item.
- `500 Internal Server Error`
  - `internal_error`: unexpected server failure. Return a generic message and a correlation/trace identifier if the API infrastructure provides one; never expose exception details.

**Security and transaction behavior**

- Never expose raw credentials, password-validation details that facilitate credential guessing, credential hashes, internal exception messages, stack traces, database/provider details, or whether a foreign-Company identifier belongs to another Company.
- Missing/invalid ShopSession and invalid employee credentials are separate authentication failures, both using `401` with distinct stable codes. A valid employee who lacks permission or Company scope receives `403`.
- Validation failures and rejected commands must not create a ServiceOrder, consume a display number, append an event or Note, or leave any other creation side effect.
- All failures after transaction processing begins must roll back every creation side effect, including the ServiceOrder, display-number allocation, mandatory creation event, mandatory creation-history entry, optional manual-note history entry and idempotency record.
- The same envelope, stable-code convention and status semantics apply to every HTTP contract in the application. Feature-specific contracts may add operation-specific codes and field errors but must not redefine the common envelope or status meanings without an explicitly approved architectural exception.


### 7.13 Create ServiceOrder — idempotency, transaction and concurrency

The create endpoint requires an Idempotency-Key request header containing a valid UUID for every attempt. Its persistence scope is the authenticated Shop plus operation code SERVICE_ORDER_CREATE; the idempotency row uses resource_type = Shop and resource_id = active Shop ID, because no ServiceOrder resource exists before creation. The key is not client-scoped and the client cannot submit or override any scope field.

**Canonical payload and replay rules**

- Calculate SHA-256 over a deterministic canonical representation of the normalized business payload. Include every business-significant input that affects the result (independent Customer and Device references, Fault identifiers, Product/Service lines and quantities, badSector, and trimmed optional initial manual Note). Normalize collection ordering only where order is semantically irrelevant; preserve line order where it is part of the submitted/displayed order.
- Exclude employeeCode, employeePassword, credential hashes, ShopSession/bearer tokens and other secrets from the hash input and from all persisted request snapshots/logs. Credentials are never stored in the idempotency row.
- Revalidate the ShopSession and fresh employee code/password challenge, including current employee active status, Company membership and permission, on every attempt before returning a stored result. A previous success does not bypass authentication or authorization.
- Same Shop + operation + key + same request hash returns the exact original committed HTTP status and response body. The create response has no `Location` header while a matching GET endpoint is absent. Replay must not create another ServiceOrder, allocate a display number, append another event/Note or repeat any business effect.
- Same Shop + operation + key with a different hash returns 409 Conflict / idempotency_key_reused; do not overwrite the original row or response. Operation and Shop scope are enforced by the server-side unique key.
- Retain completed successful records for 24 hours from completed_at. Never expire an in-flight/uncommitted request. After expiry, the idempotency record may be purged and the key may be treated as a new attempt; the committed ServiceOrder and its immutable event/history remain unaffected.

**Single-transaction claim protocol**

- Use the shared idempotency_record table. The initial claim is an INSERT performed inside the same uncommitted PostgreSQL transaction as the business operation; do not commit a separate PROCESSING row or create a second transaction for the claim.
- Enforce uniqueness for the creation scope with the shared unique key on (shop_id, operation_code, resource_type, resource_id, idempotency_key), using SERVICE_ORDER_CREATE, Shop and the active Shop ID as the scope values.
- Acquire the claim with a parameterized `INSERT ... ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING RETURNING id`. Do not allow an ordinary unique-constraint exception to escape the statement and abort the transaction that must perform the replay lookup.
- If the INSERT returns an ID, this transaction owns the claim and proceeds. If it returns no row, the unique-key conflict has waited for the competing transaction to resolve. Issue a separate subsequent `SELECT` statement in the same transaction to read the committed idempotency row; under `READ COMMITTED`, this new statement receives a fresh snapshot. Compare hashes and either replay the stored result or return `idempotency_key_reused`. Do not combine the conflict INSERT and lookup into a single snapshot-dependent CTE. If the competing transaction rolled back, the waiting INSERT can acquire the claim and return its new ID.
- Do not return idempotency_request_in_progress during normal unique-key waiting. Use that response only when a bounded lock/statement wait expires or another transient condition prevents determining the committed result within the request budget; the client may retry with the same key.
- Persist the canonical response status and JSONB response body on the idempotency row before commit. Do not persist a `Location` value for this endpoint. The response is replayable only after the business transaction commits successfully. A failed/rolled-back attempt leaves no committed idempotency record.

**Atomic creation transaction**

Use one PostgreSQL transaction and the same scoped EF Core DbContext for the idempotency claim, aggregate creation and all dependent records. Use PostgreSQL READ COMMITTED with explicit row-level locking/conditional writes where required; do not globally raise isolation to SERIALIZABLE. The transaction performs the following logical steps:

1. Validate the active ShopSession and freshly supplied employee credentials/permission. Resolve Shop, Company and employee identity on the server.
2. Begin the transaction and attempt the idempotency claim. If a committed matching row exists, return its stored response only after the fresh authorization checks; if the hash differs, return the key-reuse conflict.
3. Validate Customer, Device, Faults and active Company-scoped catalogue references against current persisted state. Evaluate conditional badSector configuration and all line constraints.
4. Atomically allocate the Shop display number using the Shop counter update described in §7.9.
5. Persist the ServiceOrder, immutable line and Fault-description snapshots, required initial event, mandatory creation-history entry and optional trimmed manual-note history entry.
6. Build the canonical complete response DTO from the persisted transaction state. Persist its HTTP status, JSONB body and completion/expiry timestamps in the idempotency row.
7. Commit the transaction. Only after successful commit may the API send the response to the client.

Any failure after transaction start rolls back the idempotency claim, counter increment, ServiceOrder, children, event, Note and response snapshot together. The operation must not create or mutate payment, deposit, refund or cash-drawer records.

**Retry and concurrency behavior**

- Bound retries for retryable PostgreSQL deadlock/serialization/transient connection failures. Retry the entire transaction, not an individual statement, using a fresh transaction, fresh reads/locks and the same idempotency key. Re-run authorization and all state-dependent validation on each attempt.
- Do not retry deterministic validation failures, missing/inactive references, authorization failures, changed-payload key reuse or domain/business conflicts. Return the applicable stable error contract.
- A genuine persisted-state conflict remaining after the bounded retry budget returns 409 service_order_creation_conflict. A display-number race that can be resolved by the counter lock/retry is handled internally.
- Concurrent creations with different keys in one Shop serialize only on the Shop counter allocation and receive distinct committed display numbers. Same-key concurrent requests produce at most one ServiceOrder and one committed replay result.
- The database uniqueness constraint on (shop_id, display_number) is a final defense against implementation defects; a violation must trigger whole-transaction handling and must never be exposed as an ordinary number-allocation race.


### 7.14 Start Work command — idempotency

The explicit Start Work command that transitions a ServiceOrder from `CREATED` to `IN_PROGRESS` requires an `Idempotency-Key` request header containing a valid UUID. The key is scoped to the authenticated Shop, the Start Work operation and the target ServiceOrder.

- Every Start Work attempt requires a fresh employee code/password challenge. The backend resolves the employee and validates active status, Company membership and permission before processing the command. Do not cache or reuse employee authentication.
- Repeating a committed command with the same key and identical normalized request payload returns the original result without repeating the status transition, event or append-only Note.
- Reusing the same key with a different normalized payload, Shop, operation or ServiceOrder returns `409 Conflict` with a stable idempotency error code.
- The idempotency record, status transition to `IN_PROGRESS`, immutable transition event and corresponding employee-attributed Note must commit in one database transaction. Any failure rolls back all effects.
- A rolled-back attempt must not retain a committed idempotency record and may be retried with the same key.
- Concurrent commands for the same ServiceOrder must be guarded so that only one Start Work transition commits. A duplicate replay with the same key returns the original result; a distinct command that loses the state/concurrency race receives `409 Conflict` and must refresh the ServiceOrder.
- Exclude employee credentials from the normalized payload hash, stored request snapshot, response and logs. Each retry still performs fresh employee credential validation.
- Retain a committed idempotency record for 24 hours from successful command completion. Do not expire a key while processing. After expiry, the record may be purged; the ServiceOrder state and audit history remain unchanged.

This command applies only to `CREATED` → `IN_PROGRESS`. Resuming from `AWAITING_PARTS` is a separate explicit Resume command with its own authorization and idempotency contract; part receipt or reservation never starts work automatically.



### 7.15 Start Work command — response contract

On successful Start Work, return HTTP `200 OK` with a dedicated `ServiceOrderStatusResponse` DTO. Do not serialize or expose EF Core entities directly.

The response body must contain:
- `id`: globally unique internal ServiceOrder identifier.
- `displayNumber`: Shop-scoped ServiceOrder display number.
- `previousStatus`: `CREATED`.
- `status`: `IN_PROGRESS`.
- `technicalOutcome`: current technical outcome, initially `null`.
- `updatedAt`: server-generated timestamp for the committed transition.
- `updatedBy`: server-resolved employee identifier and display-name snapshot.
- `event`: the immutable transition event created by this command, including its identifier, event type and timestamp.
- `note`: the append-only employee-attributed Note created by this command, including its identifier, text and timestamp.

The response must represent the committed transaction and must not contain employee credentials, raw passwords, internal persistence/navigation properties or unrelated financial data. On an idempotent replay, return the original successful status code and response body without creating another transition event or Note.



### 7.16 Start Work command — error contract

A rejected Start Work command must return the shared API error envelope and must not change the ServiceOrder or create a transition event or append-only Note.

**Error response envelope**
- `code`: stable machine-readable error code.
- `message`: concise human-readable explanation.
- `errors`: optional field-level validation details; omit when not applicable.

**HTTP status mapping**
- `400 Bad Request` — malformed request, missing/invalid required header or invalid request shape.
- `401 Unauthorized` — missing or invalid employee credentials, or employee is inactive.
- `403 Forbidden` — credentials are valid, but the employee lacks Start Work permission or does not belong to the active Shop's Company.
- `404 Not Found` — the ServiceOrder does not exist or is outside the active Shop scope. Do not disclose whether an out-of-scope order exists.
- `409 Conflict` — the ServiceOrder is no longer in `CREATED` (for example, work was already started or the order was cancelled), a distinct concurrent command committed first, or the idempotency key was reused with a different normalized payload/resource scope.
- `422 Unprocessable Entity` — the request shape is valid, but an operational business rule prevents starting work.

Use stable, operation-specific error codes, including `service_order_not_found`, `service_order_start_work_conflict`, `idempotency_key_reused` and `start_work_business_rule_violation` where applicable. The response must not expose credentials, stack traces, internal database details or persistence implementation information.

For every rejected or rolled-back attempt, persist no status change, transition event, Note or committed idempotency result. A rolled-back attempt may be retried using the same key.


### 7.17 Start Work HTTP contract — approved

**Endpoint**
`POST /api/v1/service-orders/{serviceOrderId}/start-work`

This dedicated endpoint is the approved route for the explicit `CREATED` → `IN_PROGRESS` transition. Start Work must not be submitted through the generic status-transition endpoint.

**Headers**
- `Authorization`: authenticated ShopSession, required.
- `Idempotency-Key`: required UUID, scoped to the active Shop, Start Work operation and target ServiceOrder.

**Request body**
```json
{
  "employeeCode": "EMP001",
  "employeePassword": "employee-secret"
}
```

- Both employee credentials are required on every attempt. The backend resolves the employee and validates active status, Company membership and Start Work permission.
- The request contains only the employee credential challenge. Do not accept client-supplied status, actor/employee ID, Shop/Company ID, event data, timestamps, Note text or financial/stock fields.
- Start Work creates its standard Note automatically; there is no free-text Note field in this command.
- Raw credentials must never be persisted, included in request snapshots/idempotency hashes, returned in responses or logged. A replay still requires fresh credential validation.

**Successful response**
Return HTTP `200 OK` using the dedicated `ServiceOrderStatusResponse` DTO defined in §7.15. The response must include the committed transition from `CREATED` to `IN_PROGRESS`, server-resolved employee snapshot, immutable event and automatically generated append-only Note. Use event type `SERVICE_ORDER_STARTED` and the standard Note text:

`Work started by {Employee}.`

The server generates all identifiers and timestamps. The response represents the committed transaction; an idempotent replay returns the original successful response without creating another event or Note.

The state transition, event, Note and idempotency record commit atomically. The error behavior is defined in §7.16.


### 7.18 Technical diagnosis — approved behavior

Technical diagnosis is recorded while the ServiceOrder is in `IN_PROGRESS`. It is distinct from the Faults reported at booking and does not overwrite, replace or delete those original Fault references.

- An authorized employee may append multiple free-text diagnosis observations as the technical investigation and repair progress.
- Diagnosis observations are immutable and append-only. They cannot be edited or deleted. A correction or clarification must be recorded as a new observation.
- Each diagnosis record is attributed to the server-resolved employee and server-generated UTC timestamp. Do not accept actor identity or timestamp from the client.
- Each successful diagnosis submission creates an immutable `SERVICE_ORDER_DIAGNOSIS_RECORDED` event and a corresponding append-only `ServiceOrderHistory` entry in the same database transaction.
- Diagnosis uses the existing ServiceOrder event and ServiceOrderHistory history. Do not introduce a separate diagnosis entity or parallel diagnosis-history store in v1.
- Every submission requires a fresh employee code/password challenge. The backend validates employee active status, Company membership and permission using the existing employee-command authorization model.
- Recording diagnosis does not change lifecycle status or technical outcome. Moving to `AWAITING_PARTS`, `FIXED` or `NOT_FIXED` remains a separate explicit command with its own applicable validation, authorization and audit behavior.
- A rejected or rolled-back diagnosis submission must not persist an event or Note.


### 7.19 Register Diagnosis HTTP contract — approved

**Endpoint**
`POST /api/v1/service-orders/{serviceOrderId}/diagnosis`

This endpoint appends one technical diagnosis observation to a ServiceOrder. It is available only while the order is in `IN_PROGRESS`. It does not change lifecycle status or technical outcome.

**Headers**
- `Authorization`: authenticated ShopSession, required.
- `Idempotency-Key`: required UUID, scoped to the active Shop, Register Diagnosis operation and target ServiceOrder.

**Request body**
```json
{
  "employeeCode": "EMP001",
  "employeePassword": "employee-secret",
  "description": "HDD presents bad sectors. Disk health is degraded."
}
```

- `employeeCode` and `employeePassword` are required for every attempt. The backend resolves the employee and validates active status, Company membership and permission.
- `description` is required and must contain non-whitespace text after trimming leading/trailing whitespace. Maximum length is 5,000 characters after trimming.
- Each request appends exactly one diagnosis observation. Additional observations require separate requests.
- Do not accept client-supplied EmployeeId/actor, timestamp, lifecycle status, technical outcome, event ID, Note text, ShopId or CompanyId.
- Raw credentials must never be persisted, included in request snapshots/idempotency hashes, returned in responses or logged. Every replay still requires fresh credential validation.

**Successful response — HTTP 201 Created**

Return a dedicated response representing the committed diagnosis event and corresponding Note. Do not serialize EF Core entities directly.

Response fields:
- `id`: identifier of the immutable diagnosis event.
- `serviceOrderId`: target ServiceOrder identifier.
- `eventType`: `SERVICE_ORDER_DIAGNOSIS_RECORDED`.
- `description`: trimmed diagnosis text.
- `createdAt`: server-generated UTC timestamp.
- `createdBy`: server-resolved employee identifier and display-name snapshot.
- `note`: the corresponding append-only Note, including its identifier, text and server-generated UTC timestamp.

The standard Note text is `Diagnosis recorded by {Employee}.` The event, Note and idempotency record must commit atomically. On an idempotent replay, return the original HTTP status and response body without creating another event or Note.

**Idempotency**
- Same key and same normalized business payload returns the original successful response.
- Same key with a different normalized description or resource scope returns `409 Conflict` with `idempotency_key_reused`.
- A failed or rolled-back attempt leaves no committed idempotency record and may be retried with the same key.
- Guard concurrent requests so the same key cannot append duplicate diagnosis events or ServiceOrderHistory.
- Retain a committed idempotency record for 24 hours from successful completion. Do not expire a key while processing.
- Exclude employee credentials from the normalized payload hash and stored request snapshot.

**Error contract**
Use the shared error envelope: `code`, `message` and optional field-level `errors`.
- `400 Bad Request` — malformed body, missing/invalid Idempotency-Key or invalid request shape.
- `401 Unauthorized` — missing/invalid employee credentials or inactive employee.
- `403 Forbidden` — valid employee lacks permission or does not belong to the active Shop's Company.
- `404 Not Found` — ServiceOrder does not exist or is outside the active Shop scope; do not disclose out-of-scope existence.
- `409 Conflict` — ServiceOrder is no longer `IN_PROGRESS`, a distinct command won a concurrency race, or the idempotency key was reused with a different normalized payload/resource scope.
- `422 Unprocessable Entity` — description is empty/whitespace-only after trimming or exceeds 5,000 characters.

A rejected or rolled-back request must not persist a diagnosis event, Note or committed idempotency result. The command must not modify Fault references, ServiceOrder lines, Customer, Device, financial records, stock/reservations, lifecycle status or technical outcome.

### 7.20 Manual History note HTTP contract — implemented

**Endpoint**
`POST /api/v1/service-orders/{serviceOrderId}/notes`

This endpoint appends one user-visible manual note to the active Shop's ServiceOrder History. It does not change ServiceOrder status, technical outcome, faults, lines, Customer, Device, financial records or stock.

**Request body**
```json
{
  "employeeCode": "EMP001",
  "employeePassword": "employee-secret",
  "description": "Customer requested a call before collection."
}
```

- A valid authenticated ShopSession is required. Company and Shop scope are derived only from the session.
- Every attempt requires a fresh employee code/password challenge. Only EMPLOYEE, MANAGER and ADMIN may add a note. Validate current employee active status, Company membership and permission on every request.
- `description` is required, trimmed server-side and must contain 1–1,000 characters after trimming.
- Do not accept actor identity, timestamp, CompanyId, ShopId, source event or a correction/edit/delete instruction from the client.
- The note is stored as one append-only `MANUAL_NOTE` History entry with the server-resolved employee/name snapshot and UTC timestamp. It has no source-action FK; the note itself is the user-visible action and does not create a separate ServiceOrderEvent.
- Stage the History entry in the scoped DbContext and commit it in one database transaction. Return success only after commit.

**Successful response — HTTP 204 No Content**

The client refreshes the History query after a successful response. No response body or `Location` header is returned.

**Error contract**
- `400 Bad Request` — missing body or invalid/non-positive ServiceOrder identifier.
- `401 Unauthorized` — missing/invalid ShopSession or missing/invalid employee credentials, including an employee code that cannot be resolved within the active Company.
- `403 Forbidden` — valid employee lacks EMPLOYEE/MANAGER/ADMIN permission for this action.
- `404 Not Found` — ServiceOrder does not exist in the active Shop; do not disclose cross-Shop existence.
- `422 Unprocessable Entity` — description is blank after trimming or exceeds 1,000 characters.
- `500 Internal Server Error` — unexpected persistence failure; no partial History entry may remain.

Manual notes are append-only. Incorrect information is clarified with a new note; no correction, edit or delete endpoint is available. Each separate accepted POST creates a separate History entry.

### 7.22 Resume a NOT_FIXED ServiceOrder — implemented

The existing Resume command also supports an explicit transition from `NOT_FIXED` to `IN_PROGRESS`, provided the device has not been handed over. The request uses `POST /api/v1/service-orders/{serviceOrderId}/resume`, the authenticated ShopSession, fresh employee credentials and a UUID `Idempotency-Key`.

- `EMPLOYEE`, `MANAGER` and `ADMIN` may resume the repair.
- The command locks the same-Shop ServiceOrder and accepts only the current status `NOT_FIXED`. `PICKED` remains terminal and cannot be resumed.
- A successful transition sets lifecycle status to `IN_PROGRESS` and clears the current `technicalOutcome` to `null`, because the new repair attempt has no final technical outcome yet.
- The previous `NOT_FIXED` outcome remains preserved in its immutable `SERVICE_ORDER_MARKED_NOT_FIXED` event and linked History entry. The resume event also snapshots the previous and resulting technical outcome.
- This transition does not require part reservations and does not modify payments, deposits, stock, reservations, customer/device details or the original Faults.
- Persist the status/outcome update, immutable `SERVICE_ORDER_RESUMED` event, exactly one linked append-only `ServiceOrderHistory` entry and completed idempotency response atomically. Same-key replay returns the original response without duplicate effects; competing distinct commands are serialized and stale transitions return `409 Conflict`.
- Resuming from `AWAITING_PARTS` retains its separate rule: every blocking part requirement must be fully reserved before work can resume.

### 7.21 Mark Not Fixed command — implemented

**Endpoint**
`POST /api/v1/service-orders/{serviceOrderId}/mark-not-fixed`

This command records the explicit technical outcome that the device could not be fixed. It is accepted only when the ServiceOrder is currently `IN_PROGRESS`. It changes both lifecycle `status` and `technicalOutcome` to `NOT_FIXED`; it does not hand the device over to the customer.

**Headers**
- `Authorization`: authenticated ShopSession, required.
- `Idempotency-Key`: required UUID, scoped to the active Shop, Mark Not Fixed operation and target ServiceOrder.

**Request body**
```json
{
  "employeeCode": "EMP001",
  "employeePassword": "employee-secret"
}
```

- Every attempt, including an idempotent replay, requires fresh employee code/password credentials.
- The backend resolves the employee and validates active status, Company membership and permission. `EMPLOYEE`, `MANAGER` and `ADMIN` are allowed.
- Do not accept client-supplied actor identity, timestamp, status, technical outcome, ShopId or CompanyId.

**Successful response — HTTP 200 OK**

Return a dedicated response with:
- `id`: ServiceOrder identifier.
- `status`: `NOT_FIXED`.
- `technicalOutcome`: `NOT_FIXED`.
- `markedNotFixedAtUtc`: server-generated UTC timestamp.
- `employeeName`: server-resolved employee display-name snapshot.

The status update, technical outcome, immutable `SERVICE_ORDER_MARKED_NOT_FIXED` event, one `STATUS_CHANGE` ServiceOrderHistory entry and completed idempotency response commit atomically. The event records `fromStatus = IN_PROGRESS` and `toStatus = NOT_FIXED`. The History entry references that exact event.

**Idempotency and concurrency**
- Same key and same operation/resource returns the original HTTP status and response without repeating side effects.
- A different key cannot repeat the transition after the order is already `NOT_FIXED`; return `409 service_order_status_conflict`.
- The command locks the same-Shop ServiceOrder row before checking and changing its state. Concurrent distinct commands cannot both commit.
- Retain the committed idempotency response for 24 hours. Employee credentials are excluded from the request hash and persisted snapshot.
- A failed or rolled-back attempt leaves no status/outcome change, event, History entry or committed idempotency record and may be retried with the same key.

**Error contract**
- `400 Bad Request` — missing body or missing/invalid UUID Idempotency-Key.
- `401 Unauthorized` — invalid/missing employee credentials or invalid ShopSession.
- `403 Forbidden` — valid employee is not authorized or is not a member of the active Company.
- `404 Not Found` — ServiceOrder does not exist in the active Shop; do not disclose out-of-scope existence.
- `409 Conflict` — order is not `IN_PROGRESS`, a distinct command won the concurrency race, or the idempotency key was reused with an incompatible scope.
- `500 Internal Server Error` — unexpected failure; no partial transition may remain.

This command does not modify Faults, ServiceOrder lines, Customer, Device, financial records, deposits, stock, reservations or pickup timestamp. Pickup remains a separate explicit handover command.

### 7.1 Pickup HTTP contract — approved

**Request**
`POST /api/v1/service-orders/{serviceOrderId}/pickup`

Headers:
- `Authorization`: authenticated Shop session (required by `ShopApi`).
- `Idempotency-Key`: required UUID string. The same key may be replayed only for the same Shop, operation, ServiceOrder and identical normalized request payload.

JSON body:
```json
{
  "employeeCode": "EMP001",
  "employeePassword": "employee-secret",
  "partsUsed": [
    {
      "reservationLineId": 123,
      "usedQuantity": 1
    }
  ]
}
```

- `employeeCode` and `employeePassword` are required for every attempt. The backend validates the employee directly against the existing employee credential, active status, Company membership and Pickup permission. Do not use an `EmployeeActionAuthorization` token or endpoint.
- `partsUsed` is optional for `FIXED` and must be omitted or empty. A non-empty list for `FIXED` is rejected.
- For `NOT_FIXED`, when active reservations exist, the request must include exactly one entry for every active reservation line, including lines with `usedQuantity: 0`. If no active reservations exist, an empty or omitted list is valid.
- `reservationLineId` must identify an active reservation line belonging to this ServiceOrder and active Shop. Duplicate, missing, foreign, released or otherwise inactive reservation lines are rejected.
- `usedQuantity` is an integer from zero through the currently active reserved quantity. The server calculates released quantity; clients cannot submit or override it.
- The request cannot include Product IDs, ServiceOrder line IDs, arbitrary stock quantities, ShopId, CompanyId, EmployeeId, actor role, stock movement values or financial adjustments.

**Successful response — HTTP 200**
```json
{
  "serviceOrderId": 456,
  "status": "PICKED",
  "technicalOutcome": "NOT_FIXED",
  "pickedAtUtc": "2026-11-21T12:00:00Z",
  "eventType": "SERVICE_ORDER_PICKED_UP",
  "note": "Service order picked up by Alex. Parts used: ... Parts released: ...",
  "stockDisposition": [
    {
      "reservationLineId": 123,
      "reservedQuantity": 2,
      "usedQuantity": 1,
      "releasedQuantity": 1
    }
  ]
}
```

The response is the canonical committed result. Before returning a stored result for any replay, the backend must revalidate the current employee code/password, active status, Company membership and Pickup permission; a prior successful request does not bypass current authentication or authorization. A replay with the same key and identical normalized business payload then returns the original HTTP status and response body, without repeating side effects. Employee credentials are excluded from the normalized request hash and request snapshot, and raw credentials must never be persisted or logged.

**Error contract**
- `400 invalid_request`: missing/invalid Idempotency-Key, malformed body, duplicate reservation line or invalid quantity shape.
- `401 invalid_employee_credentials`: employee code/password invalid or employee inactive.
- `403 action_not_permitted`: employee lacks Pickup permission or belongs to another Company.
- `404 service_order_not_found`: order does not exist in the active Shop.
- `409 service_order_pickup_conflict`: order is no longer eligible (including already PICKED) or another distinct Pickup command won the concurrency race; client must refresh.
- `409 idempotency_key_reused`: key was previously committed for a different normalized request payload or resource scope.
- `422 invalid_stock_disposition`: submitted reservation set is not exactly the current active set or used quantity exceeds the active reserved quantity.

Credential failures and rejected/rolled-back commands create no ServiceOrder event or Note. Never echo or log the submitted password.

### 7.2 Remaining contract work

The ServiceOrder edit contract is specified below and implemented on the current work branch. The remaining lifecycle transitions (including FIXED and cancellation), part-requirement, payment, refund and transfer DTOs/error contracts remain governed by their owning feature specifications. The list/search, create, Start Work, Diagnosis, manual History note and Mark Not Fixed contracts are specified separately above.

### 7.23 Edit ServiceOrder — approved and implemented (2026-12-21)

`PUT /api/v1/service-orders/{serviceOrderId}` updates the existing order within the active Shop. It requires a fresh employee code/password challenge from `EMPLOYEE`, `MANAGER` or `ADMIN` and a UUID `Idempotency-Key` header. Company, Shop and actor identity are resolved by the server; the request must not contain `CustomerId`, CompanyId, ShopId or EmployeeId.

The request contains exactly one Device source (`deviceId` for an existing same-Company Device, or `newDevice` with brand/model/serial number), the complete desired `faultIds` set, the complete desired `lines` collection, optional `badSector`, optional edit `note`, and employee credentials. Existing line identifiers are supplied as `id`; a line without an ID is new. Omitted existing lines are logically removed. The Customer reference and Customer master record are immutable through this command. Device master records are not edited in place; the order may select an existing Device or associate a newly registered Device.

The edit command is permitted only while status is `CREATED`, `IN_PROGRESS` or `AWAITING_PARTS`. It is rejected in `FIXED`, `NOT_FIXED`, `PICKED` or `CANCELLED`. Editing does not change lifecycle status.

Product quantities must be positive whole numbers; Service quantity is exactly one. Unit price and discount are non-negative monetary values with two decimal places; discount cannot exceed the pre-discount line amount. A new or newly assigned catalogue item must be active and belong to the Shop's Company. An existing line may retain its original snapshot if its catalogue item is later deactivated. `badSector` remains a non-negative whole number and is required when any selected Service currently requires it.

Product/Service line additions, edits, removals and repricing are blocked after the first stock reservation or first recorded ServiceOrder payment, whichever occurs first. A committed DepositApplication also locks line edits. Existing active part requirements prevent removing/replacing their Product line or reducing its quantity below the required amount; the operator must update or cancel the requirement first. Device, Fault and bad-sector details remain editable while the order status permits general editing, even when lines are locked.

The backend locks the ServiceOrder row, validates Shop/Company scope and current persisted status, applies logical line/Fault changes, and commits the update atomically with one `SERVICE_ORDER_EDITED` ServiceOrderEvent and exactly one append-only `ServiceOrderHistory` entry. Before/after snapshots preserve edited data. An optional note is included in the edit action's description; it does not create a second History entry. A no-op request creates no event or History entry. If line changes are requested while the stored balance does not reconcile to the pre-edit total, the command is rejected pending financial reconciliation.

The canonical success response contains `id`, `displayNumber`, `status`, `updatedAtUtc`, `employeeName`, `totalAmount` and `balanceDue`. Validation errors return 400, failed employee authentication 401, out-of-scope/missing orders 404, and persisted-state, line-lock, idempotency or reconciliation conflicts 409. Business-rule/reference failures return 422. Idempotent replay returns the canonical response without duplicating events or History.

## 8. UI authorization and command invariants

- The API is authoritative for Shop ownership, Company ownership, record state and role checks.
- Do not accept ShopId, CompanyId, EmployeeId, actor role or audit actor from an untrusted request body.
- Each employee-protected command must validate the submitted employee code/password directly against the employee's `EmployeeCredential` at the start of processing. Validate active status, Company membership and action-specific profile permission before executing the command. Do not create, issue, consume, persist or reference an `EmployeeActionAuthorization`. Do not cache/reuse employee authentication. An operation that passed validation may finish if the employee is deactivated while it is in flight.
- Validate transitions against the current persisted state, with concurrency protection; never trust the status shown by a stale browser.
- Status transition, independently persisted technical outcome where applicable, resulting inventory reservation/release, immutable event and required `ServiceOrderHistory` entry must commit atomically.
- Every successful ServiceOrder action must append exactly one corresponding `ServiceOrderHistory` entry; ServiceOrderHistory are a readable audit timeline, not a replacement for immutable domain or financial records.
- Pickup from either technical outcome changes lifecycle status to `PICKED` while retaining the independently stored technical outcome; it cannot itself create, settle or assume a refund.
- A refund during/around collection is a separate `MANAGER`/`ADMIN` FIN-01 action, limited to amounts still refundable under the original payment/deposit records; it must not duplicate or exceed a prior refund.
- Payment settlement must be idempotent and must consume reservations at most once.
- Preserve order, line and fault history. Do not delete/recreate child rows as a substitute for editing.
- Reject cross-Shop identifiers even when the Company-level customer or catalogue record is otherwise visible.
- A ServiceOrder command must not mutate the linked Customer master record. Customer updates use the separate CAT-01 customer workflow.
- Payment and handover commands may append a Note but must not mutate customer, device, fault or service-line details.

## 9. Acceptance criteria (DRAFT)

- [ ] AC-01: A Shop can list and search only its own ServiceOrders; Shop scoping is applied by the backend before search, count, sorting and pagination, and cross-Shop detail identifiers return the same 404 as missing orders.
- [ ] AC-02: List search supports case-insensitive partial matching across global internal ID, Shop-scoped sequential display number, Customer name/phone/email and Device brand/model/serial; text search is automatic in the UI and debounced approximately 300 ms.
- [ ] AC-02a: List supports comma-separated status filters, inclusive `createdFrom` and exclusive `createdTo` ISO 8601 timestamps, page-based pagination (default page 1, default page size 20, maximum 100), and deterministic sorting by creation timestamp or Shop display number (default newest first, with ServiceOrder ID as tie-breaker). Changing filters/search resets the UI to page 1.
- [ ] AC-03: An authorized employee can create a ServiceOrder using Company-owned customer/Fault/catalogue records and the active Shop context; the initial status is `CREATED`.
- [ ] AC-03a: Device brand, model and serial number are required at booking; a blank serial number is rejected.
- [ ] AC-04: The order records one or more approved Faults and Product/Service lines, subject to the final booking validation rules.
- [ ] AC-05: Device and serial validation follows the approved identity/reuse policy.
- [ ] AC-06: Order updates preserve historical line/fault references and create auditable events rather than hard-deleting prior rows. Before the first stock reservation or first recorded payment, line/fault edits append before/after snapshots to ServiceOrderEvent and removals are logical; after the lock, all line additions, edits, removals and repricing are rejected.
- [ ] AC-07: The detail UI shows the current status and the single append-only History timeline backed by ServiceOrderHistory; ServiceOrderEvent is not rendered as a second timeline.
- [ ] AC-08: A blocking Product requirement that is not fully reserved moves the order to AWAITING_PARTS from CREATED (before repair starts) or IN_PROGRESS (during repair).
- [ ] AC-08a: Creating a ServiceOrder leaves it in CREATED. Only an explicit start-work action with a fresh employee code/password challenge moves it to IN_PROGRESS; persist the server-resolved employee as the actor in the event and ServiceOrderHistory. Receipt/reservation of parts does not start work automatically.
- [ ] AC-09: Only an explicit resume command with fresh employee code/password authentication resumes an order from AWAITING_PARTS, and only when all blocking requirements are fully reserved; record the acting employee in the event and ServiceOrderHistory. Reject resume while any blocking requirement remains short.
- [ ] AC-09a: Support partial reservations for blocking part requirements as stock becomes available. Keep the order in AWAITING_PARTS until every blocking requirement is fully reserved; partial reservation must not permit resumption.
- [ ] AC-10: An order cannot become FIXED while a blocking requirement is short.
- [ ] AC-11: Full financial settlement consumes reserved Product quantities atomically; partial payment or unapplied deposit does not.
- [ ] AC-12: Payment completion does not mark the device as physically collected.
- [ ] AC-13: Cancellation is allowed only from CREATED, IN_PROGRESS or AWAITING_PARTS, including orders with payments or reservations; required adjustments are handled by FIN-01 and the stock module. Cancellation does not itself refund payments or retain/forfeit deposits; all such financial actions are explicit and governed by FIN-01. Applicable reservations are released, while consumed parts follow the inventory module's separate physical-return workflow. Cancellation, refund and physical stock return remain separately auditable.
- [ ] AC-14: Cross-Shop transfer is routed to SO-XFER-SPEC and cannot be implemented through direct Shop/Company reassignment.
- [ ] AC-15: Replayed or concurrent status/payment commands cannot cause duplicate events, stock movements or reservation consumption. Concurrent order creation cannot allocate duplicate Shop-scoped display numbers, and cancelled numbers are never reused.
- [ ] AC-16: Every Service catalogue record defaults `requiresBadSectorCount` to `false`; the ServiceOrder HDD bad-sector count is required if at least one selected Service has the flag set to `true`, and otherwise remains optional. The value accepts whole numbers greater than or equal to zero.
- [ ] AC-17: ServiceOrder editing never mutates Customer master data. Equipment/service information can be edited through the order edit workflow, separately from payment and handover actions.
- [ ] AC-18: Payment and handover commands do not alter Customer, Device, Fault or ServiceOrder line details; they append the corresponding `ServiceOrderHistory` entry.
- [ ] AC-19: Pickup is accepted from `FIXED` and `NOT_FIXED`, changes lifecycle status to `PICKED`, preserves the technical outcome and applies the corresponding stock rules; EMPLOYEE, MANAGER and ADMIN may perform it.
- [ ] AC-20: Every successfully committed user-visible ServiceOrder action appends exactly one chronological, employee-attributed `ServiceOrderHistory` entry in the same transaction; failed or rolled-back actions do not create entries. `History` is the interface label; `ServiceOrderEvent` remains internal and is not rendered as a second timeline.
- [ ] AC-21: During collection of a `NOT_FIXED` order, a `MANAGER` or `ADMIN` can execute an eligible partial/total refund of settled payments or refundable deposit balances through FIN-01; refunds are explicit, original-tender only, capped by the unrefunded amount and are not automatic on pickup.
- [ ] AC-22: Allow `FIXED` → `IN_PROGRESS` only when `balance_due > 0`; preserve active stock reservations and do not reverse payments or inventory postings. Reject the transition when `balance_due = 0` and reserved parts have been consumed. A later rework request after settlement must use a separate corrective workflow.
- [ ] AC-23: Pickup is exposed as `POST /api/v1/service-orders/{serviceOrderId}/pickup`, requires an authenticated ShopSession, a fresh employee code/password challenge and a valid `Idempotency-Key`.
- [ ] AC-24: For `FIXED`, Pickup accepts an empty stock-disposition list and leaves every reservation, stock balance and movement unchanged, regardless of financial balance.
- [ ] AC-25: For `NOT_FIXED`, the request accounts for every currently active reservation line exactly once; only active reserved quantities may be used, unused quantities are released, and released quantity is calculated by the server.
- [ ] AC-26: Before a committed idempotent replay returns the original status/body, current employee credentials, active status, Company membership and Pickup permission are revalidated. The normalized business-payload hash and stored request snapshot exclude employee credentials; raw credentials are never persisted or logged. Reusing the key with a different business payload or resource scope returns `409 idempotency_key_reused`.
- [ ] AC-27: Two distinct concurrent Pickup commands for one ServiceOrder cannot both commit. Exactly one may transition the order to `PICKED`; the other receives `409 service_order_pickup_conflict`.
- [ ] AC-28: Any failure in the Pickup transaction rolls back the status, `picked_at`, event, Note, idempotency record and all applicable stock/reservation effects.
- [ ] AC-29: Pickup never changes payment, deposit, refund, balance-due, Customer, Device, Fault or ServiceOrder line data.

- [ ] AC-30: ServiceOrder creation is permitted for `EMPLOYEE`, `MANAGER` and `ADMIN` only when an authenticated active ShopSession is present and a fresh `employeeCode`/`employeePassword` challenge validates an active employee belonging to the Shop's Company with create permission. Revalidate credentials on every attempt, including idempotent retries; never accept client-supplied Shop, Company or actor identity.
- [ ] AC-31: Creation requires a valid UUID `Idempotency-Key` scoped to the active Shop and create operation. Within the same Shop + operation scope, the same key and normalized business payload return the original `201` status and response body without duplicate records, number allocation, events or ServiceOrderHistory; the same key with a different payload returns `409 idempotency_key_reused`. The same UUID used in a different Shop or operation is an independent scope and does not conflict. Concurrent same-scope duplicates cannot create a second order. Revalidate employee credentials before replay and exclude credentials from hashes, snapshots and logs.
- [ ] AC-32: Successful creation returns `201 Created` without a `Location` header until a matching GET endpoint exists, plus the complete committed ServiceOrder resource defined in §7.11, including independent persisted Customer/Device references, line and Fault snapshots, calculated totals, initial status, mandatory creation-history entry and optional manual-note entry. The response contains no raw credentials, security internals or fabricated payment/deposit/cash records.
- [ ] AC-35: Device is an independent Company-level record and has no `customer_id`; a ServiceOrder stores Customer and Device references independently and rejects either reference when it is missing, inactive or outside the active Shop's Company. Reusing one Device for a different Customer in another ServiceOrder is permitted.
- [ ] AC-33: ServiceOrder creation is atomic: the ServiceOrder, independent Customer and Device references, lines, Fault links, Shop-scoped display-number allocation, mandatory creation event, mandatory creation-history entry, optional manual-note entry and idempotency result commit together. Any failure rolls back every creation effect; rejected requests consume no display number and leave no partial records.
- [ ] AC-34: Creation enforces all booking rules server-side against current Company/Shop scope and catalogue state: Customer and Device must be valid for the active Company; every Fault and catalogue item must exist, be active and belong to that Company; at least one Fault and one Product/Service line are required; Product quantities are positive whole numbers, Service quantity is exactly one, and `badSector` is a non-negative whole number required whenever any selected Service has `requiresBadSectorCount = true`. Reject duplicates or invalid/inactive/foreign references as specified in §§7.2–7.10 without exposing cross-Company record existence.

## 10. Test scenarios

- Shop isolation: list, detail, update, requirement and command attempts using another Shop's ServiceOrder ID.
- Company ownership: reject customer, catalogue or Fault IDs belonging to another Company.
- Booking validation: missing required fields, missing device serial, empty Fault list, empty lines, invalid Product/Service kind, invalid quantities and invalid amounts.
- ServiceOrder creation authorization: create as EMPLOYEE, MANAGER and ADMIN; reject missing/invalid/expired ShopSession, wrong employee credentials, inactive employee, wrong-Company employee and valid employee without create permission; verify fresh credentials are required on every retry and actor identity is server-resolved.
- ServiceOrder creation idempotency: within one Shop + operation scope, the same key/same normalized payload returns the original 201 status and body, without a `Location` header while no matching GET endpoint exists; the same key/different payload returns 409; the same UUID in different Shops is independent; verify the operation/resource scope is enforced by the unique key. Replay after employee deactivation or permission revocation is rejected; credentials are excluded from hashes, snapshots and logs.
- ServiceOrder creation idempotency concurrency (PostgreSQL): using separate connections and synchronized concurrent requests, prove that two requests with the same key and payload produce exactly one committed ServiceOrder and the identical original 201 status/body, without a `Location` header; same key with a different payload produces one creation and one 409; when the first transaction rolls back while the second waits, the second acquires the key and can create; a lock/statement timeout returns retryable 409 idempotency_request_in_progress only when the outcome cannot be determined within the request budget; the normal unique-key wait resolves to replay or claim, not this timeout response.
- ServiceOrder creation post-commit response loss: commit the creation but simulate connection loss before the client receives the response; retry with the same key and valid fresh credentials and verify the original status/body is replayed without a `Location` header or a second order, number, event or Note.
- ServiceOrder creation response and HTTP errors: verify 201 without a `Location` header and the complete persisted resource, immutable line/catalogue snapshots, Fault references, calculated totals, initial status and optional Note; standard error envelope (code, message, optional errors) and stable status/code mapping for malformed body, invalid primitive format, missing employee credentials, invalid employee credentials, forbidden actor, scoped not-found references, idempotency key reuse, business-rule rejection and unexpected failure. Verify no credentials, security internals, provider details, cross-Company existence information, payment, deposit or cash-drawer data are returned.
- ServiceOrder creation numbering and concurrency: concurrent creates with different keys within one Shop receive distinct sequential numbers; different Shops maintain independent counters; cancelled numbers are never reused; rejected/rolled-back requests do not consume a number. Inject rollback after allocation and prove the counter increment rolls back.
- ServiceOrder creation atomicity: inject failures during order, Device association, line, Fault, display-number, event, Note and idempotency persistence; verify all creation effects roll back and the same key can be claimed on retry after rollback.
- ServiceOrder creation ownership and catalogue rules: missing/inactive/foreign-Company Customer, Device, Fault, Product or Service; duplicate Fault IDs; inactive catalogue entries; duplicate serial values with explicit Device selection; verify no silent Device merge and no Customer master mutation.
- ServiceOrder creation conditional validation: `badSector` absent when required, absent when not required, zero, negative, fractional and non-numeric; mixed qualifying/non-qualifying Services; Product quantity zero/negative/fractional; Service quantity other than one.
- Conditional HDD bad-sector validation: qualifying Service selected with missing count; non-qualifying Service selected with the field absent; order includes both qualifying and non-qualifying Services.
- Customer/device selection: existing customer, new customer, existing device by serial, changed device data and duplicate serial conflict.
- Status concurrency: stale transition, duplicate request, illegal transition, CREATED to IN_PROGRESS only through explicit start-work, CREATED/IN_PROGRESS to AWAITING_PARTS with blocking shortage, resume before/after full reservation, `NOT_FIXED` to `IN_PROGRESS` before handover, `FIXED` to `IN_PROGRESS` before full settlement with reservations retained, rejection after full settlement/stock consumption, prohibition on resuming after pickup, `FINISHED` rejection and FIXED with blocked requirement.
- Stock settlement: partial payment, explicitly applied deposit, zero balance, negative inventory balance, idempotent retry and reservation consumption exactly once.
- Pickup API: verify ShopSession authorization, route binding, required UUID `Idempotency-Key`, fresh employee code/password validation, permission matrix, request DTO validation and response contract.
- Pickup from `FIXED`: allow with zero, partial or outstanding balance; reject non-empty `partsUsed`; verify no reservation changes and no stock movements.
- Pickup from `NOT_FIXED`: test every active reservation line exactly once, used quantity at zero, partial and full reserved amount, release calculation, zero-use release-all, no active reservations, and rejection of missing/duplicate/foreign/released/unreserved reservation lines or over-quantity.
- Pickup atomicity: inject failures at status update, event insert, Note insert, stock movement, reservation update and idempotency persistence; verify complete rollback.
- Pickup idempotency: same key/same payload returns original response; same key/different payload or resource returns `409 idempotency_key_reused`; rolled-back request can be retried.
- Pickup concurrency: distinct keys racing on one order yield exactly one committed Pickup and one `409 service_order_pickup_conflict`; verify the loser refreshes.
- Pickup invariants: financial balance/deposit do not block Pickup; no payment/refund/balance mutation; explicit confirmation; technical outcome preserved; no direct undo; event/Note actor attribution; no order detail mutation.
- ServiceOrderHistory traceability: verify creation, editing, diagnosis, status, parts, payment, deposit, refund, handover, cancellation and transfer actions each append one actor/time/action entry; verify entries are immutable and not created for failed/rolled-back commands.
- NOT_FIXED collection refunds: validate partial/full refund of eligible settled payments and held refundable deposits through FIN-01, `MANAGER`/`ADMIN` challenge, original-tender-only allocation, deposit/payment refundable caps, duplicate prevention and no automatic refund when status becomes PICKED.
- Authorization: EMPLOYEE/MANAGER/ADMIN profile matrix per action; fresh employee code/password challenge for every protected command; inactive/wrong-Company employee rejection; no cached authentication or EmployeeActionAuthorization token; server-resolved actor attribution; ShopSession-only reads.
- Audit: status change plus event/note atomicity, immutable prior lines/faults and event chronology.
- Cancellation/refund: allow cancellation from CREATED, IN_PROGRESS and AWAITING_PARTS with and without payments/reservations; reject cancellation from FIXED, NOT_FIXED and PICKED; verify no automatic refund or deposit forfeiture, explicit FIN-01 financial actions, reservation release, separate return of consumed parts, partial refund, refund cap and `MANAGER`/`ADMIN` authorization.

## 11. Owner decisions received — 2026-11-19

- **SO-OPEN-01 — RESOLVED:** New ServiceOrders start in `CREATED`.
- **SO-OPEN-02 — PARTIALLY RESOLVED:** Device serial number is mandatory. The inspected legacy form also requires brand, model, at least one Fault and at least one Product/Service line; no contrary change was requested.
- **SO-OPEN-03 — RESOLVED:** Each ServiceOrder references exactly one Device; serial number is mandatory but not Company-unique. The operator may explicitly select/reuse an existing Device.
- **SO-OPEN-04 — RESOLVED:** `badSector` means HDD bad-sector count. Each Service catalogue record has a `requiresBadSectorCount` flag, default `false`. The count is mandatory when any selected Service has the flag set to `true`; otherwise it is optional. It must be a whole number greater than or equal to zero, with no additional upper bound defined in this SPEC.
- **SO-OPEN-05 — RESOLVED:** The ServiceOrder workflow must not edit Customer master data. Equipment/service information may be edited subject to lifecycle restrictions. Payment and handover actions must not modify order details and may only append a Note alongside their own financial/handover event. Product/Service line changes are blocked after the first stock reservation or recorded payment, whichever occurs first.
- **SO-OPEN-07 — SUPERSEDED 2026-11-20:** Pickup is allowed from both `FIXED` and `NOT_FIXED`; it changes lifecycle status to `PICKED` and preserves technical outcome. An outstanding balance or held deposit does not block Pickup.
- **SO-OPEN-08 — RESOLVED:** EMPLOYEE, MANAGER and ADMIN may mark an order `NOT_FIXED` and hand over a `NOT_FIXED` order. Cancellation and financial operations remain restricted to MANAGER/ADMIN where specified by this SPEC and FIN-01.
- **SO-OPEN-11 — RESOLVED:** Every successfully committed action in the ServiceOrder context appends an immutable, chronological, employee-attributed `ServiceOrderHistory` entry; the structured event/financial record remains authoritative.
- **SO-OPEN-12 — RESOLVED:** When collecting a `NOT_FIXED` order, eligible settled payments and refundable deposit balances may be refunded through FIN-01. Refund remains a separate, explicit `MANAGER`/`ADMIN` action, not an automatic pickup side effect; original-tender and refundable-balance controls apply.
- **SO-OPEN-07a — RESOLVED:** A `NOT_FIXED` device may be handed over with an outstanding balance or held deposit. Handover does not settle, waive or automatically refund the balance; FIN-01 continues to govern the financial records.
- **SO-OPEN-13 — RESOLVED/REFINED 2026-11-20:** `NOT_FIXED` payment settlement never consumes parts. At Pickup, consume actual used quantities only from active reservations and release the unused remainder atomically, regardless of balance. `FIXED` Pickup makes no stock changes; normal full-settlement consumption remains unchanged.

## 12. Product-owner decisions — all resolved

- [x] **SO-OPEN-03 — Device identity — RESOLVED:** Each ServiceOrder references exactly one Device. Serial number is mandatory but not Company-unique; duplicate serial values are allowed. During booking, the operator may explicitly select/reuse an existing Device record.
- [x] **SO-OPEN-04a — Bad-sector trigger — RESOLVED:** Configure `requiresBadSectorCount` as a boolean on each Service catalogue record, default `false`. Require the ServiceOrder count when any selected Service has the flag set to `true`; otherwise it is optional. Accept whole numbers greater than or equal to zero; no additional upper bound is defined in this SPEC.
- [x] **SO-OPEN-05a — Line and price history — RESOLVED:** Product/Service lines cannot be added, edited, removed or repriced after the first stock reservation or after any payment is recorded (including a partial payment), whichever happens first. Before that point, line changes are permitted and must preserve the required history. Issued document snapshots remain governed by REP-01.
- [x] **SO-OPEN-05b — ServiceOrder edit status boundary — RESOLVED (2026-12-21):** The ServiceOrder edit workflow is permitted only while lifecycle status is `CREATED`, `IN_PROGRESS` or `AWAITING_PARTS`. Editing is blocked in `FIXED`, `NOT_FIXED`, `PICKED` and `CANCELLED`. This status rule applies to the general edit operation; the independent Product/Service line and price lock still applies after the first stock reservation or first recorded payment, including partial payment. Customer master data is never edited through ServiceOrder.
- [x] **SO-OPEN-06 — State machine — RESOLVED:** `FINISHED` is not used in the target lifecycle. `NOT_FIXED` may return to `IN_PROGRESS` for another repair attempt until handover. Cancellation is allowed only from `CREATED`, `IN_PROGRESS` or `AWAITING_PARTS`, even with payments or stock reservations; required financial and stock adjustments follow FIN-01 and the stock module. Cancellation is prohibited from `FIXED`, `NOT_FIXED` and `PICKED`. Refunds are financial events, not lifecycle statuses.
- [x] **SO-OPEN-07a — Handover and balance — RESOLVED:** A `NOT_FIXED` device may be handed over with an outstanding balance or held deposit. Handover sets `PICKED` without settling, waiving or automatically refunding any amount. Financial balances remain under FIN-01; eligible refunds are separate explicit `MANAGER`/`ADMIN` actions.
- [x] **SO-OPEN-09 — Cancellation and deposits — RESOLVED:** Cancellation does not automatically refund payments, retain/forfeit deposits or create financial adjustments. Refunds, deposit applications/forfeitures and other financial consequences are separate explicit actions governed by FIN-01. Applicable stock reservations are released; already-consumed parts follow the inventory module's separate physical-return workflow.
- [x] **SO-OPEN-10 — Numbering and language — RESOLVED:** Each Shop has its own sequential ServiceOrder display-number sequence. Each order also has a globally unique internal identifier. Display numbers are never reused, including after cancellation, and allocation must be concurrency-safe. English is the only v1 UI language; localization remains centralized for future translations.

## 13. Technical reconciliation findings — 2026-11-20

- **Refund eligibility and permissions:** payment refunds on ServiceOrders require a settled incoming `PAYMENT`, positive refundable remainder, technical outcome `NOT_FIXED`, and lifecycle `NOT_FIXED` or `PICKED`; deposit refunds use the separate `DEPOSIT_REFUND` flow. Both `MANAGER` and `ADMIN` may execute eligible refunds with fresh credentials. Deposit forfeiture remains governed by its separate FIN-01 permission rule.
- **Employee profiles:** all `TECHNICIAN` references in the prior SO-01 draft are superseded. Supported profiles are exactly `EMPLOYEE`, `MANAGER` and `ADMIN`; `ADMIN` inherits `MANAGER`. This SPEC grants the operational ServiceOrder actions in BR-04 to `EMPLOYEE`.
- **Employee command authentication:** every protected command requires a fresh employee code/password challenge. The backend resolves the employee and validates active status, Company membership and action permission at command start. No employee identity/role is added to `ShopSession` or OIDC tokens. No `EmployeeActionAuthorization` token, entity, endpoint, foreign key or consumption step is used. Events and ServiceOrderHistory use the server-resolved employee identity/name snapshot.
- **Read access:** list/detail/search remain ShopSession-scoped and do not require employee challenge; protected commands require the challenge described above.
- **Customer integrity:** ServiceOrder edits may update the order's Device and operational details, but never mutate the linked Customer master record.
- **State-machine boundary:** booking remains `CREATED` until an explicit start-work command; a blocking shortage may move it directly to `AWAITING_PARTS`, and receiving/reserving parts never starts work automatically. `NOT_FIXED` may return to `IN_PROGRESS` before handover. The legacy `Undo Fixed` action is preserved with the approved constraint: `FIXED` may return to `IN_PROGRESS` only while a balance remains due; reservations stay active. After full settlement consumes the reserved parts, direct reversal is rejected and later rework requires a separate corrective workflow. `FINISHED` and `REFUNDED` are not target lifecycle statuses.
- **Shared architecture documents:** `domain-model.md` and `database-model.md` now reflect the current `EMPLOYEE` / `MANAGER` / `ADMIN` model and direct employee credential validation. `authentication-persistence.md` retains the former employee authorization design only as an explicitly retired section; Shop/OIDC persistence remains applicable. Older employee-role and one-use authorization ADR text is historical under the supersession notice at the top of `architecture-decisions.md`.
- **Numbering/persistence:** enforce a globally unique internal ID and unique `(shop_id, display_number)`. Allocate the next Shop-scoped display number atomically in the order-creation transaction; never reuse allocated numbers. Before the line lock, persist line/fault changes as logical updates/removals and append before/after snapshots to ServiceOrderEvent; do not hard-delete historical child rows. Physical schema/migration details remain subject to DATA-05 review.

## 14. Approval

- Product approval: COMPLETE — all product-owner questions recorded in this SPEC are resolved.
- Technical reconciliation: IN PROGRESS — implementation authorization was granted by the Product Owner in this conversation (2026-12-07). Shared architecture and database model define `ServiceOrderHistory` as the sole user-visible timeline and `ServiceOrderEvent` as internal audit evidence. Remaining reconciliation includes complete DTO/error contracts, command transactions, persistence constraints, regression coverage and consistency cleanup throughout this SPEC.
- Implementation authorization: NOT GRANTED — implementation remains blocked until technical approval and required legacy/architecture reconciliation are complete.



## Simplified Parts to Buy view — owner decision

The Shop-scoped Parts to Buy list presents two visibly distinct sections or source labels: (1) **ServiceOrder demand**, automatically calculated uncovered Product-part requirements grouped by Product and broken down by originating ServiceOrder (order number, customer/device context and quantity still needed); and (2) **Manual entries**, reminders for additional parts not planned on a ServiceOrder. Keep these sources separate and never combine manual quantities into calculated ServiceOrder demand totals. Order both sections by creation date descending (newest first): manual entries by entry creation time; calculated Product groups by the newest contributing ServiceOrder creation time, with each group's contributing orders also ordered newest first. A manual entry may select an existing Product or use a free-text description for a part not yet in the catalogue. Its quantity defaults to `1` and may be changed to any positive whole number. Existing Products display all external reference links maintained centrally on the Product catalogue record. Free-text entries may store multiple external reference URLs directly on the manual entry. A manual entry can be permanently deleted; deletion affects only that manual entry and its entry-owned reference URLs, and does not modify ServiceOrder requirements, events or ServiceOrderHistory. Links are informational only and do not represent tracked supplier or purchase records. The automatic ServiceOrder portion recalculates when requirements, stock availability or reservations change; manual entries remain separately identifiable. Employees use the list to see what parts need replenishment and buy externally using their preferred channel. The application does not record suppliers, purchase orders, external purchases, delivery/ETA, or supplier receipts.


## Pickup command — approved cross-outcome behavior (2026-11-20)

Pickup is the physical customer handover command and is allowed from either technical outcome, `FIXED` or `NOT_FIXED`. It changes the lifecycle status to `PICKED`, records `picked_at`, and preserves the technical outcome independently. It is not a payment, settlement, refund, cancellation or stock-settlement shortcut. An outstanding balance or held deposit never blocks Pickup and is not changed by it.

**Authorization and confirmation**
- `EMPLOYEE`, `MANAGER` and `ADMIN` may perform Pickup, subject to the current employee access matrix.
- Every attempt requires a fresh employee code/password challenge for the acting employee. Resolve and validate the employee server-side; attribute the command, event, stock movements and Note to that employee.
- Before confirmation, show the order, customer, acting employee and (for `NOT_FIXED`) each active reservation with reserved, used and released quantities. Require explicit final confirmation and communicate that Pickup has no direct undo/cancel action.
- Pickup must not edit Customer, Device, Fault, ServiceOrder lines or financial records.

**Stock disposition**
- For `FIXED`, Pickup creates no stock movement and does not consume, release or otherwise change reservations. The normal payment-settlement rule remains authoritative: active reservations are consumed atomically when settled payments and explicitly applied deposits reduce the balance to zero. If the order is still unpaid/part-paid at Pickup, reservations remain active until that normal settlement occurs.
- For `NOT_FIXED`, show every active reservation and its remaining active reserved quantity after any earlier consumption during repair. For each line, initialize integer `used_quantity` to zero and calculate `released_quantity = remaining_active_reserved_quantity - used_quantity`. Require `0 <= used_quantity <= remaining_active_reserved_quantity`. Only quantities still covered by active reservations may be consumed at Pickup; quantities already consumed during repair must not be counted or consumed again.
- On successful `NOT_FIXED` Pickup, consume the additional used quantity and release the unused remainder for every active reservation in the same transaction. If all additional used quantities are zero, release all remaining active reservations. If there are no active reservations, skip the stock-disposition step and allow Pickup.
- Stock disposition is independent of the financial balance, including a zero balance or an outstanding balance.

**Atomicity, concurrency and idempotency**
- One database transaction must persist lifecycle status `PICKED`, `picked_at`, immutable event `SERVICE_ORDER_PICKED_UP`, the required append-only Note, and applicable `NOT_FIXED` reservation/stock changes. Any failure rolls back every effect.
- Require an `IdempotencyKey` per command. Replaying a key for a committed command returns its original result without repeating effects. A rolled-back attempt may be retried. Distinct concurrent commands for the same order must be serialized/guarded so only one can commit; the loser receives a conflict and must refresh.
- Pickup cannot be directly undone or cancelled. Any correction is a separate auditable operation requiring employee, reason and timestamp, with explicit stock movements; it must not reactivate reservations automatically.

**Notes**
- General: `Service order picked up by {Employee}.`
- `NOT_FIXED` with used parts: append `Parts used: {details}. Parts released: {details}.`
- `NOT_FIXED` with active reservations and zero usage: append `All reserved parts released.`
- `NOT_FIXED` with no active reservations: use only the general Note.
- The timestamp is structured metadata and need not be repeated in Note text.


## Product-part requirements during repair — approved (2026-11-23)

### Explicit reservation as a separate action — approved (2026-12-13)

Recording a requirement records demand only. The operator must separately select the requirement and request a reservation quantity; stock receipt, requirement creation and requirement quantity increases never reserve stock automatically. Reservation allocation is atomic, concurrency-safe and limited to current availability. A release is also explicit unless it is an atomic consequence of another explicit operation defined by this SPEC.

### Initial STOCK-03 HTTP commands — approved (2026-12-13)

All commands below require the authenticated ShopSession, a fresh employee code/password challenge, and a UUID `Idempotency-Key` header. Company, Shop and acting Employee identity are resolved by the backend; the client supplies no ownership or actor IDs.

- `POST /api/v1/service-orders/{serviceOrderId}/part-requirements`: records a requirement for an active Product ServiceOrderItem. Request fields: `serviceOrderItemId` (positive decimal string), `requiredQuantity` (positive whole number), optional `blocksWork` (defaults to `true`), `employeeCode` and `employeePassword`. Returns the requirement with zero covered quantity and the full required quantity uncovered. It must not create a reservation.
- `PUT /api/v1/service-orders/{serviceOrderId}/part-requirements/{requirementId}`: updates `requiredQuantity` and `blocksWork`. Increasing quantity changes demand only and does not reserve stock. Decreasing below the already covered quantity is rejected until the operator explicitly releases the excess reservation.
- `POST /api/v1/service-orders/{serviceOrderId}/part-requirements/{requirementId}/cancellations`: logically cancels the requirement and releases any remaining active reservations atomically. Consumed quantities remain historical and are not reversed.
- `POST /api/v1/service-orders/{serviceOrderId}/part-requirements/{requirementId}/reservations`: explicitly requests a positive whole-unit reservation quantity. Request fields: `requestedQuantity`, `employeeCode` and `employeePassword`. The response reports the actual reserved quantity and remaining uncovered quantity; partial allocation is valid.
- `POST /api/v1/service-orders/{serviceOrderId}/part-requirements/{requirementId}/reservation-releases`: explicitly releases a positive whole-unit quantity from active reservations. Request fields: `quantity`, `employeeCode` and `employeePassword`. It cannot release consumed or already released quantities.

Each command commits its domain event, exactly one linked `ServiceOrderHistory` entry, stock/requirement mutations and idempotency response atomically. Replaying a committed key with the same normalized request returns the original response and creates no duplicate effects. Reusing a key for a different request returns a conflict.

### Editing Product-part requirement quantities — approved (2026-11-23)

### Removing a Product-part requirement — approved (2026-11-23)

### Explicit Product-part consumption during repair — approved (2026-11-23)

The employee-authorized consumption command is exposed as `POST /api/v1/service-orders/{serviceOrderId}/part-requirements/{requirementId}/consumptions`. The request contains `reservationLineId` (positive decimal string), positive whole-number `quantity`, `employeeCode` and `employeePassword`, plus a UUID `Idempotency-Key` header. The reservation line must belong to the selected requirement, ServiceOrder and active Shop. Only `IN_PROGRESS` orders accept consumption. The command may consume a partial quantity and returns the consumed quantity and reservation-line identity; it does not change lifecycle status, requirement quantity or financial balances.

The employee-authorized correction command is exposed as `POST /api/v1/service-orders/{serviceOrderId}/part-requirements/{requirementId}/consumption-reversals`. The request contains `originalConsumptionMovementId` (positive decimal string), positive whole-number `quantity`, a mandatory non-empty `reason` (maximum 500 characters), `employeeCode` and `employeePassword`, plus a UUID `Idempotency-Key` header. The original movement must be a consumption movement belonging to the selected requirement, ServiceOrder and active Shop. A reversal may be partial and cumulative reversals cannot exceed the original movement quantity. It appends a positive `SERVICE_CONSUMPTION_REVERSAL` movement linked to the exact original movement, increases physical stock, and restores the same quantity to the original reservation line. The original `quantity_consumed` remains unchanged; `quantity_reversed` tracks the cumulative compensating amount. Reversals are idempotent, employee-attributed and recorded in the ServiceOrder event/history. Reversals are rejected after the ServiceOrder is cancelled or picked up, or after the part requirement itself is cancelled.

#### Multiple partial consumption records per reservation — approved (2026-11-23)

#### Correcting a recorded part consumption — approved (2026-11-23)

A confirmed Product-part consumption record must never be edited or deleted. If a consumption was recorded incorrectly, an employee may create a separate compensating reversal operation.

- The reversal must reference the exact original consumption record and may reverse all or part of its quantity. The cumulative reversed quantity cannot exceed the original consumed quantity.
- A mandatory non-empty reason is required. The acting employee must pass a fresh employee code/password challenge; the backend resolves the employee and records the actor and server UTC timestamp.
- A successful reversal increases physical Product `qty` by the reversed quantity and restores the same quantity to the associated ServiceOrder reservation, without exceeding that reservation's original reserved quantity. The restored quantity becomes active reserved stock and remains earmarked for that ServiceOrder.
- The original consumption, every reversal, and all related stock movements remain immutable and auditable. A reversal does not delete or rewrite the original consumption record.
- Persist the compensating stock movement, restored reservation quantity, immutable employee-attributed ServiceOrder event and append-only `ServiceOrderHistory` entry atomically. Any failure rolls back all effects.
- Reversal must be concurrency-safe and idempotent so the same consumed quantity cannot be restored more than once. A reversal cannot exceed the unreversed remainder of its original consumption.
- Persist gross consumed and cumulative reversed quantities separately. Gross consumption remains monotonic; the active reservation quantity is `quantity_reserved - quantity_consumed + quantity_reversed - quantity_released`. A reversal movement is positive and references the exact original negative consumption movement. Database constraints reconcile both counters with the immutable movement ledger.


The same active reservation may receive multiple separate consumption records over the course of the repair. Each record represents only the additional quantity consumed in that operation; it does not replace or repeat earlier consumption.

- Example: for a reservation of 5 units, an employee may record 2 units consumed in one operation and 1 unit in a later operation. The remaining active reserved quantity is then 2.
- Every new consumption command validates against the current remaining active reserved quantity, not the original reservation quantity.
- Each partial consumption is independently attributed to the acting employee and timestamped, with its own immutable stock movement, ServiceOrder event and append-only `ServiceOrderHistory` entry.
- All effects of each individual consumption command are atomic and concurrency-safe. Competing commands cannot consume more than the remaining active reserved quantity.
- The cumulative consumed quantity plus the remaining active reserved quantity plus any released quantity must reconcile to the original reserved quantity. Previously consumed quantities are never available for another consumption or release.


An employee may explicitly record actual Product-part consumption while the ServiceOrder is in `IN_PROGRESS`. This is a distinct stock operation; creating a requirement or reserving stock does not itself consume physical stock.

- Consumption must reference an active reservation belonging to the same ServiceOrder and Shop. The requested consumed quantity must be a positive whole number and cannot exceed the remaining active reserved quantity.
- On successful consumption, decrement physical Product `qty` and the reservation's remaining active quantity by exactly the consumed amount. Preserve the original requirement quantity and historical reservation/consumption records; never delete or rewrite prior stock events.
- Consumption, physical stock movement, reservation balance update, immutable employee-attributed ServiceOrder event and append-only `ServiceOrderHistory` entry must commit atomically. A failure must roll back all effects.
- Each consumed quantity is posted exactly once and cannot be consumed again through settlement, later repair actions or Pickup. Subsequent stock disposition operates only on the remaining active reserved quantity.
- Consumption is not permitted from unreserved stock or beyond the active reservation. It does not change ServiceOrder lifecycle status or financial balances.
- Existing outcome-specific settlement remains in force: for `FIXED`, full financial settlement consumes any remaining active reserved quantities; for `NOT_FIXED`, Pickup records any additional usage from remaining active reservations and releases the unused remainder. Previously consumed quantities are excluded from both operations.


An operator may remove a Product-part requirement while its ServiceOrder is in `CREATED`, `IN_PROGRESS` or `AWAITING_PARTS`.

- All active reservations associated with the removed requirement are released atomically with the removal. Releasing a reservation does not change the Product's physical `qty`.
- Removal is logical, not physical deletion: preserve the requirement, its Product identity/name snapshot, reservation history and related stock events for audit/history. The requirement is marked as removed/inactive and is excluded from current uncovered-demand calculations.
- Persist the removal, reservation releases, immutable employee-attributed event and append-only `ServiceOrderHistory` entry in one transaction. A failed operation must not leave a partially removed requirement or partially released reservations.
- Requirement removal is prohibited when the ServiceOrder is `FIXED`, `NOT_FIXED`, `PICKED` or `CANCELLED`.
- Removing a requirement never changes the ServiceOrder lifecycle status automatically. Existing status and stock-settlement rules remain authoritative.


An operator may increase or decrease a Product-part requirement quantity while the ServiceOrder is in `CREATED`, `IN_PROGRESS` or `AWAITING_PARTS`. Requirement quantities remain positive whole numbers greater than zero.

- Increasing the required quantity changes only the requirement. It never reserves stock automatically; any additional reservation must be requested through the separate, explicit reservation action.
- Decreasing the required quantity is allowed only when the new quantity is not below the quantity already reserved or consumed. If active reservations exceed the intended new requirement, the operator must first perform a separate, explicit release action; the quantity-edit command must not release stock implicitly.
- The requested requirement quantity, active reserved quantity and uncovered quantity remain distinct values; changing the requirement does not silently rewrite the original Product identity/name snapshot.
- Every successful requirement quantity change must be recorded as an immutable, employee-attributed ServiceOrder event and append-only `ServiceOrderHistory` entry in the same transaction. Failed operations must not leave partial requirement changes.
- Requirement quantity editing is prohibited when the ServiceOrder is `FIXED`, `NOT_FIXED`, `PICKED` or `CANCELLED`. Existing status, payment and stock-settlement rules remain authoritative; editing a requirement never changes lifecycle status automatically.


Recording a Product-part requirement or changing its required quantity never reserves stock. Reservation is always a separate, explicit employee action:

- The operator selects the specific requirement and enters the quantity to reserve. The command must not infer a reservation request from requirement creation, quantity increase, stock receipt or any other operation.
- The reservation command validates current availability after acquiring the canonical ServiceOrder and ShopInventory locks. Available-to-reserve quantity is physical on-hand stock minus quantities already covered by active reservations across the Shop.
- The command reserves only the quantity currently available, up to the explicitly requested quantity. Partial reservation is valid; any remainder stays uncovered/pending. If no quantity is available, no reservation is created.
- A reservation does not decrement or otherwise change physical stock `qty`. It only earmarks stock so it cannot be reserved by another operation.
- Reservation allocation must be atomic and concurrency-safe across competing orders/requirements for the same Product in the Shop. A concurrent attempt must re-evaluate availability against committed active reservations before allocating.
- Releasing a reservation is also an explicit stock action, except when release is an atomic consequence of another separately explicit operation such as removing a requirement or the approved Pickup disposition. Requirement quantity editing never releases stock implicitly.
- Reservation creation or partial allocation does not automatically change the ServiceOrder lifecycle status or start/resume repair work. Existing lifecycle transition rules remain authoritative.


A ServiceOrder may contain multiple Product-part requirements. Each requirement references an existing active Product catalogue item belonging to the same Company and records a required `qty` as a positive whole number greater than zero. Requirements may be added at different times during diagnosis and repair; adding a later requirement does not replace or overwrite previously recorded requirements.

Each requirement preserves an immutable snapshot of the referenced Product identity and name at the time the requirement is recorded. Later catalogue renames or other Product master-data changes must not rewrite the historical requirement snapshot. Product eligibility is validated by the backend when the requirement is recorded; the client cannot override Company ownership or active status.


### 7.21 Device directory lookup for ServiceOrder booking

The booking UI may select an existing active Device from the active Company's shared Device records or submit a new Device through the atomic ServiceOrder creation command.

**Endpoint**

`POST /api/v1/devices/queries`

**Request body**

```json
{
  "search": "Dell ABC123",
  "page": 1,
  "pageSize": 25
}
```

- The endpoint requires an authenticated active ShopSession.
- Company scope is derived exclusively from the authenticated ShopSession. The request must not accept CompanyId or ShopId.
- Search is optional, case-insensitive and partial-match across Device brand, model and serial number.
- `page` must be positive and `pageSize` must be between 1 and 100. Search text is limited to 200 characters.
- Only active Devices are returned by default. Inactive records are not selectable for a new ServiceOrder.
- Results use the shared paginated directory response shape: `items`, `total`, `page` and `pageSize`. Each item contains `id`, `brand`, `model`, `serialNumber` and `isActive`.
- The endpoint is read-only. It does not create, update, merge or reactivate Device records.
- The selected Device identifier is submitted as `deviceId` to the ServiceOrder creation endpoint. When registering a new Device, the booking UI submits `newDevice` instead. Exactly one of those references is used for a creation request.
- Device serial numbers are not unique. Search results must not be treated as a uniqueness check or used to silently merge new Device records.

## FIN-01 ServiceOrder financial detail read integration

The authoritative financial projection is exposed independently of the aggregate detail endpoint:

`GET /api/v1/service-orders/{serviceOrderId}/financial-details`

- Requires the authenticated ShopSession. Company and Shop scope are derived server-side; the client must not send either identifier.
- Returns HTTP 404 for an order that does not exist in the active Shop, without disclosing cross-Shop existence.
- The response is a read-only `ServiceOrderFinancialDetailsDto` containing `serviceOrderId`, `currencyCode`, authoritative `total` and `balanceDue`, settled payment total, applied deposit total, settled refund total, payment transactions with their tender allocations, and deposit projections.
- Transaction and deposit monetary amounts are denominated in their returned `currencyCode`. The client must format values using that currency and must not recalculate the order balance from transaction rows.
- Deposit `availableHeld`, `receiptsSettled`, `applicationsTotal`, `refundsSettled` and `forfeituresTotal` are distinct projections. Do not treat a held deposit as an applied payment or combine these values into a second balance.
- The frontend client uses the authenticated Shop access token, supports request cancellation, and exposes API status/code/message errors. It does not implement financial writes; receipts, deposit applications, refunds and forfeitures remain the responsibility of their existing FIN-01 commands.
- This endpoint is not a substitute for the complete ServiceOrder detail projection in section 7.1 and does not authorize access to any other Shop's financial data.

### FIN-01 financial details in the ServiceOrder list

- Each ServiceOrder row may expand a read-only financial details panel using the FIN-01 financial details endpoint.
- The panel presents the server-provided order total, settled payments, applied deposits, settled refunds and balance due. The client must not derive or reconcile the balance locally.
- Payment transactions and their tender allocations are displayed separately from deposits. Deposit held amounts, settled receipts, applications, settled refunds and forfeitures remain distinct values.
- The panel is loaded on demand, supports cancellation when closed/unmounted, and offers retry after a read failure. It introduces no payment, deposit, refund or stock mutation.
