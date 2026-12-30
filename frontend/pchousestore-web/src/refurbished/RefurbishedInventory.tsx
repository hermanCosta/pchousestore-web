import { useEffect, useState, type ReactNode } from "react";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import {
  getRefurbishedUnitImage,
  uploadRefurbishedUnitImage,
} from "./refurbishedUnitApi";
import RefurbishedInspectionHistory from "./RefurbishedInspectionHistory";
import {
  getRefurbishedUnitDetails,
  getRefurbishedUnitsPage,
  type RefurbishedUnitDetails,
  type RefurbishedUnitListItem,
  type RefurbishedUnitListPage,
} from "./refurbishedUnitApi";

const statuses = [
  "AVAILABLE",
  "RESERVED",
  "IN_TRANSIT",
  "SOLD",
  "QUARANTINED",
  "DISPOSED",
] as const;
const money = new Intl.NumberFormat("en-IE", {
  style: "currency",
  currency: "EUR",
});
const dateTime = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});
const dateOnly = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeZone: "UTC",
});

export default function RefurbishedInventory() {
  const [search, setSearch] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");
  const [selectedStatuses, setSelectedStatuses] = useState<string[]>([]);
  const [gradeCode, setGradeCode] = useState("");
  const [dateFrom, setDateFrom] = useState("");
  const [dateTo, setDateTo] = useState("");
  const [sortBy, setSortBy] = useState<
    | "createdAt"
    | "assetCode"
    | "brand"
    | "status"
    | "acquisitionDate"
    | "acquisitionCost"
    | "salePrice"
  >("createdAt");
  const [sortDirection, setSortDirection] = useState<"asc" | "desc">("desc");
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<RefurbishedUnitListPage | null>(null);
  const [selectedUnitId, setSelectedUnitId] = useState<string | null>(null);
  const [details, setDetails] = useState<RefurbishedUnitDetails | null>(null);
  const [loading, setLoading] = useState(true);
  const [detailsLoading, setDetailsLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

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
    if (dateFrom && dateTo && dateFrom > dateTo) {
      setLoading(false);
      setError("Acquisition date from cannot be after acquisition date to.");
      return;
    }
    void getRefurbishedUnitsPage({
      search: debouncedSearch,
      statuses: selectedStatuses,
      gradeCode: gradeCode || undefined,
      acquisitionDateFrom: dateFrom || undefined,
      acquisitionDateTo: dateTo || undefined,
      page,
      pageSize: 25,
      sortBy,
      sortDirection,
      signal: controller.signal,
    })
      .then(setResult)
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Refurbished inventory could not be loaded.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, [
    debouncedSearch,
    selectedStatuses,
    gradeCode,
    dateFrom,
    dateTo,
    page,
    sortBy,
    sortDirection,
  ]);

  useEffect(() => {
    if (!selectedUnitId) {
      setDetails(null);
      return;
    }
    const controller = new AbortController();
    setDetailsLoading(true);
    setError(null);
    void getRefurbishedUnitDetails(selectedUnitId, {
      signal: controller.signal,
    })
      .then(setDetails)
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Refurbished unit details could not be loaded.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setDetailsLoading(false);
      });
    return () => controller.abort();
  }, [selectedUnitId]);

  function toggleStatus(status: string, checked: boolean) {
    setSelectedStatuses((current) =>
      checked
        ? [...current, status]
        : current.filter((value) => value !== status),
    );
    setPage(1);
  }

  function clearFilters() {
    setSearch("");
    setDebouncedSearch("");
    setSelectedStatuses([]);
    setGradeCode("");
    setDateFrom("");
    setDateTo("");
    setSortBy("createdAt");
    setSortDirection("desc");
    setPage(1);
  }

  const invalidDateRange = Boolean(dateFrom && dateTo && dateFrom > dateTo);
  const hasFilters = Boolean(
    search || selectedStatuses.length || gradeCode || dateFrom || dateTo,
  );

  if (selectedUnitId) {
    return (
      <section
        className="service-order-list"
        aria-label="Refurbished unit details"
      >
        <button
          className="secondary"
          type="button"
          onClick={() => setSelectedUnitId(null)}
        >
          Back to refurbished inventory
        </button>
        {error && (
          <p className="service-order-list-error" role="alert">
            {error}
          </p>
        )}
        {detailsLoading && <p className="form-help">Loading unit details…</p>}
        {details && (
          <RefurbishedUnitDetailsPanel
            details={details}
            onImagesChanged={() => {
              void getRefurbishedUnitDetails(details.id)
                .then(setDetails)
                .catch((cause: unknown) =>
                  setError(
                    cause instanceof Error
                      ? cause.message
                      : "Unit details could not be refreshed.",
                  ),
                );
            }}
          />
        )}
      </section>
    );
  }

  return (
    <section className="service-order-list" aria-label="Refurbished inventory">
      <div className="service-order-filter-panel">
        <div className="service-order-filter-content">
          <div className="service-order-list-toolbar">
            <label className="auth-field service-order-search">
              Search physical units
              <input
                type="search"
                value={search}
                placeholder="Asset code, brand, model, serial or category"
                onChange={(event) => {
                  setSearch(event.currentTarget.value);
                  setPage(1);
                }}
              />
            </label>
            <label className="auth-field">
              Acquisition date from
              <input
                type="date"
                lang="en-IE"
                value={dateFrom}
                onChange={(event) => {
                  setDateFrom(event.currentTarget.value);
                  setPage(1);
                }}
              />
            </label>
            <label className="auth-field">
              Acquisition date to
              <input
                type="date"
                lang="en-IE"
                value={dateTo}
                onChange={(event) => {
                  setDateTo(event.currentTarget.value);
                  setPage(1);
                }}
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
                      toggleStatus(status, event.currentTarget.checked)
                    }
                  />
                  {formatStatus(status)}
                </label>
              ))}
            </fieldset>
            <div className="service-order-sort">
              <label className="auth-field">
                Condition grade
                <select
                  value={gradeCode}
                  onChange={(event) => {
                    setGradeCode(event.currentTarget.value);
                    setPage(1);
                  }}
                >
                  <option value="">All grades</option>
                  <option value="A">A — Excellent</option>
                  <option value="B">B — Good</option>
                  <option value="C">C — Fair</option>
                </select>
              </label>
              <label className="auth-field">
                Sort by
                <select
                  value={sortBy}
                  onChange={(event) => {
                    setSortBy(event.currentTarget.value as typeof sortBy);
                    setPage(1);
                  }}
                >
                  <option value="createdAt">Registration date</option>
                  <option value="assetCode">Asset code</option>
                  <option value="brand">Brand</option>
                  <option value="status">Status</option>
                  <option value="acquisitionDate">Acquisition date</option>
                  <option value="acquisitionCost">Acquisition cost</option>
                  <option value="salePrice">Sale price</option>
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
        </div>
      </div>
      {invalidDateRange && (
        <p className="service-order-list-error" role="alert">
          Acquisition date from cannot be after acquisition date to.
        </p>
      )}
      {error && (
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
      )}
      <div className="service-order-list-results" aria-busy={loading}>
        <div className="service-order-list-summary" aria-live="polite">
          {loading
            ? "Loading refurbished inventory…"
            : `${result?.totalItems ?? 0} physical unit(s) found`}
        </div>
        {!loading && !error && result?.items.length === 0 && (
          <p className="service-order-list-empty">
            No refurbished units found.
          </p>
        )}
        {result && result.items.length > 0 && (
          <div className="service-order-table-scroll">
            <table className="service-order-table">
              <thead>
                <tr>
                  <th>Asset code</th>
                  <th>Product</th>
                  <th>Grade</th>
                  <th>Status</th>
                  <th>Current Shop</th>
                  <th>Acquisition cost</th>
                  <th>Sale price</th>
                  <th>Details</th>
                </tr>
              </thead>
              <tbody>
                {result.items.map((item) => (
                  <RefurbishedUnitRow
                    key={item.id}
                    item={item}
                    onOpen={() => setSelectedUnitId(item.id)}
                  />
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      <nav
        className="service-order-pagination"
        aria-label="Refurbished inventory pages"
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
    </section>
  );
}

function RefurbishedUnitRow({
  item,
  onOpen,
}: {
  item: RefurbishedUnitListItem;
  onOpen: () => void;
}) {
  return (
    <tr>
      <td className="service-order-number">{item.assetCode}</td>
      <td>
        <strong>
          {item.brand} {item.model}
        </strong>
        <span>{item.productCategory}</span>
        {item.serialNumber && <span>SN: {item.serialNumber}</span>}
      </td>
      <td>
        {item.gradeCode} — {item.gradeName}
      </td>
      <td>
        <span className="service-order-status">
          {formatStatus(item.status)}
        </span>
        <span>{formatStatus(item.functionalTestStatus)}</span>
      </td>
      <td>{item.currentShopName ?? "—"}</td>
      <td className="service-order-balance">
        {money.format(item.acquisitionCost)}
      </td>
      <td className="service-order-balance">{money.format(item.salePrice)}</td>
      <td>
        <button className="secondary" type="button" onClick={onOpen}>
          View details
        </button>
      </td>
    </tr>
  );
}

function RefurbishedUnitDetailsPanel({
  details,
  onImagesChanged,
}: {
  details: RefurbishedUnitDetails;
  onImagesChanged: () => void;
}) {
  return (
    <div className="service-order-detail-panel">
      <h2>
        {details.assetCode} — {details.brand} {details.model}
      </h2>
      <p className="form-help">
        {details.productCategory} · Grade {details.gradeCode} (
        {details.gradeName}) · {formatStatus(details.status)}
      </p>
      <dl className="shop-profile">
        <div>
          <dt>Product</dt>
          <dd>{details.productName}</dd>
        </div>
        <div>
          <dt>SKU</dt>
          <dd>{details.sku ?? "—"}</dd>
        </div>
        <div>
          <dt>Manufacturer</dt>
          <dd>{details.manufacturerName ?? "—"}</dd>
        </div>
        <div>
          <dt>Serial number</dt>
          <dd>{details.serialNumber ?? "—"}</dd>
        </div>
        <div>
          <dt>Functional test</dt>
          <dd>{formatStatus(details.functionalTestStatus)}</dd>
        </div>
        <div>
          <dt>Current Shop</dt>
          <dd>{details.currentShopName ?? "Not currently in a Shop"}</dd>
        </div>
        <div>
          <dt>Acquisition date</dt>
          <dd>{formatDate(details.acquisitionDate)}</dd>
        </div>
        <div>
          <dt>Acquisition cost</dt>
          <dd>{money.format(details.acquisitionCost)}</dd>
        </div>
        <div>
          <dt>Sale price</dt>
          <dd>{money.format(details.salePrice)}</dd>
        </div>
        <div>
          <dt>Acquisition source</dt>
          <dd>{details.acquisitionSource ?? "—"}</dd>
        </div>
        <div>
          <dt>Acquisition reference</dt>
          <dd>{details.acquisitionReference ?? "—"}</dd>
        </div>
        <div>
          <dt>Description</dt>
          <dd>{details.description ?? "—"}</dd>
        </div>
        <div>
          <dt>Known cosmetic defects</dt>
          <dd>{details.knownCosmeticDefects ?? "—"}</dd>
        </div>
        <div>
          <dt>Acquisition notes</dt>
          <dd>{details.acquisitionNotes ?? "—"}</dd>
        </div>
      </dl>
      <DetailSection title="Category attributes">
        {details.attributes.length === 0 ? (
          <p className="form-help">No attributes recorded.</p>
        ) : (
          <ul>
            {details.attributes.map((attribute) => (
              <li key={attribute.definitionId}>
                <strong>{attribute.name}:</strong> {formatAttribute(attribute)}
                {attribute.unitOfMeasure ? ` ${attribute.unitOfMeasure}` : ""}
              </li>
            ))}
          </ul>
        )}
      </DetailSection>
      <DetailSection title="Accessories">
        {details.accessories.length === 0 ? (
          <p className="form-help">No accessories recorded.</p>
        ) : (
          <ul>
            {details.accessories.map((accessory) => (
              <li key={accessory.name}>
                <strong>{accessory.name}</strong> — {accessory.status}
                {accessory.notes ? ` · ${accessory.notes}` : ""}
              </li>
            ))}
          </ul>
        )}
      </DetailSection>
      <DetailSection title="Acquisition cost history">
        {details.acquisitionCostHistory.length === 0 ? (
          <p className="form-help">No cost history.</p>
        ) : (
          <HistoryList entries={details.acquisitionCostHistory} />
        )}
      </DetailSection>
      <DetailSection title="Sale price history">
        {details.salePriceHistory.length === 0 ? (
          <p className="form-help">No sale price history.</p>
        ) : (
          <HistoryList entries={details.salePriceHistory} />
        )}
      </DetailSection>
      <DetailSection title="Inspection history">
        <RefurbishedInspectionHistory inspections={details.inspections} />
      </DetailSection>
      <DetailSection title="Event history">
        {details.events.length === 0 ? (
          <p className="form-help">No events recorded.</p>
        ) : (
          <ul>
            {details.events.map((event) => (
              <li key={event.id}>
                <strong>{formatDateTime(event.occurredAtUtc)}</strong> —{" "}
                {formatStatus(event.eventType)} (Employee #{event.employeeId}).{" "}
                {event.reason}
              </li>
            ))}
          </ul>
        )}
      </DetailSection>
      <DetailSection title="Images">
        <RefurbishedUnitImageGallery
          unitId={details.id}
          images={details.images}
          onImagesChanged={onImagesChanged}
        />
      </DetailSection>
    </div>
  );
}

function RefurbishedUnitImageGallery({
  unitId,
  images,
  onImagesChanged,
}: {
  unitId: string;
  images: RefurbishedUnitDetails["images"];
  onImagesChanged: () => void;
}) {
  const [credentialOpen, setCredentialOpen] = useState(false);
  const [credentialBusy, setCredentialBusy] = useState(false);
  const [credentialError, setCredentialError] = useState<string | null>(null);
  const [pending, setPending] = useState<{
    imageId: number;
    original: boolean;
  } | null>(null);
  const [uploadFile, setUploadFile] = useState<File | null>(null);
  const [uploadError, setUploadError] = useState<string | null>(null);
  const [preview, setPreview] = useState<{
    url: string;
    original: boolean;
    imageId: number;
  } | null>(null);

  useEffect(
    () => () => {
      if (preview) URL.revokeObjectURL(preview.url);
    },
    [preview],
  );

  function requestUpload(file: File | null) {
    setUploadError(null);
    if (!file) return;
    if (file.size <= 0 || file.size > 5 * 1024 * 1024) {
      setUploadError("Choose an image between 1 byte and 5 MB.");
      return;
    }
    if (
      file.type &&
      !["image/jpeg", "image/png", "image/webp"].includes(file.type)
    ) {
      setUploadError("Only JPEG, PNG and WebP images are supported.");
      return;
    }
    setUploadFile(file);
    setPending(null);
    setCredentialError(null);
    setCredentialOpen(true);
  }

  function requestImage(imageId: number, original: boolean) {
    setUploadFile(null);
    setUploadError(null);
    setPreview((current) => {
      if (current) URL.revokeObjectURL(current.url);
      return null;
    });
    setPending({ imageId, original });
    setCredentialError(null);
    setCredentialOpen(true);
  }

  async function submitCredentials(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    setCredentialBusy(true);
    setCredentialError(null);
    try {
      if (uploadFile) {
        await uploadRefurbishedUnitImage(unitId, uploadFile, credentials);
        setCredentialOpen(false);
        setUploadFile(null);
        onImagesChanged();
        return true;
      }
      if (!pending) return false;
      const blob = await getRefurbishedUnitImage(
        unitId,
        pending.imageId,
        pending.original,
        credentials,
      );
      const url = URL.createObjectURL(blob);
      setPreview((current) => {
        if (current) URL.revokeObjectURL(current.url);
        return { url, original: pending.original, imageId: pending.imageId };
      });
      setCredentialOpen(false);
      setPending(null);
      return true;
    } catch (cause) {
      setCredentialError(
        cause instanceof Error
          ? cause.message
          : "The image operation could not be completed.",
      );
      return false;
    } finally {
      setCredentialBusy(false);
    }
  }

  return (
    <>
      <div className="auth-field">
        <label htmlFor="refurbished-unit-image-upload">
          Add photo ({images.length}/10)
        </label>
        <input
          id="refurbished-unit-image-upload"
          type="file"
          accept="image/jpeg,image/png,image/webp"
          disabled={images.length >= 10 || credentialBusy}
          onChange={(event) => {
            requestUpload(event.currentTarget.files?.[0] ?? null);
            event.currentTarget.value = "";
          }}
        />
        <p className="form-help">
          JPEG, PNG or WebP. Maximum 5 MB per photo; up to 10 photos per unit.
        </p>
        {images.length >= 10 && (
          <p className="form-help">
            The maximum of 10 photos has been reached.
          </p>
        )}
        {uploadError && (
          <p className="service-order-list-error" role="alert">
            {uploadError}
          </p>
        )}
      </div>
      {images.length === 0 ? (
        <p className="form-help">No images uploaded.</p>
      ) : (
        <ul>
          {images.map((image) => (
            <li key={image.id}>
              <span>
                Image {image.displayOrder + 1} · {image.contentType} ·{" "}
                {(image.lengthBytes / 1024).toFixed(0)} KB{" "}
              </span>
              <button
                type="button"
                className="secondary"
                onClick={() => requestImage(image.id, false)}
              >
                View photo
              </button>
            </li>
          ))}
        </ul>
      )}
      <ManagerCredentialsDialog
        open={credentialOpen}
        busy={credentialBusy}
        error={credentialError}
        credentialRole="Employee"
        onCancel={() => {
          setCredentialOpen(false);
          setPending(null);
          setUploadFile(null);
          setCredentialError(null);
        }}
        onSubmit={submitCredentials}
      />
      {preview && (
        <div className="dialog-backdrop">
          <section
            className="credential-dialog"
            role="dialog"
            aria-modal="true"
            aria-label="Refurbished unit image preview"
          >
            <h2>
              Image {preview.imageId} ·{" "}
              {preview.original ? "Original evidence" : "Processed preview"}
            </h2>
            <img
              src={preview.url}
              alt={`Refurbished unit image ${preview.imageId}`}
              style={{
                display: "block",
                maxWidth: "100%",
                maxHeight: "65vh",
                objectFit: "contain",
                margin: "0 auto",
              }}
            />
            <div className="dialog-actions">
              {!preview.original && (
                <button
                  type="button"
                  className="secondary"
                  onClick={() => requestImage(preview.imageId, true)}
                >
                  View original
                </button>
              )}
              <button type="button" onClick={() => setPreview(null)}>
                Close
              </button>
            </div>
          </section>
        </div>
      )}
    </>
  );
}
function HistoryList({
  entries,
}: {
  entries: RefurbishedUnitDetails["acquisitionCostHistory"];
}) {
  return (
    <ul>
      {entries.map((entry) => (
        <li key={entry.id}>
          <strong>{money.format(entry.newAmount)}</strong> —{" "}
          {formatDateTime(entry.recordedAtUtc)} (Employee #{entry.employeeId})
          {entry.previousAmount !== null
            ? ` · Previous: ${money.format(entry.previousAmount)}`
            : " · Initial value"}
          {entry.reason ? ` · ${entry.reason}` : ""}
        </li>
      ))}
    </ul>
  );
}

function DetailSection({
  title,
  children,
}: {
  title: string;
  children: ReactNode;
}) {
  return (
    <section className="catalogue-results">
      <h3>{title}</h3>
      {children}
    </section>
  );
}

function formatAttribute(
  attribute: RefurbishedUnitDetails["attributes"][number],
): string {
  if (attribute.textValue !== null) return attribute.textValue;
  if (attribute.numberValue !== null) return String(attribute.numberValue);
  if (attribute.booleanValue !== null)
    return attribute.booleanValue ? "Yes" : "No";
  if (attribute.dateValue !== null) return formatDate(attribute.dateValue);
  return attribute.optionValue ?? "—";
}

function formatStatus(value: string): string {
  return value
    .toLocaleLowerCase("en-IE")
    .split("_")
    .map((part) => part.charAt(0).toLocaleUpperCase("en-IE") + part.slice(1))
    .join(" ");
}

function formatDate(value: string): string {
  const parsed = new Date(`${value}T00:00:00Z`);
  return Number.isNaN(parsed.getTime()) ? value : dateOnly.format(parsed);
}

function formatDateTime(value: string): string {
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? value : dateTime.format(parsed);
}
