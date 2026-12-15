import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type FormEvent,
} from "react";
import {
  createSale,
  listSales,
  searchSaleCatalogue,
  searchSaleCustomers,
  type SaleCreated,
  type SaleListItem,
} from "./salesApi";

type Customer = {
  id: string;
  firstName: string;
  lastName: string;
  phone: string;
  phoneE164: string;
  isActive: boolean;
};

type CatalogueItem = {
  id: string;
  kind: "PRODUCT" | "SERVICE";
  name: string;
  listPrice: number;
  inventoryTrackingMode: string | null;
  isActive: boolean;
};

type DraftLine = {
  catalogueItem: CatalogueItem;
  quantity: number;
};

const currency = new Intl.NumberFormat("en-IE", {
  style: "currency",
  currency: "EUR",
});

export default function Sales() {
  const [sales, setSales] = useState<SaleListItem[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [totalPages, setTotalPages] = useState(0);
  const [page, setPage] = useState(1);
  const [refreshVersion, setRefreshVersion] = useState(0);
  const [search, setSearch] = useState("");
  const [appliedSearch, setAppliedSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [customerSearch, setCustomerSearch] = useState("");
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [selectedCustomer, setSelectedCustomer] =
    useState<Customer | null>(null);
  const [catalogueSearch, setCatalogueSearch] = useState("");
  const [catalogueItems, setCatalogueItems] = useState<CatalogueItem[]>([]);
  const [lines, setLines] = useState<DraftLine[]>([]);
  const [employeeCode, setEmployeeCode] = useState("");
  const [employeePassword, setEmployeePassword] = useState("");
  const idempotencyKey = useRef<string | null>(null);

  const invalidateIdempotency = () => {
    idempotencyKey.current = null;
  };

  const loadSales = useCallback(async () => {
    setLoading(true);
    setError(null);

    try {
      const result = await listSales({
        search: appliedSearch,
        status: statusFilter,
        page,
        pageSize: 20,
      });
      setSales(result.items);
      setTotalCount(result.totalCount);
      setTotalPages(result.totalPages);
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Sales could not be loaded.",
      );
    } finally {
      setLoading(false);
    }
  }, [page, appliedSearch, statusFilter, refreshVersion]);

  useEffect(() => {
    void loadSales();
  }, [loadSales]);

  async function loadCustomers(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    try {
      const result = await searchSaleCustomers(customerSearch.trim());
      setCustomers(result.items.filter((customer) => customer.isActive));
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Customers could not be searched.",
      );
    }
  }

  async function loadCatalogue(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    try {
      const result = await searchSaleCatalogue(catalogueSearch.trim());
      setCatalogueItems(
        result.items.filter(
          (item) =>
            item.isActive &&
            !(
              item.kind === "PRODUCT" &&
              item.inventoryTrackingMode === "SERIALIZED_UNIT"
            ),
        ),
      );
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Catalogue could not be searched.",
      );
    }
  }

  function addLine(item: CatalogueItem) {
    invalidateIdempotency();
    setLines((current) => {
      const existing = current.find(
        (line) => line.catalogueItem.id === item.id,
      );

      if (existing) {
        return current.map((line) =>
          line.catalogueItem.id === item.id
            ? { ...line, quantity: line.quantity + 1 }
            : line,
        );
      }

      return [...current, { catalogueItem: item, quantity: 1 }];
    });
  }

  function updateQuantity(itemId: string, quantity: number) {
    invalidateIdempotency();
    setLines((current) =>
      current.map((line) =>
        line.catalogueItem.id === itemId ? { ...line, quantity } : line,
      ),
    );
  }

  function removeLine(itemId: string) {
    invalidateIdempotency();
    setLines((current) =>
      current.filter((line) => line.catalogueItem.id !== itemId),
    );
  }

  const total = useMemo(
    () =>
      lines.reduce(
        (sum, line) =>
          sum + line.catalogueItem.listPrice * line.quantity,
        0,
      ),
    [lines],
  );

  async function submitSale(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    if (busy) return;

    if (!selectedCustomer) {
      setError("Select a customer before creating the Sale.");
      return;
    }

    if (
      lines.length === 0 ||
      lines.some(
        (line) =>
          !Number.isInteger(line.quantity) || line.quantity <= 0,
      )
    ) {
      setError(
        "Add at least one line with a positive whole-number quantity.",
      );
      return;
    }

    if (!employeeCode.trim() || !employeePassword) {
      setError(
        "Enter your employee code and password to authorize this operation.",
      );
      return;
    }

    idempotencyKey.current ??= crypto.randomUUID();
    setBusy(true);
    setError(null);
    setNotice(null);

    try {
      const result: SaleCreated = await createSale(
        selectedCustomer.id,
        lines.map((line) => ({
          catalogueItemId: line.catalogueItem.id,
          quantity: line.quantity,
        })),
        {
          employeeCode: employeeCode.trim(),
          password: employeePassword,
        },
        idempotencyKey.current,
      );

      setNotice(
        [
          `Sale #${result.id} created successfully.`,
          `Total: ${currency.format(result.total)}.`,
        ].join(" "),
      );
      idempotencyKey.current = null;
      setSelectedCustomer(null);
      setCustomerSearch("");
      setCustomers([]);
      setCatalogueSearch("");
      setCatalogueItems([]);
      setLines([]);
      setEmployeeCode("");
      setEmployeePassword("");
      setPage(1);
      setAppliedSearch("");
      setSearch("");
      setRefreshVersion((value) => value + 1);
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The Sale could not be created.",
      );
    } finally {
      setEmployeePassword("");
      setBusy(false);
    }
  }

  return (
    <section className="sales-workspace" aria-label="Sales workspace">
      <section className="sales-panel">
        <div className="sales-panel-heading">
          <div>
            <h2>Sales</h2>
            <p>Review common sales recorded for the active Shop.</p>
          </div>
          <span className="sales-count">{totalCount} records</span>
        </div>

        <form
          className="sales-toolbar"
          onSubmit={(event) => {
            event.preventDefault();
            setPage(1);
            setAppliedSearch(search.trim());
          }}
        >
          <label className="auth-field">
            Search
            <input
              value={search}
              onChange={(event) => setSearch(event.target.value)}
              placeholder="Sale number, customer or phone"
            />
          </label>
          <label className="auth-field">
            Status
            <select
              value={statusFilter}
              onChange={(event) => {
                setStatusFilter(event.target.value);
                setPage(1);
              }}
            >
              <option value="">All statuses</option>
              <option value="OPEN">Open</option>
              <option value="DELIVERED">Delivered</option>
              <option value="CANCELLED">Cancelled</option>
            </select>
          </label>
          <button type="submit" disabled={loading}>
            Search sales
          </button>
        </form>

        {loading ? (
          <p className="form-help" role="status">
            Loading sales…
          </p>
        ) : sales.length === 0 ? (
          <p className="form-help">No sales found for this Shop.</p>
        ) : (
          <div className="sales-table-wrap">
            <table className="sales-table">
              <thead>
                <tr>
                  <th>Sale</th>
                  <th>Customer</th>
                  <th>Created</th>
                  <th>Lines</th>
                  <th>Status</th>
                  <th>Total</th>
                </tr>
              </thead>
              <tbody>
                {sales.map((sale) => {
                  const statusClassName = [
                    "sales-status",
                    `sales-status-${sale.status.toLowerCase()}`,
                  ].join(" ");

                  return (
                    <tr key={sale.id}>
                      <td>#{sale.id}</td>
                      <td>
                        <strong>{sale.customerName}</strong>
                        <span>{sale.customerPhone}</span>
                      </td>
                      <td>
                        {new Date(sale.createdAtUtc).toLocaleString("en-IE")}
                      </td>
                      <td>{sale.lineCount}</td>
                      <td>
                        <span className={statusClassName}>{sale.status}</span>
                      </td>
                      <td>{currency.format(sale.total)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}

        <div className="sales-pagination">
          <button
            type="button"
            className="secondary"
            disabled={page <= 1 || loading}
            onClick={() => setPage((value) => Math.max(1, value - 1))}
          >
            Previous
          </button>
          <span>Page {page}</span>
          <button
            type="button"
            className="secondary"
            disabled={page >= totalPages || loading}
            onClick={() => setPage((value) => value + 1)}
          >
            Next
          </button>
        </div>
      </section>

      <section className="sales-panel">
        <div className="sales-panel-heading">
          <div>
            <h2>Create a Sale</h2>
            <p>Add a customer and one or more Products or Services.</p>
          </div>
        </div>

        <form className="sales-search-form" onSubmit={loadCustomers}>
          <label className="auth-field">
            Find customer by name or phone
            <input
              value={customerSearch}
              onChange={(event) => setCustomerSearch(event.target.value)}
              placeholder="Customer name or phone"
            />
          </label>
          <button type="submit">Find customer</button>
        </form>

        {customers.length > 0 && (
          <div className="sales-picker" aria-label="Customer results">
            {customers.map((customer) => (
              <button
                type="button"
                key={customer.id}
                className="sales-picker-item"
                onClick={() => {
                  invalidateIdempotency();
                  setSelectedCustomer(customer);
                  setCustomers([]);
                }}
              >
                <strong>
                  {customer.firstName} {customer.lastName}
                </strong>
                <span>{customer.phone || customer.phoneE164}</span>
              </button>
            ))}
          </div>
        )}

        {selectedCustomer && (
          <div className="sales-selected-customer">
            <div>
              <strong>
                {selectedCustomer.firstName} {selectedCustomer.lastName}
              </strong>
              <span>
                {selectedCustomer.phone || selectedCustomer.phoneE164}
              </span>
            </div>
            <button
              type="button"
              className="secondary"
              onClick={() => {
                invalidateIdempotency();
                setSelectedCustomer(null);
              }}
            >
              Change
            </button>
          </div>
        )}

        <form className="sales-search-form" onSubmit={loadCatalogue}>
          <label className="auth-field">
            Find Product or Service
            <input
              value={catalogueSearch}
              onChange={(event) => setCatalogueSearch(event.target.value)}
              placeholder="Name or SKU"
            />
          </label>
          <button type="submit">Find items</button>
        </form>

        {catalogueItems.length > 0 && (
          <div className="sales-picker" aria-label="Catalogue results">
            {catalogueItems.map((item) => (
              <button
                type="button"
                key={item.id}
                className="sales-picker-item"
                onClick={() => addLine(item)}
              >
                <strong>{item.name}</strong>
                <span>
                  {item.kind} · {currency.format(item.listPrice)}
                </span>
              </button>
            ))}
          </div>
        )}

        <form className="sales-create-form" onSubmit={submitSale}>
          <h3>Sale items</h3>
          {lines.length === 0 ? (
            <p className="form-help">No items added yet.</p>
          ) : (
            <div className="sales-lines">
              {lines.map((line) => (
                <div className="sales-line" key={line.catalogueItem.id}>
                  <div>
                    <strong>{line.catalogueItem.name}</strong>
                    <span>
                      {currency.format(line.catalogueItem.listPrice)} each
                    </span>
                  </div>
                  <label className="sales-quantity">
                    Qty
                    <input
                      type="number"
                      min="1"
                      step="1"
                      value={line.quantity}
                      onChange={(event) =>
                        updateQuantity(
                          line.catalogueItem.id,
                          Number(event.target.value),
                        )
                      }
                    />
                  </label>
                  <strong>
                    {currency.format(
                      line.catalogueItem.listPrice * line.quantity,
                    )}
                  </strong>
                  <button
                    type="button"
                    className="secondary"
                    onClick={() => removeLine(line.catalogueItem.id)}
                  >
                    Remove
                  </button>
                </div>
              ))}
            </div>
          )}

          <div className="sales-total">
            <span>Total</span>
            <strong>{currency.format(total)}</strong>
          </div>
          <p className="form-help">
            Payment, balance, stock reservation and delivery are separate
            workflows and are not performed when a Sale is created.
          </p>

          <div className="sales-employee-challenge">
            <label className="auth-field">
              Your employee code
              <input
                autoComplete="username"
                value={employeeCode}
                onChange={(event) => setEmployeeCode(event.target.value)}
                required
              />
            </label>
            <label className="auth-field">
              Your employee password
              <input
                type="password"
                autoComplete="current-password"
                value={employeePassword}
                onChange={(event) => setEmployeePassword(event.target.value)}
                required
              />
            </label>
          </div>
          <button
            type="submit"
            disabled={busy || lines.length === 0 || !selectedCustomer}
          >
            {busy ? "Creating Sale…" : "Create Sale"}
          </button>
        </form>
      </section>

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
    </section>
  );
}
