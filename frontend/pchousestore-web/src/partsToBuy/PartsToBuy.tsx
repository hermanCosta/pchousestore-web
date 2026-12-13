import { useEffect, useState, type FormEvent } from "react";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import {
  createManualPartsToBuyEntry,
  getCatalogProductOptions,
  getPartsToBuy,
  removeManualPartsToBuyEntry,
  updateManualPartsToBuyEntry,
  type CatalogProductOption,
  type ManualPartsToBuyEntry,
  type ManualPartsToBuyWritePayload,
  type PartsToBuyResponse,
} from "./partsToBuyApi";

type EntryMode = "product" | "description";
type PendingAction =
  | { kind: "create"; payload: ManualPartsToBuyWritePayload }
  | {
      kind: "update";
      entryId: string;
      payload: ManualPartsToBuyWritePayload;
    }
  | { kind: "remove"; entryId: string };

const emptyResponse: PartsToBuyResponse = {
  serviceOrderDemand: [],
  manualEntries: [],
};

const dateFormatter = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});

export default function PartsToBuy() {
  const [search, setSearch] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");
  const [response, setResponse] = useState<PartsToBuyResponse>(emptyResponse);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [refreshVersion, setRefreshVersion] = useState(0);

  const [formOpen, setFormOpen] = useState(false);
  const [editingEntry, setEditingEntry] =
    useState<ManualPartsToBuyEntry | null>(null);
  const [entryMode, setEntryMode] = useState<EntryMode>("product");
  const [productSearch, setProductSearch] = useState("");
  const [debouncedProductSearch, setDebouncedProductSearch] = useState("");
  const [products, setProducts] = useState<CatalogProductOption[]>([]);
  const [productsLoading, setProductsLoading] = useState(false);
  const [productsError, setProductsError] = useState<string | null>(null);
  const [productCatalogItemId, setProductCatalogItemId] = useState("");
  const [description, setDescription] = useState("");
  const [quantity, setQuantity] = useState("1");
  const [referenceUrls, setReferenceUrls] = useState("");
  const [formError, setFormError] = useState<string | null>(null);

  const [pendingAction, setPendingAction] =
    useState<PendingAction | null>(null);
  const [dialogError, setDialogError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    const timeout = window.setTimeout(
      () => setDebouncedSearch(search.trim()),
      250,
    );
    return () => window.clearTimeout(timeout);
  }, [search]);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    void getPartsToBuy(debouncedSearch, controller.signal)
      .then((result) => setResponse(result))
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Parts to Buy could not be loaded.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, [debouncedSearch, refreshVersion]);

  useEffect(() => {
    const timeout = window.setTimeout(
      () => setDebouncedProductSearch(productSearch.trim()),
      250,
    );
    return () => window.clearTimeout(timeout);
  }, [productSearch]);

  useEffect(() => {
    if (!formOpen || entryMode !== "product") return;
    const controller = new AbortController();
    setProductsLoading(true);
    setProductsError(null);
    void getCatalogProductOptions(debouncedProductSearch, controller.signal)
      .then((items) => setProducts(items))
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setProductsError(
          cause instanceof Error
            ? cause.message
            : "Catalogue Products could not be loaded.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setProductsLoading(false);
      });
    return () => controller.abort();
  }, [formOpen, entryMode, debouncedProductSearch]);

  const selectedProduct = products.find(
    (product) => product.id === productCatalogItemId,
  );
  const hasNoResults =
    !error &&
    response.serviceOrderDemand.length === 0 &&
    response.manualEntries.length === 0;

  function resetForm() {
    setEditingEntry(null);
    setEntryMode("product");
    setProductSearch("");
    setProductCatalogItemId("");
    setDescription("");
    setQuantity("1");
    setReferenceUrls("");
    setFormError(null);
    setProductsError(null);
  }

  function startCreate() {
    resetForm();
    setFormOpen(true);
    setNotice(null);
  }

  function startEdit(entry: ManualPartsToBuyEntry) {
    setEditingEntry(entry);
    setEntryMode(entry.productCatalogItemId ? "product" : "description");
    setProductSearch(entry.productName ?? "");
    setProductCatalogItemId(entry.productCatalogItemId ?? "");
    setDescription(entry.description ?? "");
    setQuantity(String(entry.quantity));
    setReferenceUrls(entry.referenceUrls.join("\n"));
    setFormError(null);
    setProductsError(null);
    setFormOpen(true);
    setNotice(null);
  }

  function cancelForm() {
    if (saving) return;
    setFormOpen(false);
    resetForm();
  }

  function requestSave(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setFormError(null);
    const parsedQuantity = Number(quantity);
    if (!Number.isSafeInteger(parsedQuantity) || parsedQuantity <= 0) {
      setFormError("Quantity must be a positive whole number.");
      return;
    }
    if (entryMode === "product" && !productCatalogItemId) {
      setFormError("Choose a Product from the catalogue.");
      return;
    }
    if (entryMode === "description" && !description.trim()) {
      setFormError("Enter a description for the part.");
      return;
    }
    const urls =
      entryMode === "description"
        ? referenceUrls
            .split(/\r?\n/)
            .map((url) => url.trim())
            .filter((url) => url.length > 0)
        : [];
    const payload: ManualPartsToBuyWritePayload = {
      productCatalogItemId:
        entryMode === "product" ? productCatalogItemId : null,
      description: entryMode === "description" ? description.trim() : null,
      quantity: parsedQuantity,
      referenceUrls: urls,
    };
    setDialogError(null);
    setPendingAction(
      editingEntry
        ? { kind: "update", entryId: editingEntry.id, payload }
        : { kind: "create", payload },
    );
  }

  function requestRemove(entry: ManualPartsToBuyEntry) {
    setDialogError(null);
    setNotice(
      "Permanent removal of this manual entry was requested. " +
        "The entry cannot be restored.",
    );
    setPendingAction({ kind: "remove", entryId: entry.id });
  }

  async function confirmProtectedAction(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (!pendingAction || saving) return false;
    setSaving(true);
    setDialogError(null);
    setError(null);
    try {
      if (pendingAction.kind === "create") {
        await createManualPartsToBuyEntry(pendingAction.payload, credentials);
        setNotice("Manual Parts to Buy entry created.");
      } else if (pendingAction.kind === "update") {
        await updateManualPartsToBuyEntry(
          pendingAction.entryId,
          pendingAction.payload,
          credentials,
        );
        setNotice("Manual Parts to Buy entry updated.");
      } else {
        await removeManualPartsToBuyEntry(pendingAction.entryId, credentials);
        setNotice("Manual entry permanently removed.");
      }
      setPendingAction(null);
      setFormOpen(false);
      resetForm();
      setRefreshVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setDialogError(
        cause instanceof Error
          ? cause.message
          : "The protected Parts to Buy action failed.",
      );
      return false;
    } finally {
      setSaving(false);
    }
  }

  function cancelProtectedAction() {
    if (saving) return;
    setPendingAction(null);
    setDialogError(null);
  }

  return (
    <section className="parts-to-buy" aria-label="Parts to Buy workspace">
      <div className="parts-to-buy-toolbar">
        <label className="auth-field parts-to-buy-search">
          Search Parts to Buy
          <input
            type="search"
            value={search}
            placeholder="Product name or manual description"
            onChange={(event) => setSearch(event.currentTarget.value)}
          />
        </label>
        <button type="button" onClick={startCreate}>
          Add manual entry
        </button>
      </div>

      {error && (
        <p className="parts-to-buy-error" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="parts-to-buy-notice" role="status">
          {notice}
        </p>
      )}

      {!loading && hasNoResults && (
        <p className="parts-to-buy-empty" role="status">
          {debouncedSearch ? "No parts found" : "No parts to buy yet"}
        </p>
      )}

      <section
        className="parts-to-buy-section"
        aria-labelledby="parts-to-buy-demand-title"
      >
        <div className="parts-to-buy-section-heading">
          <div>
            <h2 id="parts-to-buy-demand-title">Service order demand</h2>
            <p>
              Calculated from uncovered part requirements and available stock.
            </p>
          </div>
          <span className="parts-to-buy-count">
            {response.serviceOrderDemand.length} product(s)
          </span>
        </div>
        {loading ? (
          <p className="parts-to-buy-empty" aria-live="polite">
            Loading service order demand…
          </p>
        ) : response.serviceOrderDemand.length === 0 ? (
          !error && !hasNoResults && (
            <p className="parts-to-buy-empty">No items</p>
          )
        ) : (
          <div className="parts-to-buy-demand-list">
            {response.serviceOrderDemand.map((group) => (
              <article
                className="parts-to-buy-demand-card"
                key={group.productId}
              >
                <div className="parts-to-buy-demand-header">
                  <h3>{group.productName}</h3>
                  <strong>{group.quantityToBuy} unit(s) to buy</strong>
                </div>
                <dl className="parts-to-buy-metrics">
                  <div>
                    <dt>Uncovered demand</dt>
                    <dd>{group.totalUncoveredQuantity}</dd>
                  </div>
                  <div>
                    <dt>Available stock</dt>
                    <dd>{group.availableStockQuantity}</dd>
                  </div>
                  <div>
                    <dt>Quantity to buy</dt>
                    <dd>{group.quantityToBuy}</dd>
                  </div>
                </dl>
                <div className="parts-to-buy-contributions">
                  <h4>Service orders</h4>
                  <ul>
                    {group.serviceOrders.map((order) => (
                      <li key={order.serviceOrderId}>
                        <strong>#{order.displayNumber}</strong>
                        <span>{order.customerName}</span>
                        <span>
                          {order.deviceBrand} {order.deviceModel}
                        </span>
                        <span>{formatDate(order.createdAtUtc)}</span>
                        <span>{order.uncoveredQuantity} uncovered</span>
                      </li>
                    ))}
                  </ul>
                </div>
              </article>
            ))}
          </div>
        )}
      </section>

      <section
        className="parts-to-buy-section"
        aria-labelledby="parts-to-buy-manual-title"
      >
        <div className="parts-to-buy-section-heading">
          <div>
            <h2 id="parts-to-buy-manual-title">Manual entries</h2>
            <p>
              Independent reminders. These entries are not merged with
              calculated service order demand.
            </p>
          </div>
          <span className="parts-to-buy-count">
            {response.manualEntries.length} entry/entries
          </span>
        </div>
        {loading ? (
          <p className="parts-to-buy-empty" aria-live="polite">
            Loading manual entries…
          </p>
        ) : response.manualEntries.length === 0 ? (
          !error && !hasNoResults && (
            <p className="parts-to-buy-empty">No items</p>
          )
        ) : (
          <div className="parts-to-buy-manual-list">
            {response.manualEntries.map((entry) => (
              <article className="parts-to-buy-manual-card" key={entry.id}>
                <div className="parts-to-buy-manual-heading">
                  <div>
                    <h3>{entry.productName ?? entry.description}</h3>
                    <p>
                      {entry.productCatalogItemId
                        ? "Catalogue Product"
                        : "Free-text reminder"}
                    </p>
                  </div>
                  <strong>{entry.quantity} unit(s)</strong>
                </div>
                {entry.referenceUrls.length > 0 && (
                  <div className="parts-to-buy-references">
                    <span>References</span>
                    <ul>
                      {entry.referenceUrls.map((url, index) => (
                        <li key={url + "-" + index}>
                          <a href={url} target="_blank" rel="noreferrer">
                            {url}
                          </a>
                        </li>
                      ))}
                    </ul>
                  </div>
                )}
                <p className="parts-to-buy-updated">
                  Updated {formatDate(entry.updatedAtUtc)}
                </p>
                <div className="parts-to-buy-card-actions">
                  <button
                    type="button"
                    className="secondary"
                    onClick={() => startEdit(entry)}
                  >
                    Edit
                  </button>
                  <button
                    type="button"
                    className="danger"
                    onClick={() => requestRemove(entry)}
                  >
                    Remove permanently
                  </button>
                </div>
              </article>
            ))}
          </div>
        )}
      </section>

      {formOpen && (
        <section
          className="parts-to-buy-form-panel"
          aria-labelledby="manual-entry-form-title"
        >
          <div className="parts-to-buy-section-heading">
            <div>
              <h2 id="manual-entry-form-title">
                {editingEntry ? "Edit manual entry" : "Add manual entry"}
              </h2>
              <p>
                Save a Product reminder or a free-text part reminder. No
                purchase order or supplier workflow is created.
              </p>
            </div>
          </div>
          <form className="parts-to-buy-form" onSubmit={requestSave}>
            <label className="auth-field">
              Entry type
              <select
                value={entryMode}
                onChange={(event) => {
                  setEntryMode(event.currentTarget.value as EntryMode);
                  setProductCatalogItemId("");
                  setDescription("");
                  setReferenceUrls("");
                  setFormError(null);
                }}
              >
                <option value="product">Catalogue Product</option>
                <option value="description">Free-text part</option>
              </select>
            </label>

            {entryMode === "product" ? (
              <>
                <label className="auth-field">
                  Find Product
                  <input
                    type="search"
                    value={productSearch}
                    placeholder="Search active Products"
                    onChange={(event) =>
                      setProductSearch(event.currentTarget.value)
                    }
                  />
                </label>
                <label className="auth-field">
                  Product
                  <select
                    required
                    value={productCatalogItemId}
                    onChange={(event) =>
                      setProductCatalogItemId(event.currentTarget.value)
                    }
                  >
                    <option value="">Choose a Product</option>
                    {products.map((product) => (
                      <option key={product.id} value={product.id}>
                        {product.name}
                        {product.sku ? " (" + product.sku + ")" : ""}
                      </option>
                    ))}
                  </select>
                </label>
                {productsLoading && (
                  <p className="form-help">Searching catalogue Products…</p>
                )}
                {productsError && (
                  <p className="parts-to-buy-error" role="alert">
                    {productsError}
                  </p>
                )}
                {selectedProduct && (
                  <div className="parts-to-buy-product-references">
                    <span>Product reference links</span>
                    {selectedProduct.referenceUrls.length === 0 ? (
                      <p className="form-help">
                        No reference links are registered for this Product.
                      </p>
                    ) : (
                      <ul>
                        {selectedProduct.referenceUrls.map((url, index) => (
                          <li key={url + "-" + index}>
                            <a href={url} target="_blank" rel="noreferrer">
                              {url}
                            </a>
                          </li>
                        ))}
                      </ul>
                    )}
                    <p className="form-help">
                      Product links are managed centrally in the catalogue.
                    </p>
                  </div>
                )}
              </>
            ) : (
              <>
                <label className="auth-field">
                  Part description
                  <input
                    required
                    maxLength={500}
                    value={description}
                    onChange={(event) =>
                      setDescription(event.currentTarget.value)
                    }
                    placeholder="e.g. USB-C adapter"
                  />
                </label>
                <label className="auth-field">
                  Reference URLs (one per line)
                  <textarea
                    rows={3}
                    value={referenceUrls}
                    onChange={(event) =>
                      setReferenceUrls(event.currentTarget.value)
                    }
                    placeholder="https://supplier.example/part"
                  />
                </label>
              </>
            )}

            <label className="auth-field parts-to-buy-quantity-field">
              Quantity
              <input
                type="number"
                min="1"
                step="1"
                required
                value={quantity}
                onChange={(event) => setQuantity(event.currentTarget.value)}
              />
            </label>

            {formError && (
              <p className="parts-to-buy-error" role="alert">
                {formError}
              </p>
            )}
            <div className="parts-to-buy-form-actions">
              <button type="button" className="secondary" onClick={cancelForm}>
                Cancel
              </button>
              <button type="submit" disabled={saving}>
                Continue with employee verification
              </button>
            </div>
          </form>
        </section>
      )}

      {pendingAction?.kind === "remove" && (
        <p className="parts-to-buy-delete-warning" role="note">
          This manual entry will be permanently deleted. It cannot be restored.
        </p>
      )}
      <ManagerCredentialsDialog
        open={pendingAction !== null}
        busy={saving}
        error={dialogError}
        credentialRole="Employee"
        onCancel={cancelProtectedAction}
        onSubmit={confirmProtectedAction}
      />
    </section>
  );
}

function formatDate(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : dateFormatter.format(date);
}
