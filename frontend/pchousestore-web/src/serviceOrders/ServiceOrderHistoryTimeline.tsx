import type { ServiceOrderHistoryEntry } from "./serviceOrderHistoryApi";

export type ServiceOrderHistoryTimelineProps = {
  entries: readonly ServiceOrderHistoryEntry[];
};

const timestampFormatter = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});

export default function ServiceOrderHistoryTimeline({
  entries,
}: ServiceOrderHistoryTimelineProps) {
  if (entries.length === 0) {
    return (
      <section className="service-order-history" aria-label="History">
        <p className="service-order-history-empty">
          No history has been recorded for this service order yet.
        </p>
      </section>
    );
  }

  return (
    <section className="service-order-history" aria-label="History">
      <ol className="service-order-history-list" aria-label="History entries">
        {entries.map((entry) => (
          <HistoryEntry key={entry.id} entry={entry} />
        ))}
      </ol>
    </section>
  );
}

function HistoryEntry({ entry }: { entry: ServiceOrderHistoryEntry }) {
  return (
    <li
      className={
        entry.isContextOnly
          ? "service-order-history-item context-only"
          : "service-order-history-item"
      }
      data-context-only={entry.isContextOnly}
    >
      <article className="service-order-history-entry">
        <div className="service-order-history-marker" aria-hidden="true" />
        <div className="service-order-history-content">
          <header className="service-order-history-entry-header">
            <div className="service-order-history-entry-title">
              <h3>{formatEntryType(entry.entryType)}</h3>
              {entry.isContextOnly && (
                <span className="service-order-history-context-label">
                  Context
                </span>
              )}
            </div>
            <time
              className="service-order-history-timestamp"
              dateTime={entry.createdAtUtc}
            >
              {formatTimestamp(entry.createdAtUtc)}
            </time>
          </header>
          <p className="service-order-history-description">
            {entry.description}
          </p>
          <p className="service-order-history-attribution">
            <span>{entry.employeeName}</span>
            <span aria-hidden="true">·</span>
            <span>{entry.shopName}</span>
          </p>
          {entry.corrections.length > 0 && (
            <ol
              className="service-order-history-corrections"
              aria-label={`Corrections to ${formatEntryType(entry.entryType)}`}
            >
              {entry.corrections.map((correction) => (
                <HistoryEntry key={correction.id} entry={correction} />
              ))}
            </ol>
          )}
        </div>
      </article>
    </li>
  );
}

function formatEntryType(entryType: string): string {
  return entryType
    .trim()
    .toLocaleLowerCase("en-IE")
    .split("_")
    .filter(Boolean)
    .map((part) => part.charAt(0).toLocaleUpperCase("en-IE") + part.slice(1))
    .join(" ");
}

function formatTimestamp(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? value
    : timestampFormatter.format(date);
}
