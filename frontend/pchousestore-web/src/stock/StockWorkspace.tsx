import { useEffect, useState } from "react";
import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

type Balance = {
  productId: string;
  productName: string;
  sku: string | null;
  quantityOnHand: number;
  quantityReserved: number;
  quantityAvailable: number;
  reservationDeficit: number;
};

type ReservationLine = {
  reservationLineId: string;
  productId: string;
  productName: string;
  sku: string | null;
  sourceType: string;
  sourceReference: string;
  reservationStatus: string;
  createdAtUtc: string;
  quantityRequested: number;
  quantityReserved: number;
  quantityConsumed: number;
  quantityReversed: number;
  quantityReleased: number;
  remainingReserved: number;
  refurbishedUnitId: string | null;
  refurbishedAssetCode: string | null;
};

type Movement = {
  movementId: string;
  occurredAtUtc: string;
  productId: string;
  productName: string;
  sku: string | null;
  movementKind: string;
  quantityDelta: number;
  employeeCode: string;
  reason: string;
  reservationLineId: string | null;
  saleId: string | null;
  saleItemId: string | null;
  stockReturnLineId: string | null;
};

type MovementPage = {
  items: Movement[];
  page: number;
  pageSize: number;
  totalCount: number;
  hasMore: boolean;
};

const dateTimeFormatter = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});

async function requestJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");
  const response = await fetch(`${apiBaseUrl}${path}`, {
    headers: { Authorization: `Bearer ${token}` },
    signal,
  });
  if (!response.ok) {
    let message = `Stock data could not be loaded (HTTP ${response.status}).`;
    try {
      const body = (await response.json()) as { message?: string };
      if (body.message) message = body.message;
    } catch {
      // Keep the HTTP fallback message when the response is not JSON.
    }
    throw new Error(message);
  }
  return (await response.json()) as T;
}

function formatDate(value: string) {
  return dateTimeFormatter.format(new Date(value));
}

export default function StockWorkspace() {
  const [balances, setBalances] = useState<Balance[]>([]);
  const [reservations, setReservations] = useState<ReservationLine[]>([]);
  const [movements, setMovements] = useState<MovementPage | null>(null);
  const [balanceSearch, setBalanceSearch] = useState("");
  const [movementKind, setMovementKind] = useState("");
  const [movementProductId, setMovementProductId] = useState("");
  const [fromDate, setFromDate] = useState("");
  const [toDate, setToDate] = useState("");
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    const search = new URLSearchParams();
    if (balanceSearch.trim()) search.set("search", balanceSearch.trim());
    const balancePath = `/api/v1/stock/inventory-balances${search.size ? `?${search.toString()}` : ""}`;
    const movementQuery = new URLSearchParams({
      page: String(page),
      pageSize: "25",
    });
    if (movementKind) movementQuery.set("kind", movementKind);
    if (movementProductId) movementQuery.set("productId", movementProductId);
    if (fromDate) movementQuery.set("fromDate", fromDate);
    if (toDate) movementQuery.set("toDate", toDate);

    void Promise.all([
      requestJson<{ items: Balance[] }>(balancePath, controller.signal),
      requestJson<{ items: ReservationLine[] }>(
        "/api/v1/stock/reservations",
        controller.signal,
      ),
      requestJson<MovementPage>(
        `/api/v1/stock/movements?${movementQuery.toString()}`,
        controller.signal,
      ),
    ])
      .then(([balanceResult, reservationResult, movementResult]) => {
        setBalances(balanceResult.items);
        setReservations(reservationResult.items);
        setMovements(movementResult);
      })
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Stock workspace could not be loaded.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, [balanceSearch, movementKind, movementProductId, fromDate, toDate, page]);

  return (
    <section className="stock-workspace" aria-label="Stock workspace">
      {error && (
        <p className="stock-error" role="alert">
          {error}
        </p>
      )}

      <section className="stock-panel" aria-labelledby="stock-balances-title">
        <div className="stock-panel-heading">
          <div>
            <h2 id="stock-balances-title">Inventory balances</h2>
            <p>Quantity-tracked products for the active Shop.</p>
          </div>
          <label className="stock-search">
            <span>Search Product</span>
            <input
              type="search"
              value={balanceSearch}
              placeholder="Product name or SKU"
              onChange={(event) => setBalanceSearch(event.currentTarget.value)}
            />
          </label>
        </div>
        {loading && balances.length === 0 ? (
          <p className="stock-empty" aria-live="polite">
            Loading inventory balances…
          </p>
        ) : balances.length === 0 ? (
          <p className="stock-empty">No quantity-tracked Products found.</p>
        ) : (
          <div className="stock-table-wrap">
            <table className="stock-table">
              <thead>
                <tr>
                  <th>Product</th>
                  <th>SKU</th>
                  <th>On hand</th>
                  <th>Reserved</th>
                  <th>Available</th>
                  <th>Reservation deficit</th>
                </tr>
              </thead>
              <tbody>
                {balances.map((item) => (
                  <tr key={item.productId}>
                    <td>{item.productName}</td>
                    <td>{item.sku ?? "—"}</td>
                    <td>{item.quantityOnHand}</td>
                    <td>{item.quantityReserved}</td>
                    <td>{item.quantityAvailable}</td>
                    <td>
                      {item.reservationDeficit > 0
                        ? item.reservationDeficit
                        : "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section
        className="stock-panel"
        aria-labelledby="stock-reservations-title"
      >
        <div className="stock-panel-heading">
          <div>
            <h2 id="stock-reservations-title">Reservations</h2>
            <p>
              Active and completed reservation lines, including their lifecycle
              quantities.
            </p>
          </div>
          <span className="stock-count">{reservations.length} line(s)</span>
        </div>
        {loading && reservations.length === 0 ? (
          <p className="stock-empty" aria-live="polite">
            Loading reservations…
          </p>
        ) : reservations.length === 0 ? (
          <p className="stock-empty">No reservation history for this Shop.</p>
        ) : (
          <div className="stock-table-wrap">
            <table className="stock-table">
              <thead>
                <tr>
                  <th>Product</th>
                  <th>Source</th>
                  <th>Status</th>
                  <th>Requested</th>
                  <th>Reserved</th>
                  <th>Consumed</th>
                  <th>Reversed</th>
                  <th>Released</th>
                  <th>Remaining</th>
                  <th>Created</th>
                </tr>
              </thead>
              <tbody>
                {reservations.map((item) => (
                  <tr key={item.reservationLineId}>
                    <td>
                      {item.productName}
                      {item.refurbishedAssetCode && (
                        <span className="form-help">
                          Asset {item.refurbishedAssetCode}
                        </span>
                      )}
                    </td>
                    <td>{item.sourceReference}</td>
                    <td>{item.reservationStatus}</td>
                    <td>{item.quantityRequested}</td>
                    <td>{item.quantityReserved}</td>
                    <td>{item.quantityConsumed}</td>
                    <td>{item.quantityReversed}</td>
                    <td>{item.quantityReleased}</td>
                    <td>{item.remainingReserved}</td>
                    <td>{formatDate(item.createdAtUtc)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="stock-panel" aria-labelledby="stock-movements-title">
        <div className="stock-panel-heading">
          <div>
            <h2 id="stock-movements-title">Movement history</h2>
            <p>Immutable inventory movements, newest first.</p>
          </div>
          <span className="stock-count">
            {movements?.totalCount ?? 0} movement(s)
          </span>
        </div>
        <div className="stock-filters">
          <label>
            <span>Product</span>
            <select
              value={movementProductId}
              onChange={(event) => {
                setPage(1);
                setMovementProductId(event.currentTarget.value);
              }}
            >
              <option value="">All Products</option>
              {balances.map((item) => (
                <option key={item.productId} value={item.productId}>
                  {item.productName} {item.sku ? `(${item.sku})` : ""}
                </option>
              ))}
            </select>
          </label>
          <label>
            <span>Movement type</span>
            <select
              value={movementKind}
              onChange={(event) => {
                setPage(1);
                setMovementKind(event.currentTarget.value);
              }}
            >
              <option value="">All types</option>
              <option value="RECEIPT">Receipt</option>
              <option value="ADJUSTMENT_IN">Adjustment in</option>
              <option value="ADJUSTMENT_OUT">Adjustment out</option>
              <option value="SERVICE_CONSUMPTION">Service consumption</option>
              <option value="SERVICE_CONSUMPTION_REVERSAL">
                Service reversal
              </option>
              <option value="SALE_CONSUMPTION">Sale consumption</option>
              <option value="RETURN_IN">Return in</option>
            </select>
          </label>
          <label>
            <span>From date</span>
            <input
              type="date"
              value={fromDate}
              onChange={(event) => {
                setPage(1);
                setFromDate(event.currentTarget.value);
              }}
            />
          </label>
          <label>
            <span>To date</span>
            <input
              type="date"
              value={toDate}
              onChange={(event) => {
                setPage(1);
                setToDate(event.currentTarget.value);
              }}
            />
          </label>
          <button
            type="button"
            className="secondary"
            onClick={() => {
              setPage(1);
              setMovementProductId("");
              setMovementKind("");
              setFromDate("");
              setToDate("");
            }}
          >
            Clear filters
          </button>
        </div>
        {loading && !movements ? (
          <p className="stock-empty" aria-live="polite">
            Loading movement history…
          </p>
        ) : !movements || movements.items.length === 0 ? (
          <p className="stock-empty">No movements match these filters.</p>
        ) : (
          <>
            <div className="stock-table-wrap">
              <table className="stock-table">
                <thead>
                  <tr>
                    <th>Occurred</th>
                    <th>Product</th>
                    <th>Movement</th>
                    <th>Delta</th>
                    <th>Employee</th>
                    <th>Reason</th>
                    <th>Source references</th>
                  </tr>
                </thead>
                <tbody>
                  {movements.items.map((item) => (
                    <tr key={item.movementId}>
                      <td>{formatDate(item.occurredAtUtc)}</td>
                      <td>{item.productName}</td>
                      <td>{item.movementKind}</td>
                      <td>
                        {item.quantityDelta > 0
                          ? `+${item.quantityDelta}`
                          : item.quantityDelta}
                      </td>
                      <td>{item.employeeCode}</td>
                      <td>{item.reason}</td>
                      <td>
                        {[
                          item.saleId && `Sale ${item.saleId}`,
                          item.saleItemId && `Item ${item.saleItemId}`,
                          item.reservationLineId &&
                            `Reservation ${item.reservationLineId}`,
                          item.stockReturnLineId &&
                            `Return ${item.stockReturnLineId}`,
                        ]
                          .filter(Boolean)
                          .join(" · ") || "—"}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="stock-pagination">
              <span>
                Page {movements.page} · {movements.totalCount} total
              </span>
              <div>
                <button
                  type="button"
                  className="secondary"
                  disabled={page <= 1 || loading}
                  onClick={() => setPage((value) => Math.max(1, value - 1))}
                >
                  Previous
                </button>
                <button
                  type="button"
                  disabled={!movements.hasMore || loading}
                  onClick={() => setPage((value) => value + 1)}
                >
                  Next
                </button>
              </div>
            </div>
          </>
        )}
      </section>
    </section>
  );
}
