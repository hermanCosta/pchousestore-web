import { useEffect, useMemo, useState, type FormEvent } from "react";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import {
  createCustomer,
  createServiceOrder,
  searchCatalogueItems,
  searchCustomers,
  searchDevices,
  searchFaults,
  type CatalogueOption,
  type CustomerOption,
  type DeviceOption,
  type FaultOption,
} from "./serviceOrderCreationApi";

type Props = { onCreated: (displayNumber: number) => void };

type OrderLine = {
  catalogueItemId: string;
  quantity: number;
  item: CatalogueOption;
};

const money = new Intl.NumberFormat("en-IE", {
  style: "currency",
  currency: "EUR",
});

export default function CreateServiceOrder({ onCreated }: Props) {
  const [customers, setCustomers] = useState<CustomerOption[]>([]);
  const [devices, setDevices] = useState<DeviceOption[]>([]);
  const [catalogue, setCatalogue] = useState<CatalogueOption[]>([]);
  const [faults, setFaults] = useState<FaultOption[]>([]);
  const [customerSearch, setCustomerSearch] = useState("");
  const [deviceSearch, setDeviceSearch] = useState("");
  const [catalogueSearch, setCatalogueSearch] = useState("");
  const [faultSearch, setFaultSearch] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [deviceMode, setDeviceMode] = useState<"new" | "existing">("new");
  const [deviceId, setDeviceId] = useState("");
  const [newDevice, setNewDevice] = useState({
    brand: "",
    model: "",
    serialNumber: "",
  });
  const [faultIds, setFaultIds] = useState<string[]>([]);
  const [lines, setLines] = useState<OrderLine[]>([]);
  const [catalogueItemId, setCatalogueItemId] = useState("");
  const [quantity, setQuantity] = useState("1");
  const [badSector, setBadSector] = useState("");
  const [initialNote, setInitialNote] = useState("");
  const [customerFormOpen, setCustomerFormOpen] = useState(false);
  const [customerForm, setCustomerForm] = useState({
    firstName: "",
    lastName: "",
    phone: "",
    isInternational: false,
    email: "",
  });
  const [loading, setLoading] = useState(true);
  const [savingCustomer, setSavingCustomer] = useState(false);
  const [customerError, setCustomerError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [credentialError, setCredentialError] = useState<string | null>(null);
  const [credentialOpen, setCredentialOpen] = useState(false);
  const [saving, setSaving] = useState(false);
  const [idempotencyKey, setIdempotencyKey] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    void Promise.all([
      searchCustomers("", controller.signal),
      searchDevices("", controller.signal),
      searchCatalogueItems("", controller.signal),
      searchFaults("", controller.signal),
    ])
      .then(([customerRows, deviceRows, catalogueRows, faultRows]) => {
        setCustomers(customerRows);
        setDevices(deviceRows);
        setCatalogue(catalogueRows);
        setFaults(faultRows);
      })
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Booking data could not be loaded.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    const timeout = window.setTimeout(() => {
      void searchCustomers(customerSearch, controller.signal)
        .then(setCustomers)
        .catch((cause: unknown) => {
          if (cause instanceof Error && cause.name !== "AbortError")
            setError(cause.message);
        });
    }, 250);
    return () => {
      window.clearTimeout(timeout);
      controller.abort();
    };
  }, [customerSearch]);

  useEffect(() => {
    const controller = new AbortController();
    const timeout = window.setTimeout(() => {
      void searchDevices(deviceSearch, controller.signal)
        .then(setDevices)
        .catch((cause: unknown) => {
          if (cause instanceof Error && cause.name !== "AbortError")
            setError(cause.message);
        });
    }, 250);
    return () => {
      window.clearTimeout(timeout);
      controller.abort();
    };
  }, [deviceSearch]);

  useEffect(() => {
    const controller = new AbortController();
    const timeout = window.setTimeout(() => {
      void searchCatalogueItems(catalogueSearch, controller.signal)
        .then(setCatalogue)
        .catch((cause: unknown) => {
          if (cause instanceof Error && cause.name !== "AbortError")
            setError(cause.message);
        });
    }, 250);
    return () => {
      window.clearTimeout(timeout);
      controller.abort();
    };
  }, [catalogueSearch]);

  useEffect(() => {
    const controller = new AbortController();
    const timeout = window.setTimeout(() => {
      void searchFaults(faultSearch, controller.signal)
        .then(setFaults)
        .catch((cause: unknown) => {
          if (cause instanceof Error && cause.name !== "AbortError")
            setError(cause.message);
        });
    }, 250);
    return () => {
      window.clearTimeout(timeout);
      controller.abort();
    };
  }, [faultSearch]);

  const selectedCatalogueItems = useMemo(
    () => lines.map((line) => ({ line, item: line.item })),
    [lines],
  );
  const requiresBadSector = selectedCatalogueItems.some(
    ({ item }) => item?.kind === "SERVICE" && item.requiresBadSectorCount,
  );
  const total = selectedCatalogueItems.reduce(
    (sum, entry) => sum + (entry.item?.listPrice ?? 0) * entry.line.quantity,
    0,
  );

  function changed() {
    setIdempotencyKey(null);
    setError(null);
    setCredentialError(null);
  }

  function toggleFault(id: string, checked: boolean) {
    changed();
    setFaultIds((current) =>
      checked ? [...current, id] : current.filter((value) => value !== id),
    );
  }

  function addLine() {
    const item = catalogue.find(
      (candidate) => candidate.id === catalogueItemId,
    );
    const parsedQuantity = Number(quantity);
    if (!item || !Number.isSafeInteger(parsedQuantity) || parsedQuantity < 1) {
      setError(
        "Choose a catalogue item and enter a positive whole-unit quantity.",
      );
      return;
    }
    if (item.kind === "SERVICE" && parsedQuantity !== 1) {
      setError("Service quantity must always be 1.");
      return;
    }
    changed();
    setLines((current) => [
      ...current,
      { catalogueItemId: item.id, quantity: parsedQuantity, item },
    ]);
    setCatalogueItemId("");
    setQuantity("1");
  }

  function removeLine(index: number) {
    changed();
    setLines((current) =>
      current.filter((_, lineIndex) => lineIndex !== index),
    );
  }

  async function saveCustomer(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (savingCustomer) return;
    setSavingCustomer(true);
    setCustomerError(null);
    try {
      const customer = await createCustomer({
        ...customerForm,
        email: customerForm.email.trim() || null,
      });
      setCustomers((current) => [
        customer,
        ...current.filter((item) => item.id !== customer.id),
      ]);
      setCustomerId(customer.id);
      setCustomerSearch(`${customer.firstName} ${customer.lastName}`);
      setCustomerForm({
        firstName: "",
        lastName: "",
        phone: "",
        isInternational: false,
        email: "",
      });
      setCustomerFormOpen(false);
      changed();
    } catch (cause) {
      setCustomerError(
        cause instanceof Error
          ? cause.message
          : "Customer could not be created.",
      );
    } finally {
      setSavingCustomer(false);
    }
  }

  function validateBooking(): boolean {
    if (!customerId) {
      setError("Select a customer before creating the Service Order.");
      return false;
    }
    if (deviceMode === "existing" && !deviceId) {
      setError("Select an existing device or register a new device.");
      return false;
    }
    if (
      deviceMode === "new" &&
      (!newDevice.brand.trim() ||
        !newDevice.model.trim() ||
        !newDevice.serialNumber.trim())
    ) {
      setError("Device brand, model and serial number are required.");
      return false;
    }
    if (faultIds.length === 0) {
      setError("Select at least one reported fault.");
      return false;
    }
    if (lines.length === 0) {
      setError("Add at least one Product or Service line.");
      return false;
    }
    if (
      requiresBadSector &&
      (badSector.trim() === "" ||
        !Number.isSafeInteger(Number(badSector)) ||
        Number(badSector) < 0)
    ) {
      setError(
        "Enter a whole-number HDD bad-sector count for the selected Service.",
      );
      return false;
    }
    if (
      badSector.trim() !== "" &&
      (!Number.isSafeInteger(Number(badSector)) || Number(badSector) < 0)
    ) {
      setError("Bad-sector count must be a non-negative whole number.");
      return false;
    }
    setError(null);
    setCredentialError(null);
    setIdempotencyKey(crypto.randomUUID());
    setCredentialOpen(true);
    return true;
  }

  async function submitBooking(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (saving) return false;
    const key = idempotencyKey ?? crypto.randomUUID();
    setIdempotencyKey(key);
    setSaving(true);
    setCredentialError(null);
    try {
      const created = await createServiceOrder(
        {
          customerId,
          ...(deviceMode === "existing"
            ? { deviceId }
            : {
                newDevice: {
                  brand: newDevice.brand.trim(),
                  model: newDevice.model.trim(),
                  serialNumber: newDevice.serialNumber.trim(),
                },
              }),
          faultIds,
          lines: lines.map((line) => ({
            catalogueItemId: line.catalogueItemId,
            quantity: line.quantity,
            discount: 0,
          })),
          badSector: badSector.trim() === "" ? null : Number(badSector),
          initialNote: initialNote.trim() || null,
          employeeCode: credentials.employeeCode,
          employeePassword: credentials.password,
        },
        key,
      );
      setCredentialOpen(false);
      onCreated(created.displayNumber);
      return true;
    } catch (cause) {
      setCredentialError(
        cause instanceof Error
          ? cause.message
          : "The Service Order could not be created.",
      );
      return false;
    } finally {
      setSaving(false);
    }
  }

  return (
    <section className="service-order-create" aria-label="Create service order">
      <div className="service-order-create-heading">
        <div>
          <h2>Create Service Order</h2>
          <p>Register the customer, device, reported faults and work items.</p>
        </div>
        <span className="service-order-create-total">
          Estimated total: {money.format(total)}
        </span>
      </div>

      {error && (
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
      )}
      {loading && (
        <p className="form-help" role="status">
          Loading customers and catalogues…
        </p>
      )}

      <div className="service-order-create-grid">
        <fieldset className="service-order-create-fieldset">
          <legend>1. Customer</legend>
          <label className="auth-field">
            Search customer
            <input
              type="search"
              value={customerSearch}
              placeholder="Name, phone or email"
              onChange={(event) => {
                changed();
                setCustomerSearch(event.currentTarget.value);
                setCustomerId("");
              }}
            />
          </label>
          <label className="auth-field">
            Select customer
            <select
              required
              value={customerId}
              onChange={(event) => {
                changed();
                setCustomerId(event.currentTarget.value);
              }}
            >
              <option value="">Choose a customer</option>
              {customers.map((customer) => (
                <option key={customer.id} value={customer.id}>
                  {customer.firstName} {customer.lastName} · {customer.phone}
                </option>
              ))}
            </select>
          </label>
          <button
            className="secondary"
            type="button"
            onClick={() => setCustomerFormOpen((value) => !value)}
          >
            {customerFormOpen ? "Cancel new customer" : "Create customer"}
          </button>
          {customerFormOpen && (
            <form
              className="service-order-inline-form"
              onSubmit={(event) => void saveCustomer(event)}
            >
              {customerError && (
                <p className="service-order-list-error" role="alert">
                  {customerError}
                </p>
              )}
              <label className="auth-field">
                First name
                <input
                  required
                  maxLength={200}
                  value={customerForm.firstName}
                  onChange={(event) =>
                    setCustomerForm({
                      ...customerForm,
                      firstName: event.target.value,
                    })
                  }
                />
              </label>
              <label className="auth-field">
                Last name
                <input
                  required
                  maxLength={200}
                  value={customerForm.lastName}
                  onChange={(event) =>
                    setCustomerForm({
                      ...customerForm,
                      lastName: event.target.value,
                    })
                  }
                />
              </label>
              <label className="auth-field">
                Phone
                <input
                  required
                  maxLength={80}
                  value={customerForm.phone}
                  onChange={(event) =>
                    setCustomerForm({
                      ...customerForm,
                      phone: event.target.value,
                    })
                  }
                />
              </label>
              <label className="service-order-checkbox">
                <input
                  type="checkbox"
                  checked={customerForm.isInternational}
                  onChange={(event) =>
                    setCustomerForm({
                      ...customerForm,
                      isInternational: event.target.checked,
                    })
                  }
                />
                International number
              </label>
              <label className="auth-field">
                Email (optional)
                <input
                  type="email"
                  maxLength={320}
                  value={customerForm.email}
                  onChange={(event) =>
                    setCustomerForm({
                      ...customerForm,
                      email: event.target.value,
                    })
                  }
                />
              </label>
              <button type="submit" disabled={savingCustomer}>
                {savingCustomer ? "Creating…" : "Save and select customer"}
              </button>
            </form>
          )}
        </fieldset>

        <fieldset className="service-order-create-fieldset">
          <legend>2. Device</legend>
          <div className="service-order-choice">
            <label>
              <input
                type="radio"
                name="deviceMode"
                checked={deviceMode === "new"}
                onChange={() => {
                  changed();
                  setDeviceMode("new");
                  setDeviceId("");
                }}
              />
              Register new device
            </label>
            <label>
              <input
                type="radio"
                name="deviceMode"
                checked={deviceMode === "existing"}
                onChange={() => {
                  changed();
                  setDeviceMode("existing");
                }}
              />
              Select existing device
            </label>
          </div>
          {deviceMode === "new" ? (
            <div className="service-order-inline-form">
              <label className="auth-field">
                Brand
                <input
                  required
                  maxLength={200}
                  value={newDevice.brand}
                  onChange={(event) => {
                    changed();
                    setNewDevice({ ...newDevice, brand: event.target.value });
                  }}
                />
              </label>
              <label className="auth-field">
                Model
                <input
                  required
                  maxLength={200}
                  value={newDevice.model}
                  onChange={(event) => {
                    changed();
                    setNewDevice({ ...newDevice, model: event.target.value });
                  }}
                />
              </label>
              <label className="auth-field">
                Serial number
                <input
                  required
                  maxLength={200}
                  value={newDevice.serialNumber}
                  onChange={(event) => {
                    changed();
                    setNewDevice({
                      ...newDevice,
                      serialNumber: event.target.value,
                    });
                  }}
                />
              </label>
            </div>
          ) : (
            <div className="service-order-inline-form">
              <label className="auth-field">
                Search existing devices
                <input
                  type="search"
                  value={deviceSearch}
                  placeholder="Brand, model or serial number"
                  onChange={(event) => setDeviceSearch(event.target.value)}
                />
              </label>
              <label className="auth-field">
                Select device
                <select
                  value={deviceId}
                  onChange={(event) => {
                    changed();
                    setDeviceId(event.target.value);
                  }}
                >
                  <option value="">Choose a device</option>
                  {devices.map((device) => (
                    <option key={device.id} value={device.id}>
                      {device.brand} {device.model} · SN: {device.serialNumber}
                    </option>
                  ))}
                </select>
              </label>
              {devices.length === 0 && (
                <p className="form-help">
                  No matching active devices. Register a new device instead.
                </p>
              )}
            </div>
          )}
        </fieldset>

        <fieldset className="service-order-create-fieldset">
          <legend>3. Reported faults</legend>
          <label className="auth-field">
            Search faults
            <input
              type="search"
              value={faultSearch}
              onChange={(event) => setFaultSearch(event.target.value)}
              placeholder="Search fault descriptions"
            />
          </label>
          <div className="service-order-option-list">
            {faults.map((fault) => (
              <label key={fault.id} className="service-order-checkbox">
                <input
                  type="checkbox"
                  checked={faultIds.includes(fault.id)}
                  onChange={(event) =>
                    toggleFault(fault.id, event.target.checked)
                  }
                />
                <span>
                  {fault.description} <small>{fault.code}</small>
                </span>
              </label>
            ))}
            {faults.length === 0 && (
              <p className="form-help">No active faults match this search.</p>
            )}
          </div>
        </fieldset>

        <fieldset className="service-order-create-fieldset">
          <legend>4. Products and Services</legend>
          <label className="auth-field">
            Search catalogue
            <input
              type="search"
              value={catalogueSearch}
              onChange={(event) => setCatalogueSearch(event.target.value)}
              placeholder="Product or Service name"
            />
          </label>
          <label className="auth-field">
            Catalogue item
            <select
              value={catalogueItemId}
              onChange={(event) => {
                const selected = catalogue.find(
                  (item) => item.id === event.target.value,
                );
                setCatalogueItemId(event.target.value);
                if (selected?.kind === "SERVICE") setQuantity("1");
              }}
            >
              <option value="">Choose a Product or Service</option>
              {catalogue.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.kind} · {item.name} · {money.format(item.listPrice)}
                </option>
              ))}
            </select>
          </label>
          <div className="service-order-add-line">
            <label className="auth-field">
              Quantity
              <input
                type="number"
                min="1"
                step="1"
                value={quantity}
                disabled={
                  catalogue.find((item) => item.id === catalogueItemId)
                    ?.kind === "SERVICE"
                }
                onChange={(event) => setQuantity(event.target.value)}
              />
            </label>
            <button type="button" className="secondary" onClick={addLine}>
              Add item
            </button>
          </div>
          <div className="service-order-lines">
            {selectedCatalogueItems.map(({ line, item }, index) => (
              <div
                className="service-order-line"
                key={`${line.catalogueItemId}-${index}`}
              >
                <span>
                  {item ? `${item.kind} · ${item.name}` : "Catalogue item"} ×
                  {line.quantity}
                </span>
                <strong>
                  {money.format((item.listPrice ?? 0) * line.quantity)}
                </strong>
                <button
                  type="button"
                  className="secondary"
                  aria-label={`Remove ${item?.name ?? "item"}`}
                  onClick={() => removeLine(index)}
                >
                  Remove
                </button>
              </div>
            ))}
            {lines.length === 0 && (
              <p className="form-help">Add at least one Product or Service.</p>
            )}
          </div>
        </fieldset>
      </div>

      <div className="service-order-create-extras">
        <label className="auth-field">
          HDD bad-sector count{" "}
          {requiresBadSector ? "(required for selected Service)" : "(optional)"}
          <input
            type="number"
            min="0"
            step="1"
            value={badSector}
            required={requiresBadSector}
            onChange={(event) => {
              changed();
              setBadSector(event.target.value);
            }}
          />
        </label>
        <label className="auth-field">
          Initial note (optional)
          <textarea
            rows={3}
            maxLength={5000}
            value={initialNote}
            onChange={(event) => {
              changed();
              setInitialNote(event.target.value);
            }}
          />
        </label>
      </div>

      <div className="service-order-create-actions">
        <button
          type="button"
          onClick={validateBooking}
          disabled={loading || saving}
        >
          Verify employee and create Service Order
        </button>
      </div>

      <ManagerCredentialsDialog
        open={credentialOpen}
        busy={saving}
        error={credentialError}
        credentialRole="Employee"
        onCancel={() => {
          if (saving) return;
          setCredentialOpen(false);
          setCredentialError(null);
        }}
        onSubmit={submitBooking}
      />
    </section>
  );
}
