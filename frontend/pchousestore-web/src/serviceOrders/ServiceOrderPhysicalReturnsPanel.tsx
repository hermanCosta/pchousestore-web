import { useEffect, useMemo, useRef, useState } from "react";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import {
  createStockReturn,
  inspectStockReturnLine,
  listStockReturnsForServiceOrder,
  type StockReturnDetails,
  type StockReturnDisposition,
} from "../sales/stockReturnsApi";
import type { ServiceOrderDetail } from "./serviceOrderDetailApi";

type Props = {
  detail: ServiceOrderDetail;
  onChanged: () => void;
};

type PendingAction =
  | { kind: "receive"; idempotencyKey: string }
  | {
      kind: "inspect";
      stockReturnId: string;
      lineId: string;
      quantityReceived: number;
      disposition: StockReturnDisposition;
      restockQuantity: number;
      idempotencyKey: string;
    };

export default function ServiceOrderPhysicalReturnsPanel({
  detail,
  onChanged,
}: Props) {
  const [returns, setReturns] = useState<StockReturnDetails[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [retryVersion, setRetryVersion] = useState(0);
  const [quantities, setQuantities] = useState<Record<string, number>>({});
  const [refundTransactionId, setRefundTransactionId] = useState("");
  const [notes, setNotes] = useState("");
  const [dispositions, setDispositions] = useState<
    Record<string, StockReturnDisposition>
  >({});
  const [restockQuantities, setRestockQuantities] = useState<
    Record<string, number>
  >({});
  const [pendingAction, setPendingAction] = useState<PendingAction | null>(
    null,
  );
  const inspectionKeys = useRef<Record<string, string>>({});

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError(null);
    setReturns([]);
    void listStockReturnsForServiceOrder(detail.id)
      .then((result) => {
        if (active) setReturns(result);
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(
            cause instanceof Error
              ? cause.message
              : "Physical returns could not be loaded.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [detail.id, retryVersion]);

  const settledRefunds = detail.financial.transactions.filter(
    (transaction) =>
      transaction.kind === "REFUND" && transaction.status === "SETTLED",
  );
  const canRegisterReturn =
    detail.status === "CANCELLED" ||
    (detail.technicalOutcome === "NOT_FIXED" &&
      ["NOT_FIXED", "PICKED"].includes(detail.status) &&
      settledRefunds.length > 0);

  const returnableLines = useMemo(() => {
    const consumedByItem = new Map<string, number>();
    for (const requirement of detail.parts.requirements) {
      const netConsumed = Math.max(0, requirement.consumedQuantity);
      consumedByItem.set(
        requirement.serviceOrderItemId,
        (consumedByItem.get(requirement.serviceOrderItemId) ?? 0) + netConsumed,
      );
    }

    const alreadyReturned = new Map<string, number>();
    for (const stockReturn of returns) {
      for (const line of stockReturn.lines) {
        alreadyReturned.set(
          line.sourceItemId,
          (alreadyReturned.get(line.sourceItemId) ?? 0) + line.quantityReceived,
        );
      }
    }

    return detail.items
      .filter((item) => item.itemType === "PRODUCT")
      .map((item) => ({
        id: item.id,
        name: item.nameSnapshot,
        maxQuantity: Math.max(
          0,
          (consumedByItem.get(item.id) ?? 0) -
            (alreadyReturned.get(item.id) ?? 0),
        ),
      }))
      .filter((item) => item.maxQuantity > 0);
  }, [detail.items, detail.parts.requirements, returns]);

  const showPanel = canRegisterReturn || returns.length > 0;
  const selectedRefundId =
    refundTransactionId ||
    (settledRefunds.length === 1 ? settledRefunds[0]!.id : "");

  function requestReceive() {
    const selectedLines = returnableLines
      .map((line) => ({
        sourceItemId: line.id,
        quantity: quantities[line.id] ?? 0,
      }))
      .filter((line) => line.quantity > 0);
    if (selectedLines.length === 0) {
      setError("Select at least one consumed Product quantity to return.");
      return;
    }
    if (detail.status !== "CANCELLED" && !selectedRefundId) {
      setError("Select the settled refund linked to this Service Order.");
      return;
    }
    setError(null);
    setNotice(null);
    setPendingAction({
      kind: "receive",
      idempotencyKey: crypto.randomUUID(),
    });
  }

  function requestInspection(stockReturn: StockReturnDetails, lineId: string) {
    const line = stockReturn.lines.find((item) => item.id === lineId);
    if (!line || line.inspectionStatus !== "PENDING_INSPECTION") return;
    const disposition = dispositions[lineId] ?? "RESTOCK";
    const restockQuantity = restockQuantities[lineId] ?? line.quantityReceived;
    if (
      disposition === "RESTOCK" &&
      (!Number.isSafeInteger(restockQuantity) ||
        restockQuantity <= 0 ||
        restockQuantity > line.quantityReceived)
    ) {
      setError(
        "Restock quantity must be a positive whole number not exceeding the received quantity.",
      );
      return;
    }

    const identity = JSON.stringify([
      stockReturn.id,
      lineId,
      disposition,
      disposition === "RESTOCK" ? restockQuantity : null,
    ]);
    inspectionKeys.current[identity] ??= crypto.randomUUID();
    setError(null);
    setNotice(null);
    setPendingAction({
      kind: "inspect",
      stockReturnId: stockReturn.id,
      lineId,
      quantityReceived: line.quantityReceived,
      disposition,
      restockQuantity,
      idempotencyKey: inspectionKeys.current[identity]!,
    });
  }

  async function confirmAction(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (!pendingAction || busy) return false;
    setBusy(true);
    setError(null);
    try {
      if (pendingAction.kind === "receive") {
        const selectedLines = returnableLines
          .map((line) => ({
            sourceItemId: line.id,
            quantity: quantities[line.id] ?? 0,
          }))
          .filter((line) => line.quantity > 0);
        const result = await createStockReturn(
          {
            serviceOrderId: detail.id,
            refundPaymentTransactionId: selectedRefundId || null,
            lines: selectedLines,
            notes: notes.trim() || null,
          },
          credentials,
          pendingAction.idempotencyKey,
        );
        setNotes("");
        setQuantities({});
        setNotice(
          `Physical return #${result.id} received. Items are pending inspection and have not increased sellable stock.`,
        );
      } else {
        await inspectStockReturnLine(
          pendingAction.stockReturnId,
          pendingAction.lineId,
          pendingAction.disposition,
          credentials,
          pendingAction.idempotencyKey,
          pendingAction.disposition === "RESTOCK"
            ? pendingAction.restockQuantity
            : undefined,
        );
        setNotice(
          pendingAction.disposition === "RESTOCK"
            ? "Return line inspected and accepted for restocking."
            : `Return line inspected and marked ${pendingAction.disposition.toLowerCase()}.`,
        );
      }
      setPendingAction(null);
      setRetryVersion((value) => value + 1);
      onChanged();
      return true;
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The physical return operation could not be completed.",
      );
      return false;
    } finally {
      setBusy(false);
    }
  }

  if (!showPanel && !loading && !error) return null;

  return (
    <section
      className="service-order-detail-section"
      aria-label="Physical stock returns"
    >
      <h4>Physical stock returns</h4>
      {loading && <p>Loading physical returns…</p>}
      {error && (
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="service-order-list-notice" role="status">
          {notice}
        </p>
      )}
      {error && (
        <button
          className="secondary"
          type="button"
          onClick={() => setRetryVersion((value) => value + 1)}
        >
          Retry loading returns
        </button>
      )}

      {canRegisterReturn && !loading && (
        <form
          className="auth-form"
          onSubmit={(event) => {
            event.preventDefault();
            requestReceive();
          }}
        >
          <p className="form-help">
            Only previously consumed Product quantities can be selected.
            Physical receipt does not increase sellable stock until inspection.
          </p>
          {returnableLines.length === 0 ? (
            <p>No consumed Product quantity remains eligible for return.</p>
          ) : (
            returnableLines.map((line) => (
              <label className="auth-field" key={line.id}>
                Return quantity for {line.name} (available: {line.maxQuantity})
                <input
                  type="number"
                  min={0}
                  max={line.maxQuantity}
                  step={1}
                  value={quantities[line.id] ?? 0}
                  onChange={(event) => {
                    const value = Number(event.currentTarget.value);
                    setQuantities((current) => ({
                      ...current,
                      [line.id]: value,
                    }));
                  }}
                />
              </label>
            ))
          )}
          {settledRefunds.length > 1 && (
            <label className="auth-field">
              Settled refund
              <select
                value={refundTransactionId}
                onChange={(event) =>
                  setRefundTransactionId(event.currentTarget.value)
                }
                required={detail.status !== "CANCELLED"}
              >
                <option value="">No linked refund</option>
                {settledRefunds.map((refund) => (
                  <option key={refund.id} value={refund.id}>
                    Refund #{refund.id} · {refund.amountApplied.toFixed(2)}{" "}
                    {refund.currencyCode}
                  </option>
                ))}
              </select>
            </label>
          )}
          {settledRefunds.length === 1 && (
            <p className="form-help">
              Linked settled refund: #{settledRefunds[0]!.id}.
            </p>
          )}
          <label className="auth-field">
            Return notes
            <textarea
              rows={2}
              maxLength={2000}
              value={notes}
              onChange={(event) => setNotes(event.currentTarget.value)}
            />
          </label>
          <div className="dialog-actions">
            <button
              type="submit"
              disabled={
                busy ||
                returnableLines.length === 0 ||
                !returnableLines.some((line) => (quantities[line.id] ?? 0) > 0)
              }
            >
              Receive physical return
            </button>
          </div>
        </form>
      )}

      {returns.map((stockReturn) => (
        <section
          className="service-order-detail-section"
          key={stockReturn.id}
          aria-label={`Physical return ${stockReturn.id}`}
        >
          <h5>
            Return #{stockReturn.id} · {stockReturn.status}
          </h5>
          <p>
            Received {formatDate(stockReturn.returnedAtUtc)}
            {stockReturn.notes ? ` · ${stockReturn.notes}` : ""}
          </p>
          {stockReturn.lines.map((line) => (
            <div className="service-order-detail-list" key={line.id}>
              <div>
                <strong>Return line #{line.id}</strong>
                <span>
                  Qty {line.quantityReceived} · {line.inspectionStatus}
                  {line.disposition ? ` · ${line.disposition}` : ""}
                </span>
              </div>
              {line.inspectionStatus === "PENDING_INSPECTION" && (
                <div className="auth-form">
                  <label className="auth-field">
                    Disposition
                    <select
                      value={dispositions[line.id] ?? "RESTOCK"}
                      onChange={(event) => {
                        const value = event.currentTarget
                          .value as StockReturnDisposition;
                        setDispositions((current) => ({
                          ...current,
                          [line.id]: value,
                        }));
                      }}
                    >
                      <option value="RESTOCK">Restock</option>
                      <option value="QUARANTINE">Quarantine</option>
                      <option value="DISPOSE">Dispose</option>
                    </select>
                  </label>
                  {(dispositions[line.id] ?? "RESTOCK") === "RESTOCK" && (
                    <label className="auth-field">
                      Restock quantity
                      <input
                        type="number"
                        min={1}
                        max={line.quantityReceived}
                        step={1}
                        value={
                          restockQuantities[line.id] ?? line.quantityReceived
                        }
                        onChange={(event) => {
                          const value = Number(event.currentTarget.value);
                          setRestockQuantities((current) => ({
                            ...current,
                            [line.id]: value,
                          }));
                        }}
                      />
                    </label>
                  )}
                  <button
                    type="button"
                    className="secondary"
                    disabled={busy}
                    onClick={() => requestInspection(stockReturn, line.id)}
                  >
                    Inspect returned quantity
                  </button>
                </div>
              )}
            </div>
          ))}
        </section>
      ))}

      <ManagerCredentialsDialog
        open={pendingAction !== null}
        busy={busy}
        error={error}
        credentialRole="Employee"
        onCancel={() => {
          if (busy) return;
          setPendingAction(null);
          setError(null);
        }}
        onSubmit={confirmAction}
      />
    </section>
  );
}

function formatDate(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return new Intl.DateTimeFormat("en-IE", {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(date);
}
