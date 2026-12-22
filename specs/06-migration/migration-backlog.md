# Migration Backlog

**Status:** PHASE 2 — TECHNICAL FOUNDATION

| ID | Workstream | Depends on | Status |
|---|---|---|---|
| DISC-01 | Move docs to repository root and confirm baseline | Repo created | DONE — documentation and specifications are at repository root; branch baseline confirmed. |
| DISC-02 | Complete Java view/controller/DAO analysis | — | IN_PROGRESS |
| DISC-03 | Audit legacy Company-scoped queries and map target Shop scope | DISC-02 | IN_PROGRESS |
| DISC-04 | Compare JPA mappings with MySQL DDL | Database schema export | PENDING |
| DISC-05 | Map service-order status transition matrix | DISC-02 | IN_PROGRESS |
| DISC-06 | Define payment, refund and daily-close formulas | DISC-02 | CASH CLOSE BASELINE SPECIFIED; CASH/CARD-only tender, MANAGER/ADMIN payment and deposit refunds, MANAGER-only forfeiture and deposit v1 terms specified; external processor integration deferred |
| DISC-07 | Inspect report templates and print workflows | DISC-02 | COMPLETED — 15 JRXML / 13 compiled Jasper files inventoried; five active generator methods and refurb label mapped; see legacy-report-inventory.md |
| DISC-08 | Resolve Shop login, employee password challenge and Company-wide role model | DISC-02 | DECISIONS RECORDED; active profiles EMPLOYEE/MANAGER/ADMIN; direct per-request credential validation; feature-specific permissions and refund exceptions recorded in current feature SPECs |
| SPEC-01 | Approve Company/Shop model and authentication boundaries | DISC-03, DISC-04, DISC-08 | DECISIONS RECORDED; MODEL REVIEW PENDING |
| SPEC-02 | Approve design system and navigation | DISC-02 | PENDING |
| BASE-01 | Bootstrap .NET solution and React app | SPEC-01, ADR-033, ADR-034 | DONE — .NET solution/layers, PostgreSQL EF Core context, React/TypeScript/Vite shell, lint/format configuration and CI scaffold created; PostgreSQL 16 local development server installed |
| AUTH-SPEC | Approve Shop authentication and API access feature SPEC | ADR-002, ADR-032, ADR-034, DISC-08 | APPROVED — design validated 2026-11-10; authentication foundation implemented, integration validation pending |
| AUTH-01 | Shop authentication/session and direct employee credential validation | AUTH-SPEC, DATA-02 | IMPLEMENTED FOUNDATION — Shop OIDC session and direct employee credential validation foundation are present; legacy employee one-use authorization mechanism is being retired; operator host controls and PostgreSQL integration validation remain |
| AUTH-02 | OAuth 2.0 / OIDC authorization server and JWT Bearer API validation | AUTH-SPEC, AUTH-01, DATA-02 | IMPLEMENTED FOUNDATION — OpenIddict Authorization Code + PKCE, SPA registration, JWT validation and `shop.api` authorization wired; end-to-end integration validation pending |
| EMP-01 | Company-wide employee administration (registration profiles, roles and credentials) | AUTH-01, DATA-02 | IMPLEMENTED FOUNDATION — approved SPEC, API, Manager UI, bootstrap command, audit records and both local PostgreSQL migrations delivered; end-to-end authorization validation and audit retention policy remain |
| AUTH-03 | Token/session revocation, refresh-token rotation and signing-key lifecycle | AUTH-02 | IN PROGRESS — refresh tokens disabled; API rejects revoked ShopSessions; link/revoke the related OpenIddict authorization grant and complete production certificate/key recovery operations |
| CAT-01 | Customers, product/service/fault catalog | AUTH-01, DISC-04 | IMPLEMENTED FOUNDATION — Shop-session-only Company-scoped APIs and English screens for Customers, Products/Services, categories and Faults; writes require no employee challenge and audit the ShopSession. Catalogue and ShopSession-audit migrations applied to local `pchousestore_dev`. Build validation passed; browser/API integration validation and Shop-specific inventory minimums remain for stock workflows. |
| SO-01 | Service-order lifecycle, AWAITING_PARTS state and workflow | CAT-01, DISC-05 | IMPLEMENTING — Shop-scoped list/search workspace, Task 6A creation, consolidated detail read with FIN-01/Stock/History projections, Start Work, append-only diagnosis, manual History note, Mark Not Fixed, AWAITING_PARTS/Resume, Pickup, and the authorized ServiceOrder edit workflow are implemented on the current work branch. Edit is limited to CREATED/IN_PROGRESS/AWAITING_PARTS; Customer master data is immutable; line/price edits lock after first reservation/payment; effective edits append atomic event and History records. ServiceOrder cancellation is implemented end-to-end: manager/admin credential challenge, idempotent API, atomic release of remaining active reservations, immutable event/History, and detail-panel action. Settled payments and deposits are left unchanged; consumed stock is not automatically returned. Remaining: other approved operational UI/actions not yet integrated. |
| SO-HISTORY-05 | Integrate ServiceOrderHistory with implemented business workflows | SO-01, FIN-01, SO-XFER-SPEC, Stock | IN PROGRESS — History integration is present for ServiceOrder creation, edit, Start Work, diagnosis, manual notes, Mark Not Fixed, Resume, Pickup, cancellation and implemented Stock/FIN-01 source actions. Cancellation releases active reservations and leaves financial records and consumed stock untouched. Edit writes one atomic ServiceOrderEvent/History pair for effective changes and no entry for no-op requests. Continue the audit against each remaining status, stock, payment/deposit/refund and transfer command to verify exactly one correctly linked append-only History entry where required. See `specs/06-migration/task-05-service-order-history-workflow-audit.md`. |
| SO-XFER-SPEC | Discover and approve cross-Shop ServiceOrder transfer SPEC | DATA-06, DISC-05 | DRAFT CREATED — `specs/04-features/service-order-shop-transfer.md`; source evidence and confirmed transfer rules recorded. Custody, parts, eligibility, authorization and audit details remain OPEN; no implementation before SPEC approval. |
| PARTS-TO-BUY | Shop-scoped calculated ServiceOrder demand plus separate manual reminders | SO-01, Stock | APPROVED SCOPE — informational list only; no supplier/purchase/receipt/tracking workflow |
| STOCK-01 | Quantity-tracked Shop inventory foundation and movement ledger | CAT-01, DATA-05 physical foundation | DONE — entities, EF Core mappings, migration `20261213010000_AddQuantityTrackedShopInventory`, database eligibility/tenant constraints, append-only ledger, deferred balance reconciliation and PostgreSQL 16 integration/concurrency tests implemented. Backend and frontend CI passed on 2026-12-13. |
| STOCK-02 | Explicit reservation persistence and concurrency | STOCK-01 | DONE — shared reservation headers/lines now support exactly one ServiceOrder/ServiceOrderItem or Sale/SaleItem source. Additive migration preserves ServiceOrder history; XOR ownership, Sale eligibility, source/product matching, immutable SaleItem identity, aggregate quantity caps, concurrency locks and shared ShopInventory counter reconciliation are enforced by PostgreSQL. Integration tests cover migration/rollback safety, cross-tenant rejection, cancellation, product mismatch and concurrent reservation limits. Sale consumption remains out of scope and belongs to FIN-01/STOCK-05. See `task-sales-stock-reservation-extension.md`. |
| STOCK-03 | Service-part requirements and shortage projection | STOCK-02, SO-01 | IN PROGRESS — migration `20261213030000_AddServicePartRequirements` persists Product requirements; GET `/api/v1/parts-to-buy` returns separate Shop-scoped calculated ServiceOrder demand and persisted manual reminders. Requirement POST/PUT/cancellation and explicit reserve/release commands use fresh employee credential validation, ShopSession-derived scope, idempotency, canonical row locking, and atomic ServiceOrderEvent/History plus stock persistence. Requirement creation/quantity changes never reserve automatically; cancellation atomically releases remaining active reservations. Manual entries support Product-backed or free-text mode, duplicate entries, quantity and reference URLs, mode switching, fresh employee challenge, effective-edit audit, permanent removal without removal history, and unified case-insensitive search. Product reference URLs are maintained centrally in the catalogue; free-text entries own their URLs. PostgreSQL integration tests cover requirement lifecycle, explicit reservations/releases, manual-entry CRUD/mode switching/audit, both Parts to Buy sources and unified search. This task owns requirements, explicit reserve/release, manual reminders and the Shop-scoped Parts to Buy projection; stock consumption and outcome lifecycle are tracked under STOCK-04. |
| STOCK-04 | ServiceOrder stock lifecycle integration | STOCK-03, FIN-01 | IN PROGRESS — AWAITING_PARTS/Resume and NOT_FIXED → IN_PROGRESS are implemented; explicit employee-authorized partial Product-part consumption and compensating consumption reversal during repair are implemented. NOT_FIXED Pickup disposition is implemented through a Shop-scoped preview and idempotent Pickup command: the employee records used quantity per active reservation line, used units are consumed, the remainder is released, and one employee-attributed Pickup event/History note is appended atomically. FIXED Pickup marks the order as PICKED without changing reservations or stock. Pickup is not gated by financial balance. Remaining: FIXED settlement consumption (blocked on FIN-01). PostgreSQL integration tests cover both Pickup outcomes, inventory ledger/counter reconciliation, audit persistence and idempotent replay. |
| STOCK-05 | Sale, return and transfer stock integration | STOCK-02, SALES-01, REF-01, SO-XFER-SPEC | IN PROGRESS — Sale full-settlement consumption is implemented through the shared reservation/movement ledger and concrete Sale/SaleItem movement references. Selected physical returns now persist receipt custody, support partial RESTOCK splitting, QUARANTINE/DISPOSE dispositions, employee attribution, idempotent inspection and atomic RETURN_IN movements; ServiceOrder return events/History are integrated. Inter-Shop transfer discrepancy registration, explicit receipt-linked resolution and MANAGER/ADMIN administrative resolution are implemented with audit preservation and idempotency. Corrective-transfer discrepancy reconciliation is specified: an independent transfer explicitly linked to one OPEN SHORT/DAMAGED discrepancy, exact Product/quantity, and resolution only on full physical receipt at destination. Implementation and PostgreSQL/API test coverage remain; no automatic write-off or inventory adjustment is permitted. |
| STOCK-06 | Stock operational UI and reporting | STOCK-01..05 | PENDING — inventory balances, movement history, reservations and deficits. |
| PROC-02 | Legacy supplier-purchase queue | — | SUPERSEDED — retained in historical specifications only; do not implement |
| SALES-01 | Sales and sale payments | CAT-01, DISC-06 | IN PROGRESS — Sale/SaleItem/SaleEvent persistence, transactional create/list APIs and Shop-scoped UI are implemented. Explicit SaleItem reserve/release commands now use the shared STOCK ledger, fresh employee challenge, ShopSession-derived scope, idempotency, source/inventory row locking and SaleEvent attribution; PostgreSQL persistence and HTTP/application contract tests cover reserve/release and no stock movement. Sale detail query and frontend reserve/release controls are now implemented and covered by backend/frontend tests. Remaining: refunds and physical returns; cancellation after any settled payment remains blocked until the FIN-01 refund workflow is designed. Unpaid Sale cancellation is implemented with reason, employee challenge, idempotency and atomic reservation release; FIN-01 Sale payment receipts, the Sales balance/receipt UI, full-settlement stock consumption and employee-confirmed delivery are implemented on `phase4/fin-01-payment-receipts`. Partial payments leave stock unchanged, full settlement consumes active reservations first and then unreserved quantity, settled Sales reject later stock reservation changes, and delivery verifies zero balance plus exact SaleItem consumption before atomically recording the employee/time event. |
| REF-01 | Refurbishment inventory and sales | CAT-01 | PENDING |
| FIN-01 | Payment methods, service deposits, instalment schedules and partial/total refunds | SO-01, SALES-01, DISC-06 | IN PROGRESS — global CASH/CARD PaymentMethod catalogue and explicit ShopPaymentMethod enablement are implemented. PaymentTransaction/PaymentAllocation persistence is now implemented in migration `20261215040000_AddPaymentTransactionLedger`: Company/Shop/employee and target scoping, immutable financial identity, guarded status transitions, enabled-tender validation, CASH/CARD allocation shapes, deferred allocation-total reconciliation and cash/change reconciliation are database-enforced. Refund kinds remain deliberately blocked until per-original-allocation capacity and concurrency handling are implemented. Partial implementation on `phase4/fin-01-payment-receipts`: ServiceOrder payment receipt command/API records CASH/CARD allocations with fresh employee validation, Shop-enabled tender checks, idempotency, parent-row locking, overpayment/projection guards, atomic ledger/History persistence and Stock-owned reservation consumption when a FIXED order is fully settled. Sale payment receipt command/API now uses the same PaymentTransaction/PaymentAllocation ledger, fresh employee validation, Shop-enabled tenders, idempotency, Sale-row locking and canonical settled-payment balance. Partial Sale payments do not consume stock; full settlement atomically invokes Stock-owned consumption, consumes active Sale reservations first, records SALE_CONSUMPTION movements for reserved and unreserved quantities, and permits quantity-tracked stock deficits. Migrations `20261216010000_AddSaleSettlementConsumptionMovement` and `20261216020000_AddSaleInventoryMovementSource` add the Sale movement kind, extend deferred reservation-ledger reconciliation, and add concrete Sale/SaleItem foreign-key attribution. Unit, HTTP contract and PostgreSQL stock-consumption/payment tests cover the new flow. Remaining: shared balance projections, refunds, instalments and financial reconciliation. CASH-01 now provides Shop-scoped daily opening, cash movements, denomination close, variance handling, immutable post-close corrections and settled non-cash tender summaries; the operational UI remains outstanding. ServiceDeposit creation, CASH/CARD receipt, explicit application and manager-only forfeiture commands now use fresh employee credentials, Shop-scoped locking and idempotency. Receipts use the shared PaymentTransaction/PaymentAllocation ledger; receipts, applications and forfeitures append immutable ServiceDepositEvent and ServiceOrder History sources. Target, held-balance and ServiceOrder balance projections are reconciled under aggregate locks. Receipt updates held liability without automatically crediting the ServiceOrder; only explicit DepositApplication reduces the ServiceOrder balance. Forfeiture is MANAGER-only (ADMIN is not permitted), requires a reason and evidence reference, and copies the immutable accepted terms snapshot from the deposit. Pending refunds reserve held capacity before applications or forfeitures. The PostgreSQL integration suite now also exercises ServiceOrder CASH/CARD receipts, partial and full settlement, immutable history entries, and canonical idempotent replay after the balance reaches zero. Sales exposes shared-ledger receipt entry and explicit employee-confirmed delivery; the delivery command is idempotent and verifies settlement plus Stock movement reconciliation. Processor integration remains deferred. |
| CASH-01 | Shop cash movements and daily closing | FIN-01, DISC-06 | IN PROGRESS — PostgreSQL daily-closing ledger is implemented. Initial Shop-scoped APIs now support manager/admin opening with fresh credentials, employee-attributed CASH_IN/CASH_OUT/SAFE_DROP movements, denomination-based closing, ledger-derived expected cash, variance reasons, and idempotent replay. PostgreSQL integration coverage verifies the OPEN → CLOSED snapshot, cash movement reconciliation and replay. Remaining: operational UI and reconciliation reporting. |
| REP-01 | Reports, receipts and printing replacement | DISC-07 | SPECIFIED — catalogue, triggers, A4/80 mm layouts, PDF preview and legacy mapping documented; implementation pending |
| REP-02 | Generated-document history, immutable snapshots, template versions and reprint audit | AUTH-01, DATA-02, REP-01 | SPECIFIED — PostgreSQL metadata/snapshots; PDF binary persistence deferred |
| REP-03 | Operational report catalogue for stock, procurement, transfers and complaints | DATA-02, REP-01 | DRAFT — minimum report definitions included; final v1 prioritisation pending |
| QA-01 | End-to-end validation and homologation | All retained features | PENDING |
| REL-01 | Production deployment | QA-01 | PENDING |

## Sequencing notes

Do not begin domain implementation until the Company/Shop boundaries, direct employee credential validation, entity relationships and financial invariants are resolved. OAuth/OIDC Shop authentication, JWT Bearer API enforcement, ShopSession revocation, direct employee authentication and shared catalogs are expected foundations. Service orders and sales can be implemented independently after catalog/customer foundations. Financial ledger, refunds and daily closing must be designed together to avoid reconciliation defects.

## Domain decisions and data-model work

| ID | Workstream | Depends on | Status |
|---|---|---|---|
| ADR-01 | One Company with multiple Shop branches | Product-owner decision | DECIDED |
| ADR-02 | Shop session; employee credentials per protected operation | Product-owner decision | DECIDED |
| ADR-03 | Product-only inventory with Shop-specific balances | Product-owner decision | DECIDED |
| ADR-04 | Payment transaction + tender allocations | Product-owner decision | DECIDED |
| ADR-05 | One closing per Shop/business date | Product-owner decision | DECIDED |
| ADR-06 | Integer product stock, optional reservations, sale/service posting, selected returns | Product-owner decision | DECIDED; full-settlement trigger decided |
| ADR-07 | Inter-Shop transfer workflow (dispatch/in-transit/receipt) | Product-owner decision | DECIDED |
| ADR-08 | Refurbished categories, technical attributes and serialized units | Product-owner decision | DECIDED |
| ADR-13 | Legacy supplier procurement and parts-waiting workflow | Product-owner decision | SUPERSEDED — Parts to Buy visibility list is authoritative |
| ADR-14 | Legacy service-parts purchase queue and request rounds | Product-owner decision | SUPERSEDED — do not implement supplier purchasing or procurement images |
| DATA-01 | Review conceptual model and remaining domain gaps | ADR-01..08 | IN REVIEW — v14 incorporates approved role baseline, cash close, refurb grades/complaints and image limits |
| DATA-02 | Approve relational entities, Shop FKs, action authorization and DER | DATA-01 | COMPLETE — logical Company/Shop scope, credential/session identity, composite tenant integrity, direct employee credential validation and approved single-profile role model recorded; core DER sources aligned. No production DDL or migrations are authorized by this item. |
| DATA-03 | Finalize stock constraints and one-pool-per-Shop baseline | DATA-01 | COMPLETE — integer quantity stock, negative quantity-tracked balances, non-negative reservations, full-settlement posting, one pool per Shop, no reservation expiry, unique refurbished-unit identity and owner-approved return inspection/disposition are specified. |
| DATA-06 | Validate Shop transfers and refurbished-unit condition rules | ADR-07, ADR-08 | COMPLETE - Product transfer discrepancy handling approved; A/B/C grades, inspection gate, refurbished-unit identity and return disposition are specified. Customer-facing commercial guarantee wording still requires legal review. Cross-Shop ServiceOrder transfers are tracked separately in SO-XFER-SPEC. |
| DATA-04 | Approve closing formula, deposit terms, refund approvals and reopening policies | DISC-06 | COMPLETE — per-Shop cash formula, non-zero variance reason, immutable close/correction-only policy, MANAGER/ADMIN original-tender refunds; MANAGER-only deposit forfeiture and deposit no-expiry/no-auto-forfeiture/90-day review rules recorded. Customer-facing deposit terms and accounting/tax mappings remain subject to external review before use. |
| DATA-05 | Produce executable PostgreSQL DDL and EF Core mappings | DATA-02..04 | IN PROGRESS — authentication, employee administration, Customer/catalogue/Fault and ShopSession-audit migrations applied to local `pchousestore_dev`. STOCK-01 and STOCK-02 quantity-stock foundations are implemented and CI-validated against PostgreSQL 16: `catalog_item` eligibility discriminator, ShopInventory, append-only movement ledger, deferred on-hand reconciliation, ServiceOrder reservation headers/lines, concurrency-safe reserved counter, release/consume ledger linkage and source-line locking. Other domain tables remain outstanding. |
| DATA-07 | Configure Ireland EUR, cash rounding and effective-dated VAT/tax snapshots | FIN-01, Irish accountant review | BLOCKED ON COMPANY VAT STATUS / ACCOUNTANT REVIEW; application flag OFF |
| DATA-08 | Legal review of weekly refurbished-sale plan and any early-handover credit mode | FIN-01, Irish legal/compliance review | BLOCKED ON REVIEW |
| DATA-09 | Legacy supplier purchase/receipt model | ADR-13 | SUPERSEDED — no target model or implementation required |
| DATA-10 | Legacy ServiceProcurementRequest rounds and purchase queue | ADR-14 | SUPERSEDED — no target model or implementation required |

The current DER and relational model are design artifacts only. DATA-02 approves logical relationships; do not generate production migrations until DATA-03 through DATA-06 are reviewed and DATA-05 implements the approved physical model. The active EMPLOYEE/MANAGER/ADMIN profile model is approved; feature-specific action permissions are defined by their owning SPECs; session timeout values and concurrent-device policy remain deferred to pre-production. Authentication policies now specify Manager-controlled credentials, verified bootstrap recovery, password baseline and request throttling without account lockout. Stock posting at full balance settlement, negative quantity-tracked balances, one stock pool per Shop and no reservation-expiry automation are decided. v1 payments are CASH/CARD only; card is recorded from an external terminal without processor integration. Payment and deposit refunds require MANAGER or ADMIN and return to original tender; deposit forfeiture is MANAGER-only. Deposits have no automatic expiry/forfeiture and receive a 90-day no-response review flag. Images are stored in PostgreSQL BYTEA; GDPR retention schedule and backup-capacity validation remain open. VAT flag is OFF until the owner confirms the Company's legal tax position. Accounting/bookkeeper reconciliation and installment renegotiation/late fees are deferred by owner instruction. Refurbished CREDIT_SALE handover-before-full-payment remains blocked pending Irish legal/regulatory review.


## Product-owner decisions — v11 update

- [x] Allow signed negative stock balances for quantity-tracked products; retain deficit visibility and integer-only quantities.
- [x] Deduct stock when Sale/ServiceOrder balance reaches zero through settled payments; partial payments do not post stock. ServiceOrder deductions do not wait for pickup/`PICKED`.
- [x] Company-wide employee password credentials work across all Shops.
- [x] Define Company-wide profiles `EMPLOYEE`, `MANAGER` and `ADMIN`; implement feature-specific policy checks. (Historical decision; superseded by Employee Management.)
- [x] Add Company-level VAT enable/disable flag and effective-dated tax schema; tax legal setup/rates remain an implementation/go-live prerequisite.
- [x] Apply a 12-month commercial guarantee to refurbished units, starting on documented customer handover. Preserve Irish statutory rights.
- [x] Remove second-approval requirement from supplier/service-parts purchases; retain employee action authentication and audit.
- [x] Support multiple private image uploads for procurement request lines and refurbished physical units.


## Product-owner confirmations — v11

- [x] Employee uses a Company-wide credential; current profiles are `EMPLOYEE`, `MANAGER` and `ADMIN`. (Historical decision summary; see current Employee Management.)
- [x] Allow negative quantity-tracked stock; deduct stock only when Sale/ServiceOrder balance reaches zero through settled payments.
- [x] Company-level VAT enable/disable flag; tax setup and legal status remain subject to Irish accountant review.
- [x] 12-month commercial guarantee for every sold refurbished unit from recorded handover; statutory consumer rights remain additional.
- [x] Supplier purchase flow does not require a second manager approval.
- [x] Multiple private image uploads are allowed for procurement request lines and refurbished units.


## Product-owner confirmations — v13

- [x] Deduct quantity-tracked Product stock when Sale/ServiceOrder balance reaches zero through settled payments; partial payments do not deduct; negative balances are permitted.
- [x] One Company-wide employee password and Company-wide MANAGER/TECHNICIAN roles work across every Shop; keep the persistent ShopSession employee-free and request employee password per protected operation.
- [x] VAT enable/disable feature flag is required; legal VAT registration/status/rates remain under Irish professional review.
- [x] Every sold refurbished unit has a 12-month commercial guarantee from customer handover, additional to statutory rights.
- [x] Supplier/service-parts purchases require no second manager approval.
- [x] Multiple image uploads are supported for procurement request lines and refurbished units.


## Product-owner decisions — v15

- [x] Enable only CASH and CARD tender methods in v1; record card approval from an external terminal and defer processor API integration.
- [x] Refunds may be partial/total, require Manager authorization at every amount and default to original tender; no second Manager approver.
- [x] Deposits do not expire automatically; 90 days without customer response causes review only, not forfeiture. Cancellation/forfeiture rules are defined with written terms and documented costs.
- [x] PostgreSQL-only image storage: `BYTEA` content + bounded `BYTEA` thumbnails; no external storage provider/filesystem.
- [x] Manufacturer serial captured when present; every refurbished unit has a Company-unique internal asset code.
- [x] Installment late fees/collections/renegotiation are excluded from v1; overdue status only.
- [ ] Owner/legal review of proposed refurbished commercial guarantee exclusions and customer-facing terms.
- [ ] Confirm VAT registration/status with an Irish accountant; VAT feature flag stays OFF and unreviewed until then.


## Product-owner decisions — v13

- [x] Full-settlement inventory deduction; negative quantity-tracked balances permitted.
- [x] One Company-wide employee identity/credential across all Shops. (Historical role names superseded by `EMPLOYEE`, `MANAGER`, `ADMIN`.)
- [x] Company VAT feature flag included; tax setup remains pending Irish professional review.
- [x] 12-month commercial guarantee from handover for sold refurbished units.
- [x] No second approval for supplier/service-parts purchases.
- [x] Multiple private image uploads for procurement lines and refurbished units.
- [x] Approve the former MANAGER/TECHNICIAN action-permission matrix. (Superseded: current feature SPECs define permissions for EMPLOYEE/MANAGER/ADMIN.)


## Product-owner decisions — v14 (2026-11-05)

- [x] Historical role summary only; superseded by current EMPLOYEE/MANAGER/ADMIN profiles and feature-specific permissions. See `employee-management.md`.
- [x] Daily cash close baseline: opening float, net cash receipts, cash-in/out, cash refunds, safe drops, counted variance and immutable correction events.
- [x] VAT disabled in the application by default; no VAT amount is added while disabled. Legal status remains a go-live gate.
- [x] Refurbished condition grades A/B/C plus separate functional-test status and inspection history.
- [x] Customer complaint case workflow with evidence, technical inspection, Manager resolution and refund/replacement/repair references.
- [x] Image upload baseline: 10 MiB/file, max 10 images and 100 MiB per target; JPEG/PNG/WebP, private storage and OWASP validation controls.
- [x] Initial stock simplification: one stock pool per Shop; reservation-expiry automation out of scope.


## Current policy baseline — 2026-11-21

- Active employee profiles: `EMPLOYEE`, `MANAGER`, `ADMIN`; no dual-role assignment. `ADMIN` inherits `MANAGER` except where a feature explicitly restricts an action.
- Protected operations validate employee code/password directly in each request. The legacy `EmployeeActionAuthorization` mechanism is not part of the target design.
- Payment refunds and deposit refunds: `MANAGER` or `ADMIN`. Deposit forfeiture: `MANAGER` only. Refund tender is the original tender in v1.
- Service parts: the approved **Parts to Buy** list is informational and combines calculated uncovered ServiceOrder requirements with separate manual reminders. Supplier purchasing, purchase rounds, supplier receipts, ETA/tracking and procurement images are superseded.
- The backlog statuses describe the work actually implemented or validated; a specification being approved does not mean its feature is implemented.
- Historical checklists below preserve earlier product decisions for traceability. Where they mention TECHNICIAN, dual-role assignment, one-use authorization or supplier procurement, they are not current requirements.
