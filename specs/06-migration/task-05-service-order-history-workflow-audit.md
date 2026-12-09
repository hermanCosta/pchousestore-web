# Task 5 — ServiceOrder History workflow audit

**Audit date:** 2026-12-08
**Branch / baseline:** `phase4/service-order-history-persistence` / `1fbff63dfddec8eb1823ef982e5e3fc85670a4ea`
**Result:** No implemented ServiceOrder business command was available to integrate. No business-flow code was added.

## Traceability matrix

| Operation | Current handler/service | Existing event | History required | Status |
|---|---|---|---|---|
| Create ServiceOrder (including optional initial note) | None. Only `ServiceOrderRecord` persistence mapping exists. | None | Mandatory creation entry linked to creation event; optional separate `MANUAL_NOTE`, both atomic (SO-01 creation contract). | Pending: creation command/aggregate workflow does not exist. |
| Edit order/device/faults/lines | None. Persistence records/configuration only. | None | One entry for each effective successful action; before/after details in internal event as specified. | Pending: edit command does not exist. |
| Diagnosis | None. | None | One entry linked to diagnosis event. | Pending: diagnosis command does not exist. |
| Lifecycle/status changes (start, awaiting parts, resume, fixed/not fixed, cancel, complete) | None. | None | One entry linked to the event for each committed status action. | Pending: status command/state machine does not exist. |
| Service part reservation, consumption, release, restoration/removal/quantity change | None. | None | One entry for each successful action, linked to the corresponding event; stock effects atomic. | Pending: stock and ServiceOrder commands do not exist. |
| Payment/refund | None. | None | One entry per successful user-visible financial action, with the approved source reference where applicable. | Pending: payment transaction/command subsystem does not exist in this repository. |
| Deposit receipt/application/refund/forfeiture | No ServiceOrder deposit command; only persistence records/mappings. | No ServiceOrder event writer. | One entry per successful action, same transaction as its financial/source records. | Pending: FIN-01 command workflows do not exist. |
| Pickup/customer handover | None. | None | One entry linked to pickup event; inventory disposition atomic where applicable. | Pending: pickup command does not exist. |
| Cross-Shop transfer send/receive/reject/return | Transfer persistence records/configuration only; no transfer handlers/endpoints. | No transfer event writer in a workflow. | One entry associated with each implemented transfer action and actor Shop. | Pending: SO-XFER workflows do not exist. |
| Add manual History note | `ServiceOrderHistoryNoteCommandHandler` validates credentials/scope and calls `StageAppend`; API route is not mapped. | None (a note is itself the History action). | One `MANUAL_NOTE` entry. | Application handler exists, but no executable API workflow/commit boundary. Persistence is only staged in the shared DbContext; no independent save/transaction is performed. |
| Read History | `ServiceOrderHistoryQueryHandler` and repository. | N/A | No new entry (read-only). | Implemented at Application/repository level; endpoint mapping is not present. |

## Findings

- Source inspected: `specs/04-features/service-orders.md` (including creation contract, BR-22, command contracts and acceptance criteria); `specs/02-architecture/database-model.md` (ServiceOrder/Event/History relationships, append-only and transaction/idempotency rules); `specs/02-architecture/product-owner-decisions.md` (immutable History and current employee/Shop policy); `specs/06-migration/migration-backlog.md`.
- Runtime source inspected: `PcHouseStore.Application/ServiceOrders/History/*`, `PcHouseStore.Infrastructure/Persistence/Repositories/ServiceOrderHistoryRepository.cs`, ServiceOrder/History/Event/Deposit/Transfer persistence entities and mappings, `PcHouseStore.Api/ServiceOrderHistoryAdapters.cs`, and API route registration in `Program.cs`.
- The current `StageAppend` implementation correctly uses the existing `PcHouseStoreDbContext` and does not call `SaveChanges` or commit. It can participate atomically when a future business handler stages it alongside the business rows and the caller saves/commits once. It does not itself provide atomicity or a committed business flow.
- There is no ServiceOrder business event writer, business command/handler, ServiceOrder endpoint, payment transaction persistence subsystem, or shared `idempotency_record` implementation in the source tree. Consequently, there is no concrete successful operation to integrate and no existing idempotency mechanism to extend. Do not add placeholder events, speculative commands, or parallel transaction/idempotency infrastructure in this task.
- Do not count `StageAppend` unit tests or persistence-model tests as evidence that business workflow atomicity, replay safety, or real PostgreSQL business outcomes have been validated.

## Required continuation

**Task 6A continuation (2026-12-09):** ServiceOrder creation is now implemented as the first real SO-01 command. It writes the order, lines, Fault references, creation Event, mandatory creation History, optional independent manual note and idempotency response in one PostgreSQL transaction. Its command and PostgreSQL tests cover successful persistence, committed replay and rollback. Incremental migration `20261209013307_ServiceOrderCreationWorkflow` was generated and validated; it was not applied to the shared development database or production. Edit/status/diagnosis/stock/payment/deposit/pickup/transfer workflows remain pending their own authorized implementation tasks. The standalone manual History-note handler remains staged without a route/business transaction. This continuation does not authorize additional ServiceOrder workflows.
