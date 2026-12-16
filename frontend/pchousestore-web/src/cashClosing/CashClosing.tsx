import { useCallback, useEffect, useMemo, useState } from "react";
import type { FormEvent } from "react";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import {
  closeDailyClosing,
  createDailyClosingCorrection,
  getCurrentDailyClosing,
  openDailyClosing,
  recordCashMovement,
  type DailyClosing,
} from "./cashClosingApi";

const denominations = [
  500, 200, 100, 50, 20, 10, 5, 2, 1, 0.5, 0.2, 0.1, 0.05, 0.02, 0.01,
];
type ProtectedAction = "open" | "movement" | "close" | "correction";
const euro = new Intl.NumberFormat("en-IE", {
  style: "currency",
  currency: "EUR",
});

export default function CashClosing() {
  const [closing, setClosing] = useState<DailyClosing | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [dialogOpen, setDialogOpen] = useState(false);
  const [credentialRole, setCredentialRole] = useState<
    "Manager or Admin" | "Employee"
  >("Manager or Admin");
  const [pendingAction, setPendingAction] = useState<ProtectedAction | null>(
    null,
  );
  const [openingFloat, setOpeningFloat] = useState("0.00");
  const [movementType, setMovementType] = useState<
    "CASH_IN" | "CASH_OUT" | "SAFE_DROP"
  >("CASH_IN");
  const [movementAmount, setMovementAmount] = useState("");
  const [movementReason, setMovementReason] = useState("");
  const [varianceReason, setVarianceReason] = useState("");
  const [quantities, setQuantities] = useState<Record<string, string>>({});
  const [correctionAmount, setCorrectionAmount] = useState("");
  const [correctionReason, setCorrectionReason] = useState("");

  const countedCash = useMemo(
    () =>
      denominations.reduce(
        (total, denomination) =>
          total +
          Math.round(denomination * 100) *
            Number(quantities[String(denomination)] || 0),
        0,
      ),
    [quantities],
  );

  const refresh = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setClosing(await getCurrentDailyClosing());
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The daily cash closing could not be loaded.",
      );
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  function beginAction(
    action: ProtectedAction,
    role: "Manager or Admin" | "Employee",
  ) {
    setError(null);
    setNotice(null);
    setPendingAction(action);
    setCredentialRole(role);
    setDialogOpen(true);
  }

  async function submitCredentials(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (!pendingAction || busy) return false;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      if (pendingAction === "open") {
        const result = await openDailyClosing(
          Number(openingFloat),
          credentials,
        );
        setClosing(result);
        setNotice("Cash drawer opened for " + result.businessDate + ".");
      } else if (pendingAction === "movement") {
        const result = await recordCashMovement(
          movementType,
          Number(movementAmount),
          movementReason.trim(),
          credentials,
        );
        await refresh();
        setNotice(
          movementType.replaceAll("_", " ") +
            " of " +
            euro.format(result.amount) +
            " recorded.",
        );
        setMovementAmount("");
        setMovementReason("");
      } else if (pendingAction === "close") {
        const cashCount = denominations
          .filter(
            (denomination) =>
              Number(quantities[String(denomination)] || 0) > 0,
          )
          .map((denomination) => ({
            denomination,
            quantity: Number(quantities[String(denomination)]),
          }));
        const result = await closeDailyClosing(
          cashCount,
          varianceReason.trim(),
          credentials,
        );
        setClosing(result);
        setNotice("Cash drawer closed for " + result.businessDate + ".");
      } else {
        if (!closing) return false;
        await createDailyClosingCorrection(
          closing.id,
          Number(correctionAmount),
          correctionReason.trim(),
          credentials,
        );
        await refresh();
        setNotice("Post-close correction recorded.");
        setCorrectionAmount("");
        setCorrectionReason("");
      }

      setDialogOpen(false);
      setPendingAction(null);
      return true;
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The cash operation could not be completed.",
      );
      return false;
    } finally {
      setBusy(false);
    }
  }

  function submitForm(
    event: FormEvent<HTMLFormElement>,
    action: ProtectedAction,
    role: "Manager or Admin" | "Employee",
  ) {
    event.preventDefault();
    beginAction(action, role);
  }

  const countedCashAmount = countedCash / 100;

  if (loading) {
    return <p className="auth-status">Loading daily cash closing…</p>;
  }

  return (
    <section className="sales-workspace" aria-label="Cash closing workspace">
      {error && (
        <p className="auth-error" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="auth-notice" role="status">
          {notice}
        </p>
      )}

      {!closing && (
        <section className="sales-panel">
          <div className="sales-panel-heading">
            <div>
              <h2>Open today's cash drawer</h2>
              <p>
                Record the physically counted opening float for this Shop's
                current business date.
              </p>
            </div>
          </div>
          <form
            className="sales-payment-fields"
            onSubmit={(event) => submitForm(event, "open", "Manager or Admin")}
          >
            <label className="auth-field">
              Opening float (€)
              <input
                type="number"
                min="0"
                step="0.01"
                required
                value={openingFloat}
                onChange={(event) => setOpeningFloat(event.target.value)}
              />
            </label>
            <div className="sales-total">
              <button type="submit" disabled={busy}>
                Open cash drawer
              </button>
            </div>
          </form>
        </section>
      )}

      {closing && (
        <>
          <section className="sales-panel">
            <div className="sales-panel-heading">
              <div>
                <h2>Daily cash drawer</h2>
                <p>
                  Business date {closing.businessDate} · {closing.status}
                </p>
              </div>
              <span className="sales-status">
                {closing.status === "OPEN" ? "Open" : "Closed"}
              </span>
            </div>
            <div className="sales-financial-summary">
              <div>
                <span>Opening float</span>
                <strong>{euro.format(closing.openingFloat)}</strong>
              </div>
              <div>
                <span>Expected cash</span>
                <strong>
                  {closing.expectedCash === null
                    ? "Calculated at close"
                    : euro.format(closing.expectedCash)}
                </strong>
              </div>
              <div>
                <span>Counted cash</span>
                <strong>
                  {closing.countedCash === null
                    ? "Not counted"
                    : euro.format(closing.countedCash)}
                </strong>
              </div>
            </div>
            {closing.status === "CLOSED" && (
              <div className="sales-financial-summary">
                <div>
                  <span>Cash variance</span>
                  <strong>
                    {closing.cashVariance === null
                      ? "—"
                      : euro.format(closing.cashVariance)}
                  </strong>
                </div>
                <div>
                  <span>Variance reason</span>
                  <strong>{closing.varianceReason || "None"}</strong>
                </div>
                <div>
                  <span>Closed at</span>
                  <strong>
                    {closing.closedAtUtc
                      ? new Date(closing.closedAtUtc).toLocaleString("en-IE")
                      : "—"}
                  </strong>
                </div>
              </div>
            )}
          </section>

          <section className="sales-panel">
            <div className="sales-panel-heading">
              <div>
                <h2>Electronic tender</h2>
                <p>
                  Settled non-cash receipts and refunds for this Shop business
                  date. These amounts do not affect physical drawer cash.
                </p>
              </div>
            </div>
            {closing.electronicTenderSummary.length === 0 ? (
              <p className="form-help">
                No settled electronic tender recorded.
              </p>
            ) : (
              <div className="sales-table-wrap">
                <table className="sales-table">
                  <thead>
                    <tr>
                      <th>Method</th>
                      <th>Received</th>
                      <th>Refunded</th>
                      <th>Net</th>
                      <th>Transactions</th>
                    </tr>
                  </thead>
                  <tbody>
                    {closing.electronicTenderSummary.map((item) => (
                      <tr key={item.paymentMethodCode}>
                        <td>
                          <strong>{item.displayName}</strong>
                          <span>{item.paymentMethodCode}</span>
                        </td>
                        <td>{euro.format(item.amountReceived)}</td>
                        <td>{euro.format(item.amountRefunded)}</td>
                        <td>{euro.format(item.netAmount)}</td>
                        <td>
                          {item.receiptTransactionCount} receipts /{" "}
                          {item.refundTransactionCount} refunds
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>

          {closing.status === "OPEN" && (
            <>
              <section className="sales-panel">
                <div className="sales-panel-heading">
                  <div>
                    <h2>Record cash movement</h2>
                    <p>
                      Use CASH_IN for additions, CASH_OUT for documented
                      payouts, and SAFE_DROP for cash removed from the drawer.
                    </p>
                  </div>
                </div>
                <form
                  className="sales-payment-fields"
                  onSubmit={(event) =>
                    submitForm(event, "movement", "Employee")
                  }
                >
                  <label className="auth-field">
                    Movement
                    <select
                      value={movementType}
                      onChange={(event) =>
                        setMovementType(
                          event.target.value as
                            "CASH_IN" | "CASH_OUT" | "SAFE_DROP",
                        )
                      }
                    >
                      <option value="CASH_IN">Cash in</option>
                      <option value="CASH_OUT">Cash out</option>
                      <option value="SAFE_DROP">Safe drop</option>
                    </select>
                  </label>
                  <label className="auth-field">
                    Amount (€)
                    <input
                      type="number"
                      min="0.01"
                      step="0.01"
                      required
                      value={movementAmount}
                      onChange={(event) =>
                        setMovementAmount(event.target.value)
                      }
                    />
                  </label>
                  <label className="auth-field">
                    Reason
                    <input
                      required
                      maxLength={2000}
                      value={movementReason}
                      onChange={(event) =>
                        setMovementReason(event.target.value)
                      }
                    />
                  </label>
                  <div className="sales-total">
                    <button type="submit" disabled={busy}>
                      Record movement
                    </button>
                  </div>
                </form>
              </section>

              <section className="sales-panel">
                <div className="sales-panel-heading">
                  <div>
                    <h2>Close cash drawer</h2>
                    <p>
                      Count the physical cash by denomination. A reason is
                      required if the count differs from expected cash.
                    </p>
                  </div>
                </div>
                <div className="sales-lines">
                  {denominations.map((denomination) => (
                    <label className="sales-quantity" key={denomination}>
                      {euro.format(denomination)}
                      <input
                        aria-label={"Quantity of " + euro.format(denomination)}
                        type="number"
                        min="0"
                        step="1"
                        value={quantities[String(denomination)] ?? ""}
                        onChange={(event) =>
                          setQuantities((current) => ({
                            ...current,
                            [String(denomination)]: event.target.value,
                          }))
                        }
                      />
                    </label>
                  ))}
                </div>
                <div className="sales-total">
                  <span>Counted total</span>
                  <strong>{euro.format(countedCashAmount)}</strong>
                </div>
                <form
                  className="sales-payment-fields"
                  onSubmit={(event) =>
                    submitForm(event, "close", "Manager or Admin")
                  }
                >
                  <label className="auth-field">
                    Variance reason (required when variance is non-zero)
                    <input
                      maxLength={2000}
                      value={varianceReason}
                      onChange={(event) =>
                        setVarianceReason(event.target.value)
                      }
                    />
                  </label>
                  <div className="sales-total">
                    <button type="submit" disabled={busy}>
                      Confirm daily close
                    </button>
                  </div>
                </form>
              </section>
            </>
          )}

          {closing.status === "CLOSED" && (
            <section className="sales-panel">
              <div className="sales-panel-heading">
                <div>
                  <h2>Post-close correction</h2>
                  <p>
                    Corrections are appended separately. The original close
                    snapshot is never rewritten.
                  </p>
                </div>
              </div>
              <form
                className="sales-payment-fields"
                onSubmit={(event) =>
                  submitForm(event, "correction", "Manager or Admin")
                }
              >
                <label className="auth-field">
                  Signed amount (€)
                  <input
                    type="number"
                    step="0.01"
                    min="-99999999999999999.99"
                    max="99999999999999999.99"
                    required
                    value={correctionAmount}
                    onChange={(event) =>
                        setCorrectionAmount(event.target.value)
                      }
                  />
                </label>
                <label className="auth-field">
                  Reason
                  <input
                    required
                    maxLength={2000}
                    value={correctionReason}
                    onChange={(event) =>
                        setCorrectionReason(event.target.value)
                      }
                  />
                </label>
                <div className="sales-total">
                  <button type="submit" disabled={busy}>
                    Add correction
                  </button>
                </div>
              </form>
              <h3>Correction history</h3>
              {closing.corrections.length === 0 ? (
                <p className="form-help">No post-close corrections recorded.</p>
              ) : (
                <div className="sales-lines">
                  {closing.corrections.map((correction) => (
                    <div className="sales-line" key={correction.id}>
                      <div>
                        <strong>{euro.format(correction.signedAmount)}</strong>
                        <span>{correction.reason}</span>
                      </div>
                      <span>
                        {new Date(correction.createdAtUtc).toLocaleString(
                          "en-IE",
                        )}
                      </span>
                      <span>Employee #{correction.employeeId}</span>
                    </div>
                  ))}
                </div>
              )}
            </section>
          )}
        </>
      )}

      <ManagerCredentialsDialog
        open={dialogOpen}
        busy={busy}
        error={error}
        credentialRole={credentialRole}
        onCancel={() => {
          setDialogOpen(false);
          setPendingAction(null);
          setError(null);
        }}
        onSubmit={submitCredentials}
      />
    </section>
  );
}
