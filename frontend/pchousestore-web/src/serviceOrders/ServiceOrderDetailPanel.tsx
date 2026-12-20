import { useEffect, useState } from "react";
import ServiceOrderFinancialDetailsPanel from "./ServiceOrderFinancialDetailsPanel";
import ServiceOrderHistoryTimeline from "./ServiceOrderHistoryTimeline";
import {
  getServiceOrderDetail,
  type ServiceOrderDetail,
} from "./serviceOrderDetailApi";

type Props = {
  serviceOrderId: string;
};

const dateFormatter = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});

export default function ServiceOrderDetailPanel({ serviceOrderId }: Props) {
  const [detail, setDetail] = useState<ServiceOrderDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [retryVersion, setRetryVersion] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);

    void getServiceOrderDetail(serviceOrderId, { signal: controller.signal })
      .then(setDetail)
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Service order details could not be retrieved.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });

    return () => controller.abort();
  }, [serviceOrderId, retryVersion]);

  async function loadMoreHistory() {
    if (!detail?.history.nextCursor || loadingMore) return;
    setLoadingMore(true);
    setError(null);
    try {
      const next = await getServiceOrderDetail(serviceOrderId, {
        historyCursor: detail.history.nextCursor,
      });
      setDetail((current) =>
        current
          ? {
              ...next,
              history: {
                items: [...current.history.items, ...next.history.items],
                nextCursor: next.history.nextCursor,
              },
            }
          : next,
      );
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The next History page could not be retrieved.",
      );
    } finally {
      setLoadingMore(false);
    }
  }

  if (loading) {
    return (
      <section className="service-order-detail" aria-busy="true">
        <p>Loading service order details…</p>
      </section>
    );
  }

  if (error && !detail) {
    return (
      <section className="service-order-detail">
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
        <button
          className="secondary"
          type="button"
          onClick={() => setRetryVersion((value) => value + 1)}
        >
          Retry
        </button>
      </section>
    );
  }

  if (!detail) return null;

  const money = (amount: number) =>
    new Intl.NumberFormat("en-IE", {
      style: "currency",
      currency: detail.currencyCode,
    }).format(amount);

  return (
    <section
      className="service-order-detail"
      aria-label={`Service order #${detail.displayNumber} details`}
    >
      <header className="service-order-detail-heading">
        <div>
          <h3>Service order #{detail.displayNumber}</h3>
          <p>
            {formatLabel(detail.status)} · Created{" "}
            {formatDate(detail.createdAtUtc)}
          </p>
        </div>
        {detail.pickedAtUtc && (
          <span>Picked up {formatDate(detail.pickedAtUtc)}</span>
        )}
      </header>

      {error && (
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
      )}

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-customer-${detail.id}`}
      >
        <h4 id={`service-order-customer-${detail.id}`}>Customer and device</h4>
        <div className="service-order-detail-grid">
          <div>
            <strong>{detail.customer.displayName}</strong>
            <span>{detail.customer.phone}</span>
            {detail.customer.email && <span>{detail.customer.email}</span>}
          </div>
          <div>
            <strong>
              {detail.device.brand} {detail.device.model}
            </strong>
            <span>Serial number: {detail.device.serialNumber}</span>
            {detail.badSector !== null && (
              <span>Bad sector: {detail.badSector}</span>
            )}
          </div>
        </div>
      </section>

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-items-${detail.id}`}
      >
        <h4 id={`service-order-items-${detail.id}`}>Items and faults</h4>
        {detail.items.length === 0 ? (
          <p>No active items.</p>
        ) : (
          <ul className="service-order-detail-list">
            {detail.items.map((item) => (
              <li key={item.id}>
                <div>
                  <strong>{item.nameSnapshot}</strong>
                  {item.descriptionSnapshot && (
                    <span>{item.descriptionSnapshot}</span>
                  )}
                  <small>
                    {item.quantity} × {money(item.unitPrice)} ·{" "}
                    {formatLabel(item.itemType)}
                  </small>
                </div>
                <strong>{money(item.lineTotal)}</strong>
              </li>
            ))}
          </ul>
        )}
        {detail.faults.length > 0 && (
          <ul className="service-order-detail-faults">
            {detail.faults.map((fault) => (
              <li key={fault.id}>{fault.descriptionSnapshot}</li>
            ))}
          </ul>
        )}
        {detail.technicalOutcome && (
          <p>Technical outcome: {formatLabel(detail.technicalOutcome)}</p>
        )}
      </section>

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-parts-${detail.id}`}
      >
        <h4 id={`service-order-parts-${detail.id}`}>Parts and stock</h4>
        {detail.parts.requirements.length === 0 ? (
          <p>No part requirements recorded.</p>
        ) : (
          <ul className="service-order-detail-list">
            {detail.parts.requirements.map((part) => (
              <li key={part.requirementId}>
                <div>
                  <strong>{part.productName}</strong>
                  <span>
                    Status: {formatLabel(part.status)}
                    {part.blocksWork ? " · Blocks work" : ""}
                  </span>
                  <small>
                    Required {part.requiredQuantity} · Covered{" "}
                    {part.coveredQuantity} · Uncovered {part.uncoveredQuantity}
                  </small>
                  <small>
                    Reserved {part.activeReservedQuantity} · Consumed{" "}
                    {part.consumedQuantity} · Reversed {part.reversedQuantity} ·
                    Released {part.releasedQuantity}
                  </small>
                </div>
              </li>
            ))}
          </ul>
        )}
      </section>

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-financial-${detail.id}`}
      >
        <h4 id={`service-order-financial-${detail.id}`}>Financial details</h4>
        <ServiceOrderFinancialDetailsPanel
          serviceOrderId={detail.id}
          initialDetails={detail.financial}
        />
      </section>

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-history-${detail.id}`}
      >
        <h4 id={`service-order-history-${detail.id}`}>History</h4>
        <ServiceOrderHistoryTimeline entries={detail.history.items} />
        {detail.history.nextCursor && (
          <button
            className="secondary"
            type="button"
            onClick={() => void loadMoreHistory()}
            disabled={loadingMore}
          >
            {loadingMore ? "Loading History…" : "Load more History"}
          </button>
        )}
      </section>
    </section>
  );
}

function formatLabel(value: string): string {
  return value
    .toLocaleLowerCase("en-IE")
    .split("_")
    .map((part) => part.charAt(0).toLocaleUpperCase("en-IE") + part.slice(1))
    .join(" ");
}

function formatDate(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : dateFormatter.format(date);
}
