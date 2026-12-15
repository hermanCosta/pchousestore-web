# Task 5 — ServiceOrder History workflow audit

**Audit date:** 2026-12-08
**Branch / baseline:** `phase4/service-order-history-persistence` / `1fbff63dfddec8eb1823ef982e5e3fc85670a4ea`
**Result:** No implemented ServiceOrder business command was available to integrate. No business-flow code was added.

## Traceability matrix

| Operation | Current handler/service | Existing event | History required | Status |
|---|---|---|---|---|
| Create ServiceOrder (including optional initial note) | `ServiceOrderCreationCommandHandler` and `ServiceOrderCreationRepository`; POST route mapped. | `SERVICE_ORDER_CREATED` | Mandatory creation History linked to creation event; optional separate `MANUAL_NOTE`, committed atomically with order, lines, faults and idempotency response. | Implemented Task 6A; PostgreSQL tests cover success, replay and rollback. |
| Edit order/device/faults/lines | None. Persistence records/configuration only. | None | One entry for each effective successful action; before/after details in internal event as specified. | Pending: edit command does not exist. |
| Diagnosis | `ServiceOrderDiagnosisCommandHandler` and `ServiceOrderDiagnosisRepository`; POST `/diagnosis` mapped. | `SERVICE_ORDER_DIAGNOSIS_RECORDED` | One `DIAGNOSIS` entry linked to the exact event; event, History and idempotency response commit atomically. | Implemented; application, HTTP contract and PostgreSQL tests cover validation, authorization, replay, key scope and rollback. |
| Lifecycle/status changes (start, awaiting parts, resume, fixed/not fixed, cancel, complete) | Start Work and Mark Not Fixed handlers/repositories/routes exist. Other transition handlers do not yet exist. | `SERVICE_ORDER_STARTED`; `SERVICE_ORDER_MARKED_NOT_FIXED` | One `STATUS_CHANGE` entry linked to each exact transition event; state/event/History/idempotency response commit atomically. | Partially implemented: `CREATED → IN_PROGRESS` and `IN_PROGRESS → NOT_FIXED` delivered. `AWAITING_PARTS`, resume, `FIXED`, `CANCELLED`, `FIXED → IN_PROGRESS` and `NOT_FIXED → IN_PROGRESS` remain pending. |
| Service part reservation, consumption, release, restoration/removal/quantity change | None. | None | One entry for each successful action, linked to the corresponding event; stock effects atomic. | Pending: stock and ServiceOrder commands do not exist. |
| Payment/refund | None. | None | One entry per successful user-visible financial action, with the approved source reference where applicable. | Pending: payment transaction/command subsystem does not exist in this repository. |
| Deposit receipt/application/refund/forfeiture | No ServiceOrder deposit command; only persistence records/mappings. | No ServiceOrder event writer. | One entry per successful action, same transaction as its financial/source records. | Pending: FIN-01 command workflows do not exist. |
| Pickup/customer handover | None. | None | One entry linked to pickup event; inventory disposition atomic where applicable. | Pending: pickup command does not exist. |
| Cross-Shop transfer send/receive/reject/return | Transfer persistence records/configuration only; no transfer handlers/endpoints. | No transfer event writer in a workflow. | One entry associated with each implemented transfer action and actor Shop. | Pending: SO-XFER workflows do not exist. |
| Add manual History note | `ServiceOrderHistoryNoteCommandHandler`; POST `/notes` route mapped; `IServiceOrderHistoryCommitter` owns the transaction and SaveChanges boundary. | None (a note is itself the History action). | One `MANUAL_NOTE` entry, append-only and actor-attributed. | Implemented; HTTP contract, authorization/scope tests and commit-boundary integration tests delivered. |
| Read History | `ServiceOrderHistoryQueryHandler`, repository and GET `/history` route. | N/A | No new entry (read-only). | Implemented; paginated/filterable History endpoint is mapped. |

## Findings

- Source inspected: `specs/04-features/service-orders.md` (including creation contract, BR-22, command contracts and acceptance criteria); `specs/02-architecture/database-model.md` (ServiceOrder/Event/History relationships, append-only and transaction/idempotency rules); `specs/02-architecture/product-owner-decisions.md` (immutable History and current employee/Shop policy); `specs/06-migration/migration-backlog.md`.
- Runtime source inspected: `PcHouseStore.Application/ServiceOrders/History/*`, `PcHouseStore.Infrastructure/Persistence/Repositories/ServiceOrderHistoryRepository.cs`, ServiceOrder/History/Event/Deposit/Transfer persistence entities and mappings, `PcHouseStore.Api/ServiceOrderHistoryAdapters.cs`, and API route registration in `Program.cs`.
- The current `StageAppend` implementation correctly uses the existing `PcHouseStoreDbContext` and does not call `SaveChanges` or commit. It can participate atomically when a future business handler stages it alongside the business rows and the caller saves/commits once. It does not itself provide atomicity or a committed business flow.
- There is no ServiceOrder business event writer, business command/handler, ServiceOrder endpoint, payment transaction persistence subsystem, or shared `idempotency_record` implementation in the source tree. Consequently, there is no concrete successful operation to integrate and no existing idempotency mechanism to extend. Do not add placeholder events, speculative commands, or parallel transaction/idempotency infrastructure in this task.
- Do not count `StageAppend` unit tests or persistence-model tests as evidence that business workflow atomicity, replay safety, or real PostgreSQL business outcomes have been validated.

## Required continuation

**Implementation continuation (2026-12-12):** Since the original audit, ServiceOrder creation, Start Work, Diagnosis, manual History notes and Mark Not Fixed have been implemented. Start Work and Mark Not Fixed each atomically update the lifecycle state, append a structured event, append one event-linked `STATUS_CHANGE` History entry and complete a 24-hour idempotency record. Diagnosis atomically appends its immutable event and corresponding History entry. Manual notes use a dedicated transactional committer. Fresh employee credentials are validated for every attempt, including idempotent replays. PostgreSQL and HTTP/application tests cover the implemented paths. Remaining lifecycle, edit, stock/parts, financial, pickup and transfer integrations remain pending; do not infer implementation from this audit update.
