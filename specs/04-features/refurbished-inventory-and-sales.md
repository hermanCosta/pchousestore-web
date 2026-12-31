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

| Type       | Source                                                                                   | Observed behavior / evidence                                                                                                                                                                          |
| ---------- | ---------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Model      | `models/Refurb.java`                                                                     | One Refurb row stores category, brand, model, price, quantity, optional manufacturer serial, notes, screen, processor, RAM, storage, GPU, battery health and six custom fields. It is Company-scoped. |
| Model      | `models/RefurbSale.java`                                                                 | Links a Sale to a Refurb row with quantity and total. The line does not identify an individual physical unit.                                                                                         |
| DAO        | `dao/RefurbDAO.java`                                                                     | CRUD, category filtering and text search; list queries are Company-scoped.                                                                                                                            |
| Controller | `controllers/RefurbController.java`                                                      | Orchestrates Refurb CRUD and searches.                                                                                                                                                                |
| View       | `views/RefurbView.java` and category-specific Refurb views                               | Maintains category-oriented inventory screens and editable quantity/price/specification fields.                                                                                                       |
| View       | `views/NewRefurbSaleView.java`                                                           | Selects Refurb catalogue records, adds quantities to a Sale, resolves customer and captures an initial deposit amount.                                                                                |
| Views      | `CreatedRefurbSaleView.java`, `PickedRefurbSaleView.java`, `RefundedRefurbSaleView.java` | Legacy status-specific sale views.                                                                                                                                                                    |
| Report     | `RefurbSaleReceiptReport.jrxml`, `RefurbSaleOrderReport.jrxml`                           | Legacy refurbished-sale receipt/order print templates; replacement belongs to REP-01.                                                                                                                 |

The legacy `qty` field and RefurbSale quantity allow one catalogue record to represent multiple devices. The target intentionally does not preserve this ambiguity: every physical refurbished device has its own serialized-unit record. Do not import legacy quantity as a set of physical units without a separately approved data-validation and identity-mapping process. Legacy payment/deposit persistence and lifecycle statuses are not authoritative for the target.

## 3. Approved domain rules

| ID        | Rule                                                                                                                                                                                                                                                                                                                                                                                                                                                                                  | Status / source                                                                          |
| --------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- |
| REF-BR-01 | A refurbished model/SKU is a Company-shared Product configured for `SERIALIZED_UNIT` tracking and linked to a configurable ProductCategory.                                                                                                                                                                                                                                                                                                                                           | DECIDED — stock-and-refurbishment.md                                                     |
| REF-BR-02 | Each physical device has exactly one RefurbishedUnit. It has a system-generated, Company-unique internal asset code using the `refurb-` prefix; manufacturer serial is captured when present and is optional only when no manufacturer serial exists. A populated normalized manufacturer + serial pair is Company-unique.                                                                                                                                                            | DECIDED — Product Owner decisions v15                                                    |
| REF-BR-03 | Serialized units are not represented by ShopInventory quantity counters. Their stock is the exact set of RefurbishedUnit records and their current Shop/status. They cannot have negative quantity or be fabricated to satisfy a sale.                                                                                                                                                                                                                                                | DECIDED — stock-and-refurbishment.md                                                     |
| REF-BR-04 | Initial unit statuses are AVAILABLE, RESERVED, IN_TRANSIT, SOLD, QUARANTINED and DISPOSED. A unit has one active status and one current Shop, except that an in-transit unit is unavailable at both Shops while its transfer is open.                                                                                                                                                                                                                                                 | DECIDED — stock-and-refurbishment.md                                                     |
| REF-BR-05 | A newly registered unit enters AVAILABLE with its A/B/C cosmetic grade selected during registration. Registration represents a device already assessed as fit for ordinary sale; it is not an intake/quarantine workflow. Cosmetic grade is independent from functional-test status. If a later inspection or complaint identifies a functional failure, the unit transitions to QUARANTINED or an authorized repair path and cannot be sold until it passes a subsequent inspection. | DECIDED — Product Owner confirmation 2026-12-22; refurbished-condition-and-complaints.md |
| REF-BR-06 | Category-specific technical specifications use ProductAttributeDefinition and typed RefurbishedUnitAttributeValue records; do not add a new SQL column for each category attribute.                                                                                                                                                                                                                                                                                                   | DECIDED — domain-model.md                                                                |
| REF-BR-07 | A serialized SaleItem has quantity exactly one and references the exact RefurbishedUnit. A unit cannot be reserved or sold twice. Sale description, grade, known defects, included accessories and price are snapshotted at sale time.                                                                                                                                                                                                                                                | DECIDED — domain-model.md / stock-and-refurbishment.md                                   |
| REF-BR-08 | Refurbished-unit reservation is explicit, employee-authorized and uses the shared InventoryReservation aggregate. It sets the exact unit to RESERVED; release returns it to AVAILABLE; neither action changes quantity-tracked ShopInventory.                                                                                                                                                                                                                                         | DECIDED — stock-and-refurbishment.md                                                     |
| REF-BR-09 | Payment is recorded only through FIN-01 PaymentTransaction/PaymentAllocation using CASH/CARD. Partial receipts do not mark the unit SOLD or permit handover.                                                                                                                                                                                                                                                                                                                          | DECIDED — financial-model.md                                                             |
| REF-BR-10 | Weekly instalment plans are allowed only for Sales containing one or more serialized refurbished units. The plan snapshots the cash price, down payment, financed amount, weekly schedule, due dates, amounts, handover model and customer-agreed terms. InstallmentSettlement bridges schedule rows to settled PaymentTransactions and supports many-to-many receipt allocation.                                                                                                     | DECIDED — financial-model.md                                                             |
| REF-BR-11 | `LAYAWAY` is the only enabled handover model in v1. The exact unit remains RESERVED until the full plan is settled; handover then consumes the unit and records the actual handover date.                                                                                                                                                                                                                                                                                             | DECIDED — financial-model.md                                                             |
| REF-BR-12 | `CREDIT_SALE` (handover before full payment) is disabled until Irish legal/regulatory advice and a new explicit product-owner approval. No early handover, credit assessment or credit enforcement is part of v1.                                                                                                                                                                                                                                                                     | BLOCKED — financial-model.md / DATA-08                                                   |
| REF-BR-13 | Every sold refurbished unit receives a 12-month commercial guarantee from actual documented customer handover. The guarantee is additional to statutory consumer rights and snapshots the unit, SaleItem, dates and terms presented.                                                                                                                                                                                                                                                  | DURATION DECIDED; customer-facing coverage/exclusions require owner/legal review         |
| REF-BR-14 | A financial refund does not automatically return a physical unit to stock. The exact original unit must be physically received through the separate StockReturn flow, quarantined, inspected and explicitly restocked after a passing inspection.                                                                                                                                                                                                                                     | DECIDED — stock-and-refurbishment.md                                                     |
| REF-BR-15 | Serialized units transferred between Shops move by exact unit ID and quantity one. The unit is unavailable at both Shops while IN_TRANSIT.                                                                                                                                                                                                                                                                                                                                            | DECIDED — stock-and-refurbishment.md                                                     |
| REF-BR-16 | Each refurbished-unit registration creates exactly one physical `RefurbishedUnit`. The new registration UI does not expose a quantity field; registering multiple devices requires separate individual registrations, each with its own asset code and unit-specific data.                                                                                                                                                                                                            | DECIDED — Product Owner confirmation 2026-12-22                                          |

## 4. Functional scope

### 4.1 Refurbished Product catalogue

- Maintain a Company-shared Product model/SKU with category, brand, model and default commercial description/price.
- Use configurable hierarchical ProductCategory records; examples include PC, Notebook, Console, TV and Monitor.
- Configure the Product as serialized-unit tracked. Do not create ShopInventory rows for it.
- Keep model-level catalogue information separate from physical-unit condition, inspection, serial, asset code and images.
- Search and filter by category, brand, model and supported technical attributes.

#### PC-specific registration fields (preserve legacy form)

For the PC category (`COMPUTER`), the Product Owner confirmed on 2026-12-22 that the new registration must preserve the legacy business fields and their required/optional behavior, except for `Qty`: the new model registers exactly one physical unit at a time and therefore has no quantity input:

| Legacy field   | Required | Default / behavior               |
| -------------- | -------- | -------------------------------- |
| Brand          | Yes      | Required text                    |
| Model          | Yes      | Required text                    |
| Price (€)      | Yes      | Required sale price              |
| S/N            | No       | Optional manufacturer serial     |
| Notes          | No       | Optional free text               |
| Screen         | No       | Optional technical specification |
| Processor      | No       | Optional technical specification |
| RAM            | No       | Optional technical specification |
| Storage        | No       | Optional technical specification |
| GPU            | No       | Optional technical specification |
| Battery Health | No       | Optional technical specification |

The category is implicitly `COMPUTER` in this form and is not an additional user-entered field. Preserve the legacy distinction exactly: only Brand, Model and Price are mandatory; all other listed fields are optional. `Qty` is intentionally omitted because one registration represents one physical device. To register multiple devices, repeat the registration separately for each unit. Do not make optional technical fields mandatory through generic ProductAttributeDefinition validation.

#### Other legacy refurbished categories

The Product Owner confirmed on 2026-12-22 that the new registration must preserve the legacy forms for Console, Monitor, Television and Custom, including their required/optional behavior, except that the legacy quantity input is not carried into the new serialized-unit workflow.

| Field         | Console       | Monitor       | Television    | Custom                 |
| ------------- | ------------- | ------------- | ------------- | ---------------------- |
| Category      | Implicit      | Implicit      | Implicit      | Required, user-entered |
| Brand         | Required      | Required      | Required      | Required               |
| Model         | Required      | Required      | Required      | Required               |
| Price (€)     | Required      | Required      | Required      | Required               |
| S/N           | Optional      | Optional      | Optional      | Optional               |
| Notes         | Optional      | Optional      | Optional      | Optional               |
| Screen        | Not present   | Optional      | Optional      | Not present            |
| Custom fields | Up to 6 pairs | Up to 6 pairs | Up to 6 pairs | Up to 6 pairs          |

Each custom field consists of a user-defined label/name and a value. All six pairs are optional; however, if either side of a pair is supplied, both its name and value must be supplied. The legacy UI reveals the fields progressively and supports up to six pairs. Preserve this behavior without requiring any custom pair to be populated. For Console, Monitor and Television, the category is determined by the selected category-specific form; for Custom, the user must enter the category.

No fixed technical fields beyond those shown above are present in these legacy forms. Do not invent console, monitor or television specifications. The custom pairs are category-specific descriptive attributes and should remain distinguishable as name/value pairs in the new model.

#### Commercial guarantee terms and customer-facing wording

Every sold refurbished unit has a 12-month commercial guarantee starting on the actual documented customer handover date. The guarantee record must identify the exact RefurbishedUnit and SaleItem and preserve the start date, calculated end date, cosmetic grade and condition disclosures applicable at sale, and the version or snapshot of the terms presented to the customer at handover.

The commercial guarantee is additional to, and does not limit or replace, any mandatory statutory consumer rights applicable in Ireland. The application must not publish or present definitive coverage promises, exclusions, claim procedures or limitations until the customer-facing wording has been reviewed and approved by the Product Owner and qualified Irish legal counsel. The final approved wording must be versioned and snapshotted against the guarantee issued at handover; later wording changes must not rewrite an existing customer's guarantee terms.

#### Search and operational inventory UX

The refurbished-unit inventory list must expose these primary columns: Asset Code, Category, Brand / Model, Manufacturer Serial Number, Grade (A/B/C), Status, Current Shop, Acquisition Cost and Sale Price.

The list must support filters for Asset Code or manufacturer serial, category, brand, model, grade, status, current Shop and acquisition-date range. Text search must cover asset code, manufacturer serial, brand and model. Search, filtering, sorting and pagination must execute server-side; do not load the full Company inventory into the browser. Supported sort keys are registration date, asset code and price, with deterministic tie-breakers for stable pagination.

SOLD and DISPOSED units remain searchable and accessible for historical consultation. Unit details must provide access to the relevant append-only lifecycle history, including inspections, transfers, reservations/releases, Sale/SaleItem and handover, physical returns and disposition evidence where applicable. Shop-scoped operational results must respect the authenticated ShopSession; Company-wide historical visibility must follow the applicable authorization and feature rules.

#### Customer handover evidence

A handover command must be confirmed by an active employee (EMPLOYEE, MANAGER or ADMIN) using a fresh direct employee credential challenge. The system must record the actual handover date and time, the responsible employee and the name of the person receiving the device. The employee must explicitly confirm in the system that physical delivery took place.

A customer signature or signed-document attachment/reference is optional in v1 and must not be a prerequisite for completing handover. The 12-month commercial guarantee starts on the recorded actual handover date, not on the Sale creation, payment or plan-acceptance date. Handover evidence is append-only; corrections require an audited administrative correction and must not silently change the guarantee start date or historical SaleItem evidence.

#### Installment plan acceptance

Any active employee profile (EMPLOYEE, MANAGER or ADMIN) may create and accept a weekly LAYAWAY plan using a fresh direct employee credential challenge. The customer must explicitly agree to the plan; the responsible employee records the customer's acceptance together with the acceptance timestamp and the employee identity.

At acceptance, persist an immutable snapshot of the agreed commercial terms, including the cash price, down payment, financed balance, number of weekly instalments, each scheduled amount and due date, and the applicable handover terms. The down payment may be zero or greater, subject to the total and allocation validations defined by FIN-01. The plan must contain at least one weekly instalment; v1 has no fixed maximum number of instalments. The weekly cadence remains mandatory. No interest, fees or late penalties may be added.

An accepted plan cannot be edited in place. Any change to accepted terms requires a separately designed and approved renegotiation workflow; until then, the accepted schedule and terms remain immutable. Payment receipts and settlements continue to be recorded through FIN-01.

#### Transfer cancellation

Any active employee profile (EMPLOYEE, MANAGER or ADMIN) authenticated in the origin Shop may cancel an open serialized-unit transfer before the destination Shop confirms receipt. Cancellation requires a reason and a fresh direct employee credential challenge. On successful cancellation, the unit returns to AVAILABLE at the origin Shop, subject to the normal availability validations.

The cancellation record must retain the original transfer identity and record the cancelling employee, timestamp and reason as append-only evidence. A transfer cannot be cancelled after receipt has been confirmed. If a received unit must return to the origin Shop, a new transfer must be initiated from its current Shop; the completed transfer history must not be reversed or deleted.

#### Serialized-unit Shop transfer permissions and receipt

Any active employee profile (EMPLOYEE, MANAGER or ADMIN) may initiate a transfer from the current Shop and confirm receipt at the destination Shop. Both dispatch and receipt require a fresh direct employee credential challenge. The command must derive the acting employee and Shop from the authenticated ShopSession; the receiving employee must be authenticated in the destination Shop context.

A transfer identifies exactly one RefurbishedUnit by its immutable `asset_code` / unit identity. On dispatch, the unit transitions to IN_TRANSIT and is unavailable to both the origin and destination Shops until receipt or an approved cancellation is completed. The transfer record must preserve origin Shop, destination Shop, dispatching employee and timestamp, and receiving employee and timestamp.

At receipt, the destination employee must verify the physical unit against the transfer identity, including the `asset_code`, and record the received condition. A unit-identity mismatch blocks receipt completion and must be recorded as a transfer discrepancy for resolution. Any damage or condition discrepancy must be recorded before receipt is completed; if the unit is no longer fit for ordinary sale, receipt places it in QUARANTINED at the destination Shop rather than AVAILABLE. Only a correctly identified unit with no blocking condition discrepancy and all applicable availability validations may become AVAILABLE at the destination Shop.

Transfer and receipt evidence is append-only. A completed transfer cannot be silently rewritten; any correction or discrepancy resolution must be an audited event. This workflow remains owned by STOCK-05 and must use the shared serialized-unit movement lifecycle, not a separate REF-01 transfer ledger.

#### Reservation release

Any active employee profile (EMPLOYEE, MANAGER or ADMIN) may release a unit reservation using a fresh direct employee credential challenge. The command requires a reason and must verify that the exact unit is still RESERVED for the specified Sale/reservation. A successful release returns that unit to AVAILABLE and appends an audit/history record with the responsible employee, timestamp and reason.

A reservation associated with a Sale with settled payments cannot be released through the ordinary cancellation/release path while those payments remain unresolved. The cancellation/refund workflow must first be supported by FIN-01; a financial refund and the physical reservation release remain distinct operations. An overdue LAYAWAY schedule alone does not automatically release the reservation.

#### Disposal

Any active employee profile (EMPLOYEE, MANAGER or ADMIN) may dispose of a unit. Disposal is allowed only while the unit is QUARANTINED. A disposal command must require a reason and record the responsible employee and timestamp; supporting photos or documents may be attached as optional evidence. DISPOSED is a terminal status: a disposed unit cannot return to stock, be sold or be transferred. A SOLD unit cannot be disposed of directly; where it is physically returned, it must follow the separate StockReturn workflow before any subsequent disposition.

#### Cost and sale price display

Show only the current acquisition cost and current sale price as separate monetary values in the unit registration and consultation experience. Do not calculate or display estimated margin, margin percentage, projected profit or a separate margin history. Keep the independently defined acquisition-cost and sale-price audit histories; this simplification removes only derived margin calculations and presentation.

#### Acquisition cost visibilityThe acquisition cost is internal Company inventory information and is visible to all active employee profiles (EMPLOYEE, MANAGER and ADMIN) within their authorized Company/Shop scope. The value may be shown in authorized inventory lists and unit details. It must not be exposed in customer-facing documents, receipts, quotes, SaleItem descriptions or guarantee documents. Access remains subject to authenticated employee authorization and ShopSession/Company scope; this visibility rule does not authorize public access or disclosure outside the Company.#### Acquisition cost correction and historyThe acquisition cost is required at unit registration and is distinct from the unit's sale price. Authorized active employee profiles may correct the acquisition cost after registration, including when the unit is no longer AVAILABLE, provided every correction requires a reason and is recorded as immutable audit evidence. Each entry must preserve the previous value, new value, responsible employee and server timestamp. The initial acquisition cost must also be retained as the first recorded value with the registering employee and registration timestamp.

Maintain an append-only acquisition-cost history for each RefurbishedUnit. Ordinary application operations must not edit or delete historical entries. Exceptional administrative corrections must be recorded as additional audited entries and preserve the original evidence. The complete history remains available for authorized historical consultation after the unit becomes SOLD or DISPOSED.

Acquisition-cost corrections are internal inventory/provenance information only. They must not rewrite SaleItem snapshots, alter the sale price or transaction discount, or create/update financial transactions, supplier payments or other FIN-01 records.

#### Sale price management

The sale price and acquisition cost are mandatory for each physical refurbished unit at registration and are stored as separate values. Acquisition cost is provenance/cost information and does not automatically create a financial transaction or payment record. While the unit is AVAILABLE, any active employee profile (EMPLOYEE, MANAGER or ADMIN) may update its sale price; each change must record the previous value, new value, responsible employee, timestamp and reason in the audit history.

Once the unit is RESERVED, its sale price cannot be edited directly. When the unit is added to a Sale, the applicable price and commercial disclosures are snapshotted on the SaleItem. Subsequent changes to the unit's catalogue/current price must not rewrite that SaleItem snapshot. Any discount applied to the transaction must use the existing SALES discount mechanism and must not silently mutate the unit's registered sale price. Existing SALES authorization and validation rules continue to apply.

#### Sale price history and audit

Maintain an immutable, append-only price history for each RefurbishedUnit. The history must include the initial sale price recorded at registration and every subsequent change to the unit's current sale price. Each price-change entry records the previous price, new price, responsible employee, server timestamp and mandatory reason. The initial registration price is recorded as the first price-history entry and must identify the registering employee and registration timestamp.

Price-history entries cannot be edited or deleted through ordinary application operations. Administrative corrections, where exceptionally required, must be represented by a separate audited correction that preserves the original entry and records the employee, timestamp, reason and corrected values. The complete history remains available for authorized historical consultation after the unit becomes SOLD or DISPOSED.

Keep the unit's current sale-price history distinct from transaction pricing. At Sale creation, preserve the effective unit price on the exact SaleItem snapshot. Any discount or other transaction-level price adjustment is recorded through the existing SALES discount/adjustment mechanism and remains associated with the relevant Sale/SaleItem; it must not rewrite the unit's registered price history. The SaleItem and its transaction discount evidence remain immutable historical records, even if the unit's current sale price changes later.

#### Included and missing accessories

Each physical unit must support an individually recorded accessory list. The list may include common predefined items (for example, charger, cable, controller, stand, keyboard and mouse) and employee-entered custom items. Each item is explicitly marked as INCLUDED or MISSING; do not infer inclusion from the product category or model.

Accessory condition/presence must be recorded as part of the relevant inspection or unit condition record. At Sale creation, the included and missing accessory list is snapshotted with the SaleItem and disclosed to the customer. Later changes to the unit's accessory list must not rewrite the sale-time snapshot or any historical handover/complaint evidence.

#### Cosmetic condition grades

Use the following customer-facing cosmetic grade definitions consistently across registration, inspection, inventory listing and SaleItem snapshots:

| Grade | Definition                                                                                             |
| ----- | ------------------------------------------------------------------------------------------------------ |
| A     | Excellent cosmetic condition, with only minimal signs of use.                                          |
| B     | Good cosmetic condition, with visible signs of use that do not impair functionality.                   |
| C     | Fair cosmetic condition, with pronounced wear, scratches or visible marks, while remaining functional. |

Cosmetic grade is independent of functional-test status. A/B/C must never be used to conceal, replace or override a functional defect. Known defects and missing accessories must be disclosed separately and preserved in the sale-time snapshot. A unit that is not functionally fit for ordinary sale cannot be made saleable by assigning a cosmetic grade.

### 4.2 Physical unit registration and inspection

#### Deletion and record retention

Physical deletion of a registered RefurbishedUnit is not permitted. A unit record must remain in the system throughout and after its lifecycle so that asset identity, inspections, reservations, transfers, SaleItems, guarantees, returns and disposition evidence remain referentially intact.

- AVAILABLE units cannot be deleted; when no longer fit for sale they must follow the quarantine and disposal lifecycle.
- RESERVED units cannot be deleted; the reservation must be released through the approved reservation-release workflow where eligible.
- IN_TRANSIT units cannot be deleted; the transfer must be completed or cancelled through the STOCK transfer workflow.
- SOLD units cannot be deleted; preserve the SaleItem, handover, guarantee and related financial/return history.
- QUARANTINED units cannot be deleted; they may be repaired/re-inspected or disposed of through the approved workflow.
- DISPOSED units remain as historical records and cannot be reactivated or deleted.

This rule prohibits application-level hard deletion of the unit and its lifecycle evidence. Any future data-retention or privacy-driven anonymization/purge requirement must be handled under an explicitly approved Company-wide retention policy and must preserve required accounting, consumer, audit and referential obligations; it is not part of REF-01.

#### Editing and correction policy

Editing permissions depend on the unit's lifecycle status:

| Unit status | Editing policy                                                                                                                                             |
| ----------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------- |
| AVAILABLE   | Cadastral and technical data may be edited; every change is audited.                                                                                       |
| RESERVED    | Corrections are allowed only with a recorded reason. Existing SaleItem or other historical snapshots must not change.                                      |
| IN_TRANSIT  | Operational edits are blocked until the transfer is completed or cancelled.                                                                                |
| SOLD        | Commercial and identity fields are locked. Administrative corrections may be made only when audited and must not rewrite historical transaction snapshots. |
| QUARANTINED | Technical and condition-related data may be updated, while inspection history remains append-only.                                                         |
| DISPOSED    | All ordinary edits are blocked. Only audited administrative corrections are permitted.                                                                     |

For every correction, persist the responsible employee, timestamp, reason, previous value and new value. Changes to `asset_code` or manufacturer serial must never occur silently and must preserve uniqueness constraints and audit evidence. SaleItem snapshots, guarantee records/terms, transfer records and inspection records are immutable historical evidence and must not be rewritten by later catalogue or unit edits.

#### Internal asset code

The system automatically generates each unit's `asset_code` using the lowercase prefix `refurb-` followed by a zero-padded sequential numeric identifier (for example, `refurb-000001`). The code is unique across the entire Company, not per Shop, and is never reused, including after a unit is DISPOSED. Employees do not enter the code during registration. The generated code is immutable during ordinary operations; any exceptional correction must be explicitly authorized, audited with the previous and new values and reason, and must preserve Company-wide uniqueness. Code allocation must be concurrency-safe.

#### Acquisition details

Each physical-unit registration must capture the following acquisition details:

| Field                | Required | Meaning                                                                 |
| -------------------- | -------- | ----------------------------------------------------------------------- |
| Acquisition date     | Yes      | Date the Shop acquired the physical device                              |
| Acquisition cost (€) | Yes      | Cost paid to acquire this device, stored separately from its sale price |
| Source / Seller      | No       | Supplier, person or other source from which the device was acquired     |
| Evidence / Reference | No       | Invoice, receipt, document number or other supporting reference         |
| Notes                | No       | Additional acquisition context                                          |

Acquisition cost is inventory provenance/cost information and must not automatically create a financial transaction or payment record. Any supplier-payment or procurement workflow belongs to a separately approved purchasing/financial scope. Acquisition details must remain associated with the individual RefurbishedUnit and be auditable when corrected.

- Register exactly one physical device per operation with its asset code, optional manufacturer serial, brand/model reference, current Shop, required A/B/C cosmetic grade, notes and applicable technical attributes. There is no quantity field; multiple devices require separate registrations. Registration asserts that the unit is already fit for ordinary sale and creates it in AVAILABLE; no separate initial quarantine/inspection gate is required.
- Record the required acquisition date and acquisition cost, plus optional source/seller, supporting evidence/reference and notes. Do not assume supplier procurement is in scope.
- Record immutable inspection history with Shop, employee, timestamp, grade A/B/C, functional-test status, category checklist, cosmetic defects, missing accessories and notes.
- Use a configurable functional checklist appropriate to the unit category. Each checklist item records one of three results: `PASS`, `FAIL` or `NOT_TESTED`, with optional item-level notes. The checklist definition and required-item configuration used for an inspection must be snapshotted with that inspection so later checklist changes do not rewrite historical evidence.
- Category checklists must not impose one universal set of tests on all equipment. For example, PC checklists may include startup, display, keyboard/touchpad, ports, Wi-Fi, audio, battery and storage; other categories use their own relevant tests. For Custom-category units, the employee may define the applicable test items for that inspection.
- Every inspection must identify which checklist items are mandatory for that unit/category. A unit with any mandatory item marked `FAIL` or `NOT_TESTED` cannot be AVAILABLE or sold. It must remain or transition to QUARANTINED (or an explicitly authorized repair path) until a subsequent inspection records passing results for all mandatory items.
- Attach private images using the approved PostgreSQL BYTEA image-storage policy and upload limits.
- Support multiple photos per physical unit. Photos may be uploaded during initial registration or added later. Each image record must retain the uploading employee, timestamp and the unit it depicts.
- Enforce a maximum of 10 stored photos per physical unit and a maximum upload size of 5 MB per image. Accept JPEG, PNG and WebP only; validate actual file content/type rather than trusting the supplied filename or MIME header.
- Reject invalid, unsupported or oversized files. Process accepted images server-side with safe decoding, resizing and compression before storage, while preserving the original upload as required for the immutable evidence policy. Define the processed representation and original retention behavior consistently with the approved BYTEA storage and retention policy.
- Allow photos to document overall condition, cosmetic defects, manufacturer serial/asset identification and included accessories. A photo's purpose/category may be recorded as metadata; do not assume that every purpose is mandatory.
- Unit photos are private Company data and may be accessed only by authenticated employees authorized for the relevant Company/Shop scope. Do not expose direct public file URLs.
- Photo deletion, replacement or correction must be an audited action; never silently overwrite an existing image. Preserve the original image and its audit metadata when a correction or replacement is made.
- Images referenced by a Sale, handover, guarantee or complaint evidence must remain preserved for the applicable record-retention period even if the unit's current photo set is later changed. Historical references must continue to resolve to the original image version.
- A failed or incomplete subsequent inspection cannot leave a unit AVAILABLE. A later passing re-inspection appends a new inspection; it does not overwrite prior evidence. Initial registration is not treated as a failed/incomplete inspection and remains AVAILABLE based on the registration assertion that the device is fit for ordinary sale; the checklist gate applies when an inspection is performed.
- A unit cannot be edited or deleted in a way that changes historical SaleItem, transfer, return or warranty identity. Corrections must preserve audit history.

### 4.3 Serialized-unit stock lifecycle

- Reserve and release the exact RefurbishedUnit through STOCK-owned operations and shared reservation persistence.
- Validate the unit's current Shop, status, passing inspection, no active reservation and no prior sale/transfer conflict under database concurrency controls.
- On successful LAYAWAY full settlement and authorized customer handover, atomically mark the exact unit SOLD, close its active reservation, record the handover event and create the 12-month commercial guarantee record.
- A failed/rolled-back command must leave no partial status, reservation, movement, event or financial effect.
- Transfers and physical returns follow the separate STOCK lifecycle. No quantity aggregate is manually incremented or decremented for serialized units.

### 4.4 Refurbished Sale and weekly instalments

#### Sale cancellation before handover

A Sale containing refurbished units may be cancelled before customer handover by any active employee profile (EMPLOYEE, MANAGER or ADMIN), using a fresh direct employee credential challenge. Cancellation requires a reason and must be performed through the existing SALES cancellation command; it must not create a separate REF-01 cancellation ledger.

Cancellation is allowed through this path only when the Sale has no settled payments. If any payment has been settled, cancellation remains blocked until the FIN-01 refund/cancellation workflow is available and its required refund operations have been completed. Pending or failed payment attempts do not count as settled receipts; the canonical FIN-01 state must be checked by the server.

The cancellation command must atomically cancel the Sale and release all active reservations associated with its refurbished SaleItems. Each affected unit returns to AVAILABLE only if it remains at the expected Shop and passes the normal saleability/availability validations. If a unit is no longer fit for ordinary sale, it must instead remain or transition to QUARANTINED; cancellation must not force it into AVAILABLE. Any failure must roll back the Sale cancellation and reservation/unit changes together.

The system must append cancellation evidence including the Sale, affected units and reservations, reason, cancelling employee and timestamp. A cancelled Sale and its SaleItems remain available for historical consultation and must never be physically deleted. This rule does not permit cancellation of a Sale after handover; any post-handover remedy follows the separate complaint, refund and physical-return workflows.

#### Multiple refurbished units in one Sale

A single Sale may contain multiple refurbished physical units. Each unit must be added as a separate SaleItem with quantity exactly one and an exact RefurbishedUnit reference. Each SaleItem independently snapshots its unit identity, sale price, cosmetic grade, known defects, included and missing accessories, and other required sale-time disclosures.

The Sale and its financial balance remain consolidated under the existing SALES and FIN-01 aggregates; do not create separate payment ledgers or require one payment per unit. Handover follows the existing SALES delivery model and may be confirmed for the whole eligible Sale or for individual units where the shared SALES workflow supports partial delivery. In either case, each unit's handover and guarantee start must be recorded against that exact unit and SaleItem. A unit must not be marked SOLD or handed over merely because another unit in the same Sale has been delivered.

- Create a Sale using the existing Sale/SaleItem aggregate and customer association. A SaleItem for a refurbished device references exactly one RefurbishedUnit and snapshots the sale-time description, grade, disclosed defects, accessories and price.
- A refurbished Sale can include multiple physical units, but each unit is a distinct SaleItem with quantity one and an exact unit reference.
- A weekly InstallmentPlan is associated with the Sale and must identify the selected LAYAWAY handover model. It snapshots the commercial terms accepted by the customer.
- Generate one InstallmentSchedule row per weekly due payment. Record each received amount through the shared FIN-01 ledger; link settled allocations to schedule rows through InstallmentSettlement.
- A single receipt may settle multiple due rows; one due row may be paid by multiple receipts. Do not silently duplicate or spread overpayments; unapplied credit remains unapplied until a policy is approved.
- A missed due date changes the relevant schedule row to OVERDUE only. Late fees, renegotiation, collections and enforcement are out of scope in v1.
- Handover is blocked until the plan's full amount is settled. The command revalidates the canonical financial balance and plan settlement under locks; UI state is not authoritative.
- For a Sale without an instalment plan, use the existing full-settlement and explicit delivery model; do not create a second payment workflow.

#### Return timing and eligibility

REF-01 does not impose an independent fixed time limit for requesting or receiving a physical return. Preserve the Sale date, actual handover date, customer-reported return/complaint date and physical-receipt timestamp as separate facts. Do not automatically reject or block a return solely because a locally configured number of days has elapsed.

Return eligibility, statutory consumer rights and any applicable commercial-policy time limits for Ireland must follow an explicitly approved policy informed by qualified Irish legal advice. The 12-month commercial guarantee remains a separate commitment and must not be treated as a replacement or restriction of statutory consumer rights. Until the relevant policy is approved, the application must not invent or enforce a legal return deadline.

#### Partial physical returns within a Sale

A Sale containing multiple refurbished units supports partial physical returns. Each return must reference one exact original SaleItem and its linked RefurbishedUnit; returning one unit does not return, cancel or change the sold/handed-over state of other SaleItems in the same Sale.

Each returned unit follows the physical-return workflow independently: exact-unit receipt, immediate QUARANTINED status, recorded reason and observed condition, subsequent passing inspection and explicit RESTOCK before it can become AVAILABLE. The Sale and its remaining SaleItems retain their own historical and lifecycle state.

Any financial refund associated with a partial return must be calculated and recorded only for the returned SaleItem/eligible amount through FIN-01. Do not automatically refund the whole Sale, prorate unrelated items or infer a refund from physical receipt. FIN-01 remains authoritative for tender allocation, refund limits and settlement history.

#### Physical return of a refurbished unit

Any active employee profile (EMPLOYEE, MANAGER or ADMIN) may register the physical receipt of a returned refurbished unit, using a fresh direct employee credential challenge. The return must identify the exact original Sale and SaleItem and the exact RefurbishedUnit; a return cannot be recorded against an aggregate quantity or a different unit.
At physical receipt, the unit immediately enters QUARANTINED and is unavailable for sale or reservation. The return record must require the receiving employee, timestamp, customer-stated return reason and observed physical condition. Photos and supporting documents are optional evidence. The return and its links to the original SaleItem/unit are append-only.
A returned unit may become AVAILABLE only after a subsequent passing inspection and an explicit RESTOCK disposition/command. Inspection approval alone does not automatically restock it. If the unit fails inspection or remains unsuitable for sale, it stays QUARANTINED and may follow repair, further inspection or the approved disposal workflow. A financial refund is separate and must be recorded through FIN-01; physical receipt or RESTOCK must not automatically create or imply a refund, and a refund must not automatically restock the unit.

### 4.5 Customer complaint and remedy boundary

The complaint-case lifecycle is defined in refurbished-condition-and-complaints.md. This feature must preserve the exact SaleItem/RefurbishedUnit link and sale-time guarantee snapshot so a later complaint can be assessed. A dedicated complaint-management UI/API implementation is not included in this REF-01 scope unless separately scheduled in the backlog.

### 4.6 Feature permission matrix

The following operations are available to all three active employee profiles: EMPLOYEE, MANAGER and ADMIN.

| Operation                                                                            | EMPLOYEE | MANAGER | ADMIN |
| ------------------------------------------------------------------------------------ | :------: | :-----: | :---: |
| Register a physical refurbished unit                                                 |   Yes    |   Yes   |  Yes  |
| Edit permitted unit data and submit audited corrections                              |   Yes    |   Yes   |  Yes  |
| Perform and record inspections / re-inspections                                      |   Yes    |   Yes   |  Yes  |
| Set or update cosmetic grade A/B/C where lifecycle rules permit                      |   Yes    |   Yes   |  Yes  |
| Place a unit in QUARANTINED status when required by inspection or complaint findings |   Yes    |   Yes   |  Yes  |
| Dispose of an eligible QUARANTINED unit                                              |   Yes    |   Yes   |  Yes  |

All operations remain subject to the lifecycle, immutability, validation and audit requirements in this SPEC. Permission for these operations does not grant authority to bypass separate FIN-01 refund permissions, Sale cancellation restrictions, ShopSession scope or other feature-specific authorization rules. Every protected mutation requires a fresh direct employee credential challenge.

## 5. Security and audit

- Derive Company and Shop from the authenticated ShopSession; never accept CompanyId or ShopId as authoritative client input.
- Every protected mutation validates fresh employee code/password, active employee status, Company membership and feature-specific permission on the server. Never cache employee authorization or reintroduce EmployeeActionAuthorization.
- Persist the server-resolved employee and timestamp for unit registration, inspection, reservation/release, transfer dispatch/receipt, handover and corrections.
- Use idempotency keys for retryable commands and deterministic row locking for unit, Sale, plan, reservation and payment operations.
- Keep append-only inspection, transfer, return, handover and guarantee evidence. A failed operation must not append an audit event.
- Do not store card credentials or sensitive payment-card data. CARD approval is external-terminal based in v1.

## 6. Initial acceptance scenarios

1. Register two physical refurbished units through separate individual registrations; each unit receives a distinct Company-unique asset code and independent condition/inspection record. The registration UI does not accept a quantity greater than one.
2. Reject duplicate asset codes and duplicate populated manufacturer/serial pairs across Shops.
3. A unit with FAILED or NOT_TESTED functional status cannot become AVAILABLE or be added to an ordinary sale.
4. A passing Grade B unit can be listed for sale with its grade, disclosed defects and accessories visible.
5. Reserve one exact unit for a Sale; a concurrent second reservation or Sale attempt cannot reserve the same unit.
6. Release an eligible reservation and return that exact unit to AVAILABLE without creating a quantity-stock movement.
7. Record a partial LAYAWAY payment; the unit remains RESERVED and unavailable for handover.
8. Settle weekly instalments using multiple receipts and settle one schedule row across multiple receipts without over-allocation.
9. After full settlement, authorize handover; atomically mark the exact unit SOLD and start the 12-month commercial guarantee on the actual handover date.
10. Reject CREDIT_SALE handover while the legal gate remains closed.
11. Any active employee may receive a physical return against the exact original SaleItem/unit, recording the reason and observed condition; receipt immediately quarantines the unit. A Sale with multiple refurbished units supports returning one or more individual units without changing the other SaleItems. A refund alone does not restock the unit; physical return requires exact-unit receipt, quarantine, passing inspection and explicit RESTOCK.
12. Transfer a serialized unit by exact ID and quantity one; any active employee profile may dispatch and receive with fresh credentials in the relevant Shop context. The receiving employee verifies asset code and condition; identity mismatches block receipt, while damage or blocking condition discrepancies are recorded and result in QUARANTINED status at the destination. The unit is unavailable in both Shops while in transit.
13. A retry with the same idempotency key returns the canonical result without duplicate reservation, settlement, handover, movement or guarantee.

## 7. Decision register and remaining design questions

### 7.1 Already decided by shared architecture / other feature SPECs

These rules are inherited and must not be reopened in REF-01:

1. Company and Shop are server-derived from ShopSession; employees are Company-wide and every protected command uses a fresh direct employee credential challenge.
2. All three profiles may create Sales, confirm customer delivery, register refurbished units, edit permitted unit data, perform inspections/re-inspections, update cosmetic grade where lifecycle rules permit, quarantine units and dispose of eligible QUARANTINED units. FIN-01 refund permissions remain MANAGER/ADMIN. Reservation/release permissions are defined separately in the relevant lifecycle rules.
3. Reservation is explicit and does not expire automatically. No automatic reservation is created by unit registration, Sale creation, payment receipt or plan creation.
4. Failed functional inspection blocks AVAILABLE status and ordinary sale. Re-inspection appends a new immutable inspection record.
5. The initial stock model has one pool per Shop; multiple internal stockrooms and reservation-expiry automation are out of scope.
6. Financial refund and physical return are separate. A physical return is received against exact consumed SaleItem/unit, quarantined and inspected; only an explicit passing RESTOCK disposition makes it available again.
7. Weekly plans use LAYAWAY only. Overdue status does not add fees, trigger repossession or automatically release the unit. CREDIT_SALE remains disabled pending legal review.
8. The 12-month commercial guarantee begins at actual documented handover and is additional to Irish statutory rights.
9. Refurbished labels, receipts and guarantee documents belong to REP-01/REP-02.

### 7.2 Questions still requiring product-owner decision

No additional product-owner decisions are currently required to close the bulk-import rules or the other operational rules recorded in this draft. The remaining items below are implementation, architecture or legal approval gates, not assumptions that may be resolved by implementation.

### 7.3 Implementation dependencies and approval gates

- REF-01 database work must wait for DATA-05 physical-model review and approval. This draft is not authorization to generate migrations or implement persistence against an unapproved model.
- Serialized-unit transfer lifecycle remains a STOCK-05 dependency and must be implemented in coordination with REF-01, using the shared stock movement/lifecycle model rather than a separate inventory ledger.
- FIN-01 must provide the required refund and payment-backed cancellation capabilities before REF-01 can support cancellation of Sales with settled payments or complete related refund workflows. REF-01 must not bypass FIN-01 permissions, allocation limits or refund controls.
- Customer-facing commercial guarantee wording, coverage and exclusions require Product Owner and qualified Irish legal counsel approval before publication. The agreed 12-month duration and statutory-rights safeguard remain in force; this gate does not authorize automated legal eligibility decisions.
- Complaint-case management is separately specified and is not part of the initial REF-01 implementation scope.

#### Bulk-import image handling

Bulk-import CSV/XLSX files do not embed or upload unit photos. The import creates the unit records and their non-image data only. Employees may add photos later through the individual unit details workflow, where each photo is explicitly associated with the exact RefurbishedUnit and follows the existing image validation, size, privacy, retention and audit requirements. Do not infer photo associations from filenames or row order.

#### Official bulk-import templates

Provide official downloadable CSV and XLSX templates for refurbished-unit bulk import. Both templates must use documented, stable column names and identify required versus optional fields. Include concise instructions and representative sample rows, plus the accepted values and formats for controlled fields such as category and cosmetic grade. Explain category-specific fields and the rule that each row represents exactly one physical unit.

The import validator remains authoritative: a template or sample value does not bypass server-side validation, authorization, uniqueness checks or the explicit preview-and-confirm workflow. Template versions should be identifiable so future schema changes can be communicated and older templates can produce clear validation feedback rather than silently mis-map fields.

#### Bulk import of refurbished units

Authorized employees may import refurbished-unit registrations from CSV and Excel-compatible XLSX files. The import template must represent exactly one physical RefurbishedUnit per row; quantity-based rows are not supported. Each import file is limited to 500 data rows in v1; larger inventories must be split across multiple import operations. Each accepted row creates an independent unit and receives its own system-generated Company-unique asset code. Asset codes must never be supplied by the import file.

The import workflow must provide a validation/preview stage before persistence. Validate required fields, category-specific registration rules, acquisition date and acquisition cost, sale price, grade, Shop context, attribute formats and uniqueness of populated manufacturer/serial pairs. Detect duplicate normalized manufacturer + serial pairs within the same file before persistence; mark every row participating in an in-file duplicate as invalid, and do not select a winner based on row order. Report row-specific validation errors and duplicate conflicts clearly so the employee can correct the file before committing the import.

The preview must classify every row as valid or invalid and report totals for both groups, with row-specific validation errors and duplicate conflicts. After reviewing the preview, the employee may explicitly confirm a partial import: valid rows are created and invalid rows are excluded from persistence for correction and a later retry. If no rows are valid, no units are created. Each row is an independent atomic registration: a row either creates one complete RefurbishedUnit or creates nothing; a failure on one row must not leave a partially persisted unit and must not roll back other successfully created rows. The confirmation result must report created, rejected and failed row counts and identify the corresponding rows. Invalid or failed rows must never be silently skipped. Each created unit must follow the same authorization, audit, initial AVAILABLE status and registration rules as an individually registered unit. Company and Shop must be derived from the authenticated ShopSession, not trusted from file-supplied identifiers. The import must use concurrency-safe uniqueness enforcement and be retry-safe so a repeated submission cannot create duplicate units. A corrected re-upload is a new import attempt: rows already created by an earlier attempt must be reported as existing/duplicate and must not create another unit, while corrected rows that no longer conflict may be created normally. Idempotency must prevent duplicate persistence without permanently blocking corrected data.

The import must not support importing historical sales, payments, reservations, transfers, inspections or lifecycle events. It creates new unit registrations only; migration of historical inventory requires a separately approved process.

#### Inventory list export

Authorized employees may export the refurbished-unit inventory list to CSV and Excel-compatible XLSX. Exported rows must respect the same Company/Shop authorization scope, search query, filters and sort order applied to the inventory list. The export must include the operational fields available to the requesting employee, including acquisition cost and sale price, and must not expose data outside the employee's authorized scope.

Export must be generated server-side from the filtered query; do not require loading the full inventory into the browser. The export is an operational data extract, not a financial profitability report or dashboard. It must not calculate margin or projected profit. Apply the same access controls and data-protection rules as the inventory list.

#### Reporting boundary

REF-01 covers operational inventory and refurbished-unit sales workflows. Financial profitability reports, margin analysis, projected profit, and financial KPI dashboards are outside this feature's scope and must not be introduced as part of REF-01. Any future financial or management reporting must be separately specified and must reuse authoritative SALES and FIN-01 data rather than create parallel calculations or ledgers.

#### Corrected re-upload and retry behavior

After reviewing an import result, the employee may correct the source file and submit it again. Units successfully created by a previous attempt must never be created a second time; matching identities are reported as existing duplicates. Rows corrected to valid, non-conflicting identities may be imported normally. Retry protection must be based on the canonical unit identity and operation idempotency, and must not permanently block corrected rows merely because they appeared in an earlier failed or rejected attempt. A row rejected during validation or not persisted due to a row-level failure must remain eligible for a later corrected/retried submission.

#### Conflicts with previously registered units

If an imported row's normalized manufacturer + serial pair conflicts with a unit already registered within the Company, reject that row only; other independent valid rows may still be imported after explicit confirmation. The preview/result should identify the existing unit by asset_code only when the acting employee is authorized to view that unit under the applicable Company/Shop access rules. If the employee is not authorized to view the existing unit, report a generic duplicate-identity conflict without exposing its asset_code, Shop or other protected details. Server-side uniqueness enforcement remains authoritative and must handle concurrent registrations safely.

#### Duplicate identities within one import file

Before persistence, the preview must detect repeated normalized manufacturer + serial pairs within the same file. Every row participating in an in-file duplicate must be marked invalid and identify the conflicting row references. The system must not select a winning row based on file order. None of the conflicting rows may be created by that import confirmation; the employee must correct the file and retry. Existing Company-wide uniqueness checks and concurrency-safe database enforcement remain mandatory for conflicts with previously registered units or concurrent imports. If a row conflicts with an already registered unit, reject only that row and report the conflict; include the existing unit's asset_code only when the acting employee is authorized to view that unit. Do not disclose inaccessible unit identifiers or other protected details.

#### Bulk-import file size limit

A single CSV or XLSX import may contain at most 500 data rows in v1. Files exceeding this limit must be rejected before row validation or persistence, with a clear message stating the maximum and actual row count. Employees may split larger inventories into multiple import operations. The limit applies to data rows, excluding the header row.

#### Partial success for bulk import

The employee may confirm import of the valid rows even when the preview contains invalid rows. Persistence is atomic per row, not for the entire file: each valid row creates exactly one complete RefurbishedUnit, while invalid rows are excluded and remain available in the immediate import result with row-specific errors for correction and retry. A row-level persistence failure creates no partial unit and does not prevent other independent valid rows from being committed. The result must distinguish created, validation-rejected and persistence-failed rows. No dedicated import-batch history is persisted; the outcome is returned to the employee for the current operation. Retrying must remain idempotent and must not duplicate units already created.

## 8. Explicit non-goals

- Preserving the legacy aggregate quantity field in the new serialized-unit registration UI.
- Negative quantity or aggregate ShopInventory for serialized units.
- Supplier procurement, purchase orders, supplier receipts or supplier tracking.
- Enabling CREDIT_SALE or implementing credit/affordability assessment before legal approval.
- Interest, APR, late fees, collections, renegotiation or repossession.
- A parallel Sale, payment, refund, reservation or inventory movement subsystem.
- Automatic stock return on financial refund.
- Customer complaint workflow implementation (specified separately).
- Production VAT calculation or tax-rate assumptions while the Company VAT flag remains disabled pending accountant confirmation.

## Scoped implementation approval — REF-01 SaleItem linkage

**Approval date:** 2026-12-31  
**Approved scope:** Implement the application and EF Core model support for an optional exact physical-unit reference from `SaleItem` to `RefurbishedUnit`, with the approved business invariant that a serialized refurbished SaleItem is a PRODUCT with quantity exactly one and the referenced unit belongs to the same Company and Product catalogue item. Preserve existing non-serialized Sale behavior.

**Explicit exclusions:** This approval does not change the overall DRAFT status of this feature, approve the complete REF-01 workflow, authorize a database migration or production DDL, authorize deployment, or approve reservation/ownership, payment-plan, handover, warranty, return, transfer, or legal workflows. Database enforcement and migration remain gated by the separate DDL/design approval process. No migration is to be generated in this implementation step.
