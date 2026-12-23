# REF-01 — Refurbished Inventory and Sales

**Status:** DRAFT — architecture and product-owner decisions are recorded; feature workflow and permission details require review before implementation.
**Type:** Company-catalogue / Shop-scoped serialized inventory and sales.
**Depends on:** AUTH-01/AUTH-02, CAT-01, EMP-01, SALES-01, FIN-01, STOCK-02/05, DATA-05.
**Related:** [Stock and Refurbishment](../02-architecture/stock-and-refurbishment.md), [Refurbished Condition Grades and Customer Complaint Workflow](../02-architecture/refurbished-condition-and-complaints.md), [Financial Model](../02-architecture/financial-model.md), [Sales](sales.md).

## 1. Objective

Replace the legacy refurbished-product catalogue and sale flow with individually tracked physical equipment. Each device is represented by one Company-unique `RefurbishedUnit`, held by one Shop at a time, inspected before ordinary sale, optionally reserved for a sale, and linked by exact identity to its SaleItem, payment plan, handover and later physical return.

This feature must reuse the existing Sale/SaleItem and FIN-01 PaymentTransaction/PaymentAllocation ledgers. STOCK owns serialized-unit reservation, transfer, consumption and return state changes. Do not introduce a second sale, payment or stock ledger.

## 2. Legacy references

Repository: https://github.com/hermanCosta/pchousestoremvn (branch `main`).

| Type | Source | Observed behavior / evidence |
|---|---|---|
| Model | `models/Refurb.java` | One Refurb row stores category, brand, model, price, quantity, optional manufacturer serial, notes, screen, processor, RAM, storage, GPU, battery health and six custom fields. It is Company-scoped. |
| Model | `models/RefurbSale.java` | Links a Sale to a Refurb row with quantity and total. The line does not identify an individual physical unit. |
| DAO | `dao/RefurbDAO.java` | CRUD, category filtering and text search; list queries are Company-scoped. |
| Controller | `controllers/RefurbController.java` | Orchestrates Refurb CRUD and searches. |
| View | `views/RefurbView.java` and category-specific Refurb views | Maintains category-oriented inventory screens and editable quantity/price/specification fields. |
| View | `views/NewRefurbSaleView.java` | Selects Refurb catalogue records, adds quantities to a Sale, resolves customer and captures an initial deposit amount. |
| Views | `CreatedRefurbSaleView.java`, `PickedRefurbSaleView.java`, `RefundedRefurbSaleView.java` | Legacy status-specific sale views. |
| Report | `RefurbSaleReceiptReport.jrxml`, `RefurbSaleOrderReport.jrxml` | Legacy refurbished-sale receipt/order print templates; replacement belongs to REP-01. |

The legacy `qty` field and RefurbSale quantity allow one catalogue record to represent multiple devices. The target intentionally does not preserve this ambiguity: every physical refurbished device has its own serialized-unit record. Do not import legacy quantity as a set of physical units without a separately approved data-validation and identity-mapping process. Legacy payment/deposit persistence and lifecycle statuses are not authoritative for the target.

## 3. Approved domain rules

| ID | Rule | Status / source |
|---|---|---|
| REF-BR-01 | A refurbished model/SKU is a Company-shared Product configured for `SERIALIZED_UNIT` tracking and linked to a configurable ProductCategory. | DECIDED — stock-and-refurbishment.md |
| REF-BR-02 | Each physical device has exactly one RefurbishedUnit. It has a required Company-unique internal asset code; manufacturer serial is captured when present and is optional only when no manufacturer serial exists. A populated normalized manufacturer + serial pair is Company-unique. | DECIDED — Product Owner decisions v15 |
| REF-BR-03 | Serialized units are not represented by ShopInventory quantity counters. Their stock is the exact set of RefurbishedUnit records and their current Shop/status. They cannot have negative quantity or be fabricated to satisfy a sale. | DECIDED — stock-and-refurbishment.md |
| REF-BR-04 | Initial unit statuses are AVAILABLE, RESERVED, IN_TRANSIT, SOLD, QUARANTINED and DISPOSED. A unit has one active status and one current Shop, except that an in-transit unit is unavailable at both Shops while its transfer is open. | DECIDED — stock-and-refurbishment.md |
| REF-BR-05 | Only a unit with a valid A/B/C cosmetic grade and passed required functional tests can be AVAILABLE for ordinary refurbished sale. Cosmetic grade is independent from functional test status. A failed unit remains QUARANTINED or in a separately authorized repair path. | DECIDED — refurbished-condition-and-complaints.md |
| REF-BR-06 | Category-specific technical specifications use ProductAttributeDefinition and typed RefurbishedUnitAttributeValue records; do not add a new SQL column for each category attribute. | DECIDED — domain-model.md |
| REF-BR-07 | A serialized SaleItem has quantity exactly one and references the exact RefurbishedUnit. A unit cannot be reserved or sold twice. Sale description, grade, known defects, included accessories and price are snapshotted at sale time. | DECIDED — domain-model.md / stock-and-refurbishment.md |
| REF-BR-08 | Refurbished-unit reservation is explicit, employee-authorized and uses the shared InventoryReservation aggregate. It sets the exact unit to RESERVED; release returns it to AVAILABLE; neither action changes quantity-tracked ShopInventory. | DECIDED — stock-and-refurbishment.md |
| REF-BR-09 | Payment is recorded only through FIN-01 PaymentTransaction/PaymentAllocation using CASH/CARD. Partial receipts do not mark the unit SOLD or permit handover. | DECIDED — financial-model.md |
| REF-BR-10 | Weekly instalment plans are allowed only for Sales containing one or more serialized refurbished units. The plan snapshots the cash price, down payment, financed amount, weekly schedule, due dates, amounts, handover model and customer-agreed terms. InstallmentSettlement bridges schedule rows to settled PaymentTransactions and supports many-to-many receipt allocation. | DECIDED — financial-model.md |
| REF-BR-11 | `LAYAWAY` is the only enabled handover model in v1. The exact unit remains RESERVED until the full plan is settled; handover then consumes the unit and records the actual handover date. | DECIDED — financial-model.md |
| REF-BR-12 | `CREDIT_SALE` (handover before full payment) is disabled until Irish legal/regulatory advice and a new explicit product-owner approval. No early handover, credit assessment or credit enforcement is part of v1. | BLOCKED — financial-model.md / DATA-08 |
| REF-BR-13 | Every sold refurbished unit receives a 12-month commercial guarantee from actual documented customer handover. The guarantee is additional to statutory consumer rights and snapshots the unit, SaleItem, dates and terms presented. | DURATION DECIDED; customer-facing coverage/exclusions require owner/legal review |
| REF-BR-14 | A financial refund does not automatically return a physical unit to stock. The exact original unit must be physically received through the separate StockReturn flow, quarantined, inspected and explicitly restocked after a passing inspection. | DECIDED — stock-and-refurbishment.md |
| REF-BR-15 | Serialized units transferred between Shops move by exact unit ID and quantity one. The unit is unavailable at both Shops while IN_TRANSIT. | DECIDED — stock-and-refurbishment.md |

## 4. Functional scope

### 4.1 Refurbished Product catalogue

- Maintain a Company-shared Product model/SKU with category, brand, model and default commercial description/price.
- Use configurable hierarchical ProductCategory records; examples include PC, Notebook, Console, TV and Monitor.
- Configure the Product as serialized-unit tracked. Do not create ShopInventory rows for it.
- Keep model-level catalogue information separate from physical-unit condition, inspection, serial, asset code and images.
- Search and filter by category, brand, model and supported technical attributes.

### 4.2 Physical unit registration and inspection

- Register one physical device at a time with its asset code, optional manufacturer serial, brand/model reference, current Shop, notes and applicable technical attributes.
- Record acquisition/source details only where the approved data model and workflow define them; do not assume supplier procurement is in scope.
- Record immutable inspection history with Shop, employee, timestamp, grade A/B/C, functional-test status, category checklist, cosmetic defects, missing accessories and notes.
- Attach private images using the approved PostgreSQL BYTEA image-storage policy and upload limits.
- A failed or incomplete inspection cannot make a unit AVAILABLE. A later passing re-inspection appends a new inspection; it does not overwrite prior evidence.
- A unit cannot be edited or deleted in a way that changes historical SaleItem, transfer, return or warranty identity. Corrections must preserve audit history.

### 4.3 Serialized-unit stock lifecycle

- Reserve and release the exact RefurbishedUnit through STOCK-owned operations and shared reservation persistence.
- Validate the unit's current Shop, status, passing inspection, no active reservation and no prior sale/transfer conflict under database concurrency controls.
- On successful LAYAWAY full settlement and authorized customer handover, atomically mark the exact unit SOLD, close its active reservation, record the handover event and create the 12-month commercial guarantee record.
- A failed/rolled-back command must leave no partial status, reservation, movement, event or financial effect.
- Transfers and physical returns follow the separate STOCK lifecycle. No quantity aggregate is manually incremented or decremented for serialized units.

### 4.4 Refurbished Sale and weekly instalments

- Create a Sale using the existing Sale/SaleItem aggregate and customer association. A SaleItem for a refurbished device references exactly one RefurbishedUnit and snapshots the sale-time description, grade, disclosed defects, accessories and price.
- A refurbished Sale can include multiple physical units, but each unit is a distinct SaleItem with quantity one and an exact unit reference.
- A weekly InstallmentPlan is associated with the Sale and must identify the selected LAYAWAY handover model. It snapshots the commercial terms accepted by the customer.
- Generate one InstallmentSchedule row per weekly due payment. Record each received amount through the shared FIN-01 ledger; link settled allocations to schedule rows through InstallmentSettlement.
- A single receipt may settle multiple due rows; one due row may be paid by multiple receipts. Do not silently duplicate or spread overpayments; unapplied credit remains unapplied until a policy is approved.
- A missed due date changes the relevant schedule row to OVERDUE only. Late fees, renegotiation, collections and enforcement are out of scope in v1.
- Handover is blocked until the plan's full amount is settled. The command revalidates the canonical financial balance and plan settlement under locks; UI state is not authoritative.
- For a Sale without an instalment plan, use the existing full-settlement and explicit delivery model; do not create a second payment workflow.

### 4.5 Customer complaint and remedy boundary

The complaint-case lifecycle is defined in refurbished-condition-and-complaints.md. This feature must preserve the exact SaleItem/RefurbishedUnit link and sale-time guarantee snapshot so a later complaint can be assessed. A dedicated complaint-management UI/API implementation is not included in this REF-01 scope unless separately scheduled in the backlog.

## 5. Security and audit

- Derive Company and Shop from the authenticated ShopSession; never accept CompanyId or ShopId as authoritative client input.
- Every protected mutation validates fresh employee code/password, active employee status, Company membership and feature-specific permission on the server. Never cache employee authorization or reintroduce EmployeeActionAuthorization.
- Persist the server-resolved employee and timestamp for unit registration, inspection, reservation/release, transfer dispatch/receipt, handover and corrections.
- Use idempotency keys for retryable commands and deterministic row locking for unit, Sale, plan, reservation and payment operations.
- Keep append-only inspection, transfer, return, handover and guarantee evidence. A failed operation must not append an audit event.
- Do not store card credentials or sensitive payment-card data. CARD approval is external-terminal based in v1.

## 6. Initial acceptance scenarios

1. Register a refurbished Product model and two physical units; each unit receives a distinct Company-unique asset code and independent condition/inspection record.
2. Reject duplicate asset codes and duplicate populated manufacturer/serial pairs across Shops.
3. A unit with FAILED or NOT_TESTED functional status cannot become AVAILABLE or be added to an ordinary sale.
4. A passing Grade B unit can be listed for sale with its grade, disclosed defects and accessories visible.
5. Reserve one exact unit for a Sale; a concurrent second reservation or Sale attempt cannot reserve the same unit.
6. Release an eligible reservation and return that exact unit to AVAILABLE without creating a quantity-stock movement.
7. Record a partial LAYAWAY payment; the unit remains RESERVED and unavailable for handover.
8. Settle weekly instalments using multiple receipts and settle one schedule row across multiple receipts without over-allocation.
9. After full settlement, authorize handover; atomically mark the exact unit SOLD and start the 12-month commercial guarantee on the actual handover date.
10. Reject CREDIT_SALE handover while the legal gate remains closed.
11. A refund alone does not restock the unit; physical return requires exact-unit receipt, quarantine, passing inspection and explicit RESTOCK.
12. Transfer a serialized unit by exact ID and quantity one; it is unavailable in both Shops while in transit.
13. A retry with the same idempotency key returns the canonical result without duplicate reservation, settlement, handover, movement or guarantee.

## 7. Open decisions required before implementation

These are not inferred from legacy behavior and must be resolved in the feature design review:

1. **Unit acquisition workflow:** whether v1 needs acquisition date, acquisition cost, source/seller and evidence fields, and whether units may be registered directly into QUARANTINED pending inspection.
2. **Unit and Product editing:** exact editable fields/statuses after inspection, reservation, sale, transfer or return; define correction vs new inspection behavior.
3. **Unit disposal:** authorized transition from QUARANTINED to DISPOSED, role, reason, evidence and whether a disposal ledger event is required.
4. **Reservation release policy:** which profiles may reserve/release, whether a Sale cancellation automatically releases an unsold serialized unit, and exact rules for releasing a unit when a plan becomes overdue or is abandoned. No automatic expiry is currently approved.
5. **Handover authorization:** exact employee profiles allowed to confirm LAYAWAY handover and whether a customer acknowledgement/signature artifact is required.
6. **Installment plan acceptance:** exact employee permission for plan creation/acceptance, required customer agreement evidence, minimum/maximum weekly instalment count and down-payment rules. Weekly cadence is decided; these detailed limits are not.
7. **Sale lifecycle integration:** how cancelled or refunded refurbished Sales interact with the exact unit, pending/settled refunds, reservation release and physical return. Financial refund and physical return must remain separate.
8. **Warranty term snapshot:** final customer-facing commercial guarantee coverage/exclusions and acknowledgement wording require owner/legal review before publication. The 12-month duration and statutory-rights guardrail remain decided.
9. **Search and list UX:** final operational filters, columns, pagination and category-specific checklist presentation.
10. **Print/report outputs:** refurbished labels, sale receipts and guarantee documents are owned by REP-01/REP-02, not implemented as a parallel REF-01 report engine.

## 8. Explicit non-goals

- Importing legacy Refurb.qty as serialized physical units without validated identities.
- Negative quantity or aggregate ShopInventory for serialized units.
- Supplier procurement, purchase orders, supplier receipts or supplier tracking.
- Enabling CREDIT_SALE or implementing credit/affordability assessment before legal approval.
- Interest, APR, late fees, collections, renegotiation or repossession.
- A parallel Sale, payment, refund, reservation or inventory movement subsystem.
- Automatic stock return on financial refund.
- Customer complaint workflow implementation (specified separately).
- Production VAT calculation or tax-rate assumptions while the Company VAT flag remains disabled pending accountant confirmation.
