import type { RefurbishedUnitDetails } from "./refurbishedUnitApi";

type Inspection = RefurbishedUnitDetails["inspections"][number];
type SnapshotObject = Record<string, unknown>;

const dateTime = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});

export default function RefurbishedInspectionHistory({
  inspections,
}: {
  inspections: readonly Inspection[];
}) {
  if (inspections.length === 0) {
    return <p className="form-help">No inspections recorded.</p>;
  }

  return (
    <ol
      className="refurbished-inspection-history"
      aria-label="Inspection records"
    >
      {inspections.map((inspection) => (
        <li key={inspection.id} className="refurbished-inspection-record">
          <article aria-label={`Inspection ${inspection.id}`}>
            <header>
              <h4>
                <time dateTime={inspection.inspectedAtUtc}>
                  {formatDateTime(inspection.inspectedAtUtc)}
                </time>
                {" · "}
                {formatStatus(inspection.functionalTestStatus)}
              </h4>
            </header>
            <dl className="shop-profile">
              <div>
                <dt>Responsible employee</dt>
                <dd>
                  {inspection.employeeName ===
                  `Employee #${inspection.employeeId}`
                    ? inspection.employeeName
                    : `${inspection.employeeName} (#${inspection.employeeId})`}
                </dd>
              </div>
              <div>
                <dt>Shop</dt>
                <dd>{inspection.shopName}</dd>
              </div>
              <div>
                <dt>Condition grade</dt>
                <dd>{inspection.gradeCode}</dd>
              </div>
              <div>
                <dt>Checklist version</dt>
                <dd>{inspection.checklistVersion}</dd>
              </div>
            </dl>
            <p>
              <strong>Known cosmetic defects:</strong>{" "}
              {inspection.knownCosmeticDefects || "None recorded"}
            </p>
            <ChecklistSnapshot inspection={inspection} />
            <MissingAccessoriesSnapshot
              value={inspection.missingAccessoriesJson}
            />
            {inspection.notes && (
              <p>
                <strong>Inspection notes:</strong> {inspection.notes}
              </p>
            )}
          </article>
        </li>
      ))}
    </ol>
  );
}

function ChecklistSnapshot({ inspection }: { inspection: Inspection }) {
  const configuration = parseSnapshot(
    inspection.requiredItemConfigurationSnapshotJson,
  );
  const results = parseSnapshot(inspection.checklistResultsJson);

  if (!configuration || !results) {
    return (
      <details>
        <summary>Original checklist snapshot data</summary>
        <pre>{inspection.requiredItemConfigurationSnapshotJson}</pre>
        <pre>{inspection.checklistResultsJson}</pre>
      </details>
    );
  }

  return (
    <>
      <details>
        <summary>
          Checklist configuration snapshot ({configuration.length} items)
        </summary>
        {configuration.length === 0 ? (
          <p className="form-help">No checklist items in this snapshot.</p>
        ) : (
          <ul>
            {configuration.map((item, index) => (
              <li key={readString(item, "item_id") || index}>
                <strong>{readString(item, "name") || "Unnamed item"}</strong>
                {" · "}
                {readBoolean(item, "required") ? "Required" : "Optional"}
                {" · Order "}
                {readNumber(item, "display_order") ?? index + 1}
              </li>
            ))}
          </ul>
        )}
      </details>
      <details>
        <summary>Recorded checklist results ({results.length} items)</summary>
        {results.length === 0 ? (
          <p className="form-help">No checklist results recorded.</p>
        ) : (
          <div className="service-order-table-scroll">
            <table className="service-order-table">
              <thead>
                <tr>
                  <th scope="col">Checklist item</th>
                  <th scope="col">Requirement</th>
                  <th scope="col">Result</th>
                  <th scope="col">Notes</th>
                </tr>
              </thead>
              <tbody>
                {results.map((result, index) => {
                  const itemId = readString(result, "item_id");
                  const config = configuration.find(
                    (item) => readString(item, "item_id") === itemId,
                  );
                  return (
                    <tr key={itemId || index}>
                      <td>{readString(result, "name") || "Unnamed item"}</td>
                      <td>
                        {readBoolean(config ?? result, "required")
                          ? "Required"
                          : "Optional"}
                      </td>
                      <td>
                        {formatStatus(
                          readString(result, "result") || "UNKNOWN",
                        )}
                      </td>
                      <td>{readString(result, "notes") || "—"}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </details>
    </>
  );
}

function MissingAccessoriesSnapshot({ value }: { value: string }) {
  const accessories = parseSnapshot(value);

  return (
    <details>
      <summary>
        Missing accessories snapshot
        {accessories ? ` (${accessories.length})` : ""}
      </summary>
      {accessories ? (
        accessories.length === 0 ? (
          <p className="form-help">No missing accessories recorded.</p>
        ) : (
          <ul>
            {accessories.map((accessory, index) => (
              <li key={readString(accessory, "name") || index}>
                <strong>
                  {readString(accessory, "name") || "Unnamed accessory"}
                </strong>
                {readString(accessory, "notes")
                  ? ` · ${readString(accessory, "notes")}`
                  : ""}
              </li>
            ))}
          </ul>
        )
      ) : (
        <pre>{value}</pre>
      )}
    </details>
  );
}

function parseSnapshot(value: string): SnapshotObject[] | null {
  try {
    const parsed: unknown = JSON.parse(value);
    if (
      !Array.isArray(parsed) ||
      parsed.some(
        (item) =>
          typeof item !== "object" || item === null || Array.isArray(item),
      )
    ) {
      return null;
    }
    return parsed as SnapshotObject[];
  } catch {
    return null;
  }
}

function readString(value: SnapshotObject, key: string): string | null {
  const field = value[key];
  return typeof field === "string" ? field : null;
}

function readBoolean(value: SnapshotObject, key: string): boolean {
  return value[key] === true;
}

function readNumber(value: SnapshotObject, key: string): number | null {
  const field = value[key];
  return typeof field === "number" && Number.isFinite(field) ? field : null;
}

function formatStatus(value: string): string {
  return value
    .trim()
    .toLocaleLowerCase("en-IE")
    .split("_")
    .filter(Boolean)
    .map((part) => part.charAt(0).toLocaleUpperCase("en-IE") + part.slice(1))
    .join(" ");
}

function formatDateTime(value: string): string {
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? value : dateTime.format(parsed);
}
