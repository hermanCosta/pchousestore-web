import { useEffect, useMemo, useState } from "react";
import type { ChangeEvent } from "react";
import CreateServiceOrder from "./CreateServiceOrder";
import ServiceOrderFinancialDetailsPanel from "./ServiceOrderFinancialDetailsPanel";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import {
  getServiceOrdersPage,
  startServiceOrderWork,
  type ServiceOrderListItem,
  type ServiceOrderListPage,
} from "./serviceOrderListApi";

const pageSize = 20;
const statuses = [
  "CREATED",
  "IN_PROGRESS",
  "AWAITING_PARTS",
  "FIXED",
  "NOT_FIXED",
  "PICKED",
  "CANCELLED",
] as const;

const dateTimeFormatter = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});
const moneyFormatter = new Intl.NumberFormat("en-IE", {
  style: "currency",
  currency: "EUR",
});

export default function ServiceOrderList() {
  const [search, setSearch] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");
  const [selectedStatuses, setSelectedStatuses] = useState<string[]>([]);
  const [createdFrom, setCreatedFrom] = useState("");
  const [createdTo, setCreatedTo] = useState("");
  const [sortBy, setSortBy] = useState<"createdAt" | "displayNumber">(
    "createdAt",
  );
  const [sortDirection, setSortDirection] = useState<"asc" | "desc">("desc");
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<ServiceOrderListPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [refreshVersion, setRefreshVersion] = useState(0);
  const [pendingStartWork, setPendingStartWork] = useState<{
    orderId: string;
    displayNumber: number;
    idempotencyKey: string;
  } | null>(null);
  const [startWorkSaving, setStartWorkSaving] = useState(false);
  const [startWorkError, setStartWorkError] = useState<string | null>(null);
  const [startWorkNotice, setStartWorkNotice] = useState<string | null>(null);
  const [showCreate, setShowCreate] = useState(false);
  const [filtersOpen, setFiltersOpen] = useState(false);

  const createdFromIso = useMemo(
    () => parseDateInput(createdFrom),
    [createdFrom],
  );
  const createdToIso = useMemo(() => parseDateInput(createdTo), [createdTo]);
  const createdFromUtc = useMemo(
    () => (createdFromIso ? localDateStartUtc(createdFromIso) : undefined),
    [createdFromIso],
  );
  const createdToExclusiveUtc = useMemo(
    () => (createdToIso ? nextLocalDateStartUtc(createdToIso) : undefined),
    [createdToIso],
  );
  const invalidDateFilter =
    (createdFrom.length > 0 && !createdFromIso) ||
    (createdTo.length > 0 && !createdToIso) ||
    Boolean(createdFromIso && createdToIso && createdFromIso > createdToIso);

  useEffect(() => {
    const timeout = window.setTimeout(
      () => setDebouncedSearch(search.trim()),
      300,
    );
    return () => window.clearTimeout(timeout);
  }, [search]);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    if (invalidDateFilter) {
      setLoading(false);
      setError(
        "Enter valid dates in dd/mm/yyyy format and ensure the start date is not after the end date.",
      );
      return;
    }

    void getServiceOrdersPage({
      search: debouncedSearch,
      statuses: selectedStatuses,
      createdFrom: createdFromUtc,
      createdTo: createdToExclusiveUtc,
      page,
      pageSize,
      sortBy,
      sortDirection,
      signal: controller.signal,
    })
      .then((response) => {
        setResult(response);
      })
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Service orders could not be retrieved.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });

    return () => controller.abort();
  }, [
    debouncedSearch,
    selectedStatuses,
    invalidDateFilter,
    createdFromUtc,
    createdToExclusiveUtc,
    page,
    sortBy,
    sortDirection,
    refreshVersion,
  ]);

  function updateStatus(status: string, checked: boolean) {
    setSelectedStatuses((current) =>
      checked
        ? [...current, status]
        : current.filter((value) => value !== status),
    );
    setPage(1);
  }

  function updateDate(
    event: ChangeEvent<HTMLInputElement>,
    setter: (value: string) => void,
  ) {
    setter(formatDateInput(event.currentTarget.value));
    setPage(1);
  }

  function clearFilters() {
    setSearch("");
    setDebouncedSearch("");
    setSelectedStatuses([]);
    setCreatedFrom("");
    setCreatedTo("");
    setSortBy("createdAt");
    setSortDirection("desc");
    setPage(1);
  }

  const hasFilters =
    search.trim().length > 0 ||
    selectedStatuses.length > 0 ||
    createdFrom.length > 0 ||
    createdTo.length > 0;

  function requestStartWork(item: ServiceOrderListItem) {
    if (item.status !== "CREATED" || pendingStartWork) return;
    setStartWorkError(null);
    setStartWorkNotice(null);
    setPendingStartWork({
      orderId: item.id,
      displayNumber: item.displayNumber,
      idempotencyKey: crypto.randomUUID(),
    });
  }

  async function confirmStartWork(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (!pendingStartWork || startWorkSaving) return false;
    setStartWorkSaving(true);
    setStartWorkError(null);
    try {
      const response = await startServiceOrderWork(
        pendingStartWork.orderId,
        credentials,
        pendingStartWork.idempotencyKey,
      );
      setStartWorkNotice(
        `Service order #${response.displayNumber} started by ${response.updatedBy.name}.`,
      );
      setPendingStartWork(null);
      setRefreshVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setStartWorkError(
        cause instanceof Error
          ? cause.message
          : "Service order work could not be started.",
      );
      return false;
    } finally {
      setStartWorkSaving(false);
    }
  }

  function cancelStartWork() {
    if (startWorkSaving) return;
    setPendingStartWork(null);
    setStartWorkError(null);
  }

  return (
    <section className="service-order-list" aria-label="Service orders">
      <div className="service-order-create-toggle">
        <button
          type="button"
          onClick={() => setShowCreate((value) => !value)}
          aria-expanded={showCreate}
        >
          {showCreate ? "Close booking form" : "Create service order"}
        </button>
      </div>
      {showCreate && (
        <CreateServiceOrder
          onCreated={(displayNumber) => {
            setShowCreate(false);
            setStartWorkNotice(
              `Service order #${displayNumber} created successfully.`,
            );
            setRefreshVersion((value) => value + 1);
          }}
        />
      )}
      <div className="service-order-filter-panel">
        <button
          className="secondary service-order-filter-toggle"
          type="button"
          aria-expanded={filtersOpen}
          aria-controls="service-order-filter-content"
          onClick={() => setFiltersOpen((value) => !value)}
        >
          {filtersOpen ? "Hide filters" : "Filters"}
          {hasFilters ? " (active)" : ""}
        </button>
        {filtersOpen && (
          <div
            id="service-order-filter-content"
            className="service-order-filter-content"
          >
            <div className="service-order-list-toolbar">
              <label className="auth-field service-order-search">
                Search service orders
                <input
                  type="search"
                  value={search}
                  placeholder="Order number, customer, phone, email or device"
                  onChange={(event) => {
                    setSearch(event.currentTarget.value);
                    setPage(1);
                  }}
                />
              </label>
              <label className="auth-field">
                Created from
                <input
                  type="text"
                  inputMode="numeric"
                  autoComplete="off"
                  maxLength={10}
                  placeholder="dd/mm/yyyy"
                  value={createdFrom}
                  onChange={(event) => updateDate(event, setCreatedFrom)}
                  aria-describedby="service-order-date-format"
                />
              </label>
              <label className="auth-field">
                Created to
                <input
                  type="text"
                  inputMode="numeric"
                  autoComplete="off"
                  maxLength={10}
                  placeholder="dd/mm/yyyy"
                  value={createdTo}
                  onChange={(event) => updateDate(event, setCreatedTo)}
                  aria-describedby="service-order-date-format"
                />
              </label>
            </div>

            <div className="service-order-list-controls">
              <fieldset className="service-order-status-filters">
                <legend>Filter by status</legend>
                {statuses.map((status) => (
                  <label key={status}>
                    <input
                      type="checkbox"
                      checked={selectedStatuses.includes(status)}
                      onChange={(event) =>
                        updateStatus(status, event.currentTarget.checked)
                      }
                    />
                    {formatStatus(status)}
                  </label>
                ))}
              </fieldset>

              <div className="service-order-sort">
                <label className="auth-field">
                  Sort by
                  <select
                    value={sortBy}
                    onChange={(event) => {
                      setSortBy(event.currentTarget.value as typeof sortBy);
                      setPage(1);
                    }}
                  >
                    <option value="createdAt">Created date</option>
                    <option value="displayNumber">Order number</option>
                  </select>
                </label>
                <label className="auth-field">
                  Direction
                  <select
                    value={sortDirection}
                    onChange={(event) => {
                      setSortDirection(
                        event.currentTarget.value as typeof sortDirection,
                      );
                      setPage(1);
                    }}
                  >
                    <option value="desc">Descending</option>
                    <option value="asc">Ascending</option>
                  </select>
                </label>
                <button
                  className="secondary"
                  type="button"
                  onClick={clearFilters}
                  disabled={
                    !hasFilters &&
                    sortBy === "createdAt" &&
                    sortDirection === "desc"
                  }
                >
                  Clear filters
                </button>
              </div>
            </div>
            <p
              id="service-order-date-format"
              className="service-order-date-help"
            >
              Date format: dd/mm/yyyy
            </p>
          </div>
        )}
      </div>

      {error && (
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
      )}
      {startWorkNotice && (
        <p className="service-order-list-notice" role="status">
          {startWorkNotice}
        </p>
      )}

      <div className="service-order-list-results" aria-busy={loading}>
        <div className="service-order-list-summary" aria-live="polite">
          {loading
            ? "Loading service orders…"
            : `${result?.totalItems ?? 0} service order(s) found`}
        </div>

        {!loading && !error && result?.items.length === 0 && (
          <p className="service-order-list-empty">No service orders found.</p>
        )}

        {result && result.items.length > 0 && (
          <div className="service-order-table-scroll">
            <table className="service-order-table">
              <thead>
                <tr>
                  <th scope="col">Order</th>
                  <th scope="col">Status</th>
                  <th scope="col">Outcome</th>
                  <th scope="col">Created</th>
                  <th scope="col">Customer</th>
                  <th scope="col">Contact</th>
                  <th scope="col">Device</th>
                  <th scope="col">Balance due</th>
                  <th scope="col">Actions</th>
                </tr>
              </thead>
              <tbody>
                {result.items.map((item) => (
                  <ServiceOrderRow
                    key={item.id}
                    item={item}
                    onStartWork={requestStartWork}
                    startWorkDisabled={pendingStartWork !== null || loading}
                  />
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <nav
        className="service-order-pagination"
        aria-label="Service order pages"
      >
        <button
          className="secondary"
          type="button"
          disabled={loading || page <= 1}
          onClick={() => setPage((current) => Math.max(1, current - 1))}
        >
          Previous
        </button>
        <span>
          Page {page} of {Math.max(result?.totalPages ?? 0, 1)}
        </span>
        <button
          className="secondary"
          type="button"
          disabled={loading || page >= (result?.totalPages ?? 0)}
          onClick={() => setPage((current) => current + 1)}
        >
          Next
        </button>
      </nav>
      <ManagerCredentialsDialog
        open={pendingStartWork !== null}
        busy={startWorkSaving}
        error={startWorkError}
        credentialRole="Employee"
        onCancel={cancelStartWork}
        onSubmit={confirmStartWork}
      />
    </section>
  );
}

function ServiceOrderRow({
  item,
  onStartWork,
  startWorkDisabled,
}: {
  item: ServiceOrderListItem;
  onStartWork: (item: ServiceOrderListItem) => void;
  startWorkDisabled: boolean;
}) {
  const [financialDetailsOpen, setFinancialDetailsOpen] = useState(false);
  const financialDetailsId = `service-order-financial-${item.id}`;

  return (
    <>
      <tr>
        <td className="service-order-number">#{item.displayNumber}</td>
        <td>
          <span className="service-order-status">
            {formatStatus(item.status)}
          </span>
        </td>
        <td>
          {item.technicalOutcome ? formatStatus(item.technicalOutcome) : "—"}
        </td>
        <td>{formatDate(item.createdAtUtc)}</td>
        <td>
          <strong>{item.customer.name}</strong>
          {item.customer.email && <span>{item.customer.email}</span>}
        </td>
        <td>{item.customer.phone}</td>
        <td>
          <strong>
            {item.device.brand} {item.device.model}
          </strong>
          <span>SN: {item.device.serialNumber}</span>
        </td>
        <td className="service-order-balance">
          {moneyFormatter.format(item.balanceDue)}
        </td>
        <td className="service-order-actions">
          {item.status === "CREATED" && (
            <button
              className="secondary"
              type="button"
              onClick={() => onStartWork(item)}
              disabled={startWorkDisabled}
            >
              Start work
            </button>
          )}
          <button
            className="secondary"
            type="button"
            aria-expanded={financialDetailsOpen}
            aria-controls={financialDetailsId}
            onClick={() => setFinancialDetailsOpen((value) => !value)}
          >
            {financialDetailsOpen
              ? "Hide financial details"
              : "Financial details"}
          </button>
        </td>
      </tr>
      {financialDetailsOpen && (
        <tr>
          <td colSpan={9}>
            <div id={financialDetailsId}>
              <ServiceOrderFinancialDetailsPanel serviceOrderId={item.id} />
            </div>
          </td>
        </tr>
      )}
    </>
  );
}

function formatStatus(status: string): string {
  return status
    .toLocaleLowerCase("en-IE")
    .split("_")
    .map((part) => part.charAt(0).toLocaleUpperCase("en-IE") + part.slice(1))
    .join(" ");
}

function formatDate(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : dateTimeFormatter.format(date);
}

function formatDateInput(value: string): string {
  const digits = value.replace(/\D/g, "").slice(0, 8);
  if (digits.length <= 2) return digits;
  if (digits.length <= 4) return digits.slice(0, 2) + "/" + digits.slice(2);
  return digits.slice(0, 2) + "/" + digits.slice(2, 4) + "/" + digits.slice(4);
}

function parseDateInput(value: string): string | null {
  const match = /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(value);
  if (!match) return null;
  const day = Number(match[1]);
  const month = Number(match[2]);
  const year = Number(match[3]);
  const date = new Date(year, month - 1, day);
  if (
    date.getFullYear() !== year ||
    date.getMonth() !== month - 1 ||
    date.getDate() !== day
  ) {
    return null;
  }
  return match[3] + "-" + match[2] + "-" + match[1];
}

function localDateStartUtc(value: string): string {
  const [year, month, day] = value.split("-").map(Number);
  return new Date(year!, month! - 1, day!, 0, 0, 0, 0).toISOString();
}

function nextLocalDateStartUtc(value: string): string {
  const [year, month, day] = value.split("-").map(Number);
  return new Date(year!, month! - 1, day! + 1, 0, 0, 0, 0).toISOString();
}
