import { useEffect, useMemo, useState, type FormEvent } from "react";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import {
  searchCatalogueItems,
  searchDevices,
  searchFaults,
  type CatalogueOption,
  type DeviceOption,
  type FaultOption,
} from "./serviceOrderCreationApi";
import type { ServiceOrderDetail } from "./serviceOrderDetailApi";
import { updateServiceOrder } from "./serviceOrderEditApi";

type EditableLine = {
  id?: string;
  catalogItemId: string;
  quantity: number;
  unitPrice: number;
  discount: number;
  itemType: string;
  name: string;
};
type Props = {
  detail: ServiceOrderDetail;
  onSaved: () => void;
  onCancel: () => void;
};

export default function EditServiceOrderPanel({
  detail,
  onSaved,
  onCancel,
}: Props) {
  const [devices, setDevices] = useState<DeviceOption[]>([]);
  const [catalogue, setCatalogue] = useState<CatalogueOption[]>([]);
  const [faults, setFaults] = useState<FaultOption[]>([]);
  const [deviceSearch, setDeviceSearch] = useState("");
  const [catalogueSearch, setCatalogueSearch] = useState("");
  const [faultSearch, setFaultSearch] = useState("");
  const [deviceMode, setDeviceMode] = useState<"existing" | "new">("existing");
  const [deviceId, setDeviceId] = useState(detail.device.id);
  const [newDevice, setNewDevice] = useState({
    brand: "",
    model: "",
    serialNumber: "",
  });
  const [faultIds, setFaultIds] = useState(
    detail.faults.map((fault) => fault.faultId),
  );
  const [lines, setLines] = useState<EditableLine[]>(
    detail.items.map((item) => ({
      id: item.id,
      catalogItemId: item.catalogItemId,
      quantity: item.quantity,
      unitPrice: item.unitPrice,
      discount: item.discount,
      itemType: item.itemType,
      name: item.nameSnapshot,
    })),
  );
  const [selectedCatalogueId, setSelectedCatalogueId] = useState("");
  const [newLineQuantity, setNewLineQuantity] = useState("1");
  const [badSector, setBadSector] = useState(
    detail.badSector?.toString() ?? "",
  );
  const [note, setNote] = useState("");
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [dialogOpen, setDialogOpen] = useState(false);
  const [saving, setSaving] = useState(false);
  const [idempotencyKey, setIdempotencyKey] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    void Promise.all([
      searchDevices("", controller.signal),
      searchCatalogueItems("", controller.signal),
      searchFaults("", controller.signal),
    ])
      .then(([deviceRows, catalogueRows, faultRows]) => {
        setDevices(deviceRows);
        setCatalogue(catalogueRows);
        setFaults(faultRows);
      })
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name !== "AbortError")
          setError(cause.message);
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, []);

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

  const selectedCatalogue = catalogue.find(
    (item) => item.id === selectedCatalogueId,
  );
  const requiresBadSector = useMemo(
    () =>
      lines.some((line) => {
        const item = catalogue.find(
          (candidate) => candidate.id === line.catalogItemId,
        );
        return item?.kind === "SERVICE" && item.requiresBadSectorCount;
      }),
    [catalogue, lines],
  );

  function markChanged() {
    setIdempotencyKey(null);
    setError(null);
  }
  function toggleFault(id: string, checked: boolean) {
    markChanged();
    setFaultIds((current) =>
      checked ? [...current, id] : current.filter((value) => value !== id),
    );
  }
  function addLine() {
    if (!selectedCatalogue || detail.lineEditsLocked) return;
    const quantity = Number(newLineQuantity);
    if (
      !Number.isSafeInteger(quantity) ||
      quantity < 1 ||
      (selectedCatalogue.kind === "SERVICE" && quantity !== 1)
    ) {
      setError(
        selectedCatalogue.kind === "SERVICE"
          ? "Service quantity must be 1."
          : "Quantity must be a positive whole number.",
      );
      return;
    }
    markChanged();
    setLines((current) => [
      ...current,
      {
        catalogItemId: selectedCatalogue.id,
        quantity,
        unitPrice: selectedCatalogue.listPrice,
        discount: 0,
        itemType: selectedCatalogue.kind,
        name: selectedCatalogue.name,
      },
    ]);
    setSelectedCatalogueId("");
    setNewLineQuantity("1");
  }
  function updateLine(index: number, patch: Partial<EditableLine>) {
    markChanged();
    setLines((current) =>
      current.map((line, lineIndex) =>
        lineIndex === index ? { ...line, ...patch } : line,
      ),
    );
  }
  function chooseLineCatalogue(index: number, id: string) {
    const item = catalogue.find((candidate) => candidate.id === id);
    if (!item) return;
    updateLine(index, {
      catalogItemId: item.id,
      itemType: item.kind,
      name: item.name,
      unitPrice: item.listPrice,
      quantity: item.kind === "SERVICE" ? 1 : lines[index].quantity,
    });
  }
  function requestSave(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (saving) return;
    if (deviceMode === "existing" && !deviceId) {
      setError("Select a device.");
      return;
    }
    if (
      deviceMode === "new" &&
      (!newDevice.brand.trim() ||
        !newDevice.model.trim() ||
        !newDevice.serialNumber.trim())
    ) {
      setError("Device brand, model and serial number are required.");
      return;
    }
    if (faultIds.length === 0 || lines.length === 0) {
      setError(
        "At least one reported fault and one Product or Service line are required.",
      );
      return;
    }
    if (
      requiresBadSector &&
      (badSector.trim() === "" ||
        !Number.isSafeInteger(Number(badSector)) ||
        Number(badSector) < 0)
    ) {
      setError(
        "Enter a non-negative whole-number HDD bad-sector count for the selected Service.",
      );
      return;
    }
    if (
      badSector.trim() !== "" &&
      (!Number.isSafeInteger(Number(badSector)) || Number(badSector) < 0)
    ) {
      setError("Bad-sector count must be a non-negative whole number.");
      return;
    }
    if (
      lines.some(
        (line) =>
          !Number.isSafeInteger(line.quantity) ||
          line.quantity < 1 ||
          line.unitPrice < 0 ||
          line.discount < 0 ||
          line.discount > line.quantity * line.unitPrice ||
          (line.itemType === "SERVICE" && line.quantity !== 1),
      )
    ) {
      setError("Check line quantities, prices and discounts.");
      return;
    }
    setError(null);
    setIdempotencyKey(crypto.randomUUID());
    setDialogOpen(true);
  }
  async function confirmSave(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (!idempotencyKey || saving) return false;
    setSaving(true);
    setError(null);
    try {
      await updateServiceOrder(
        detail.id,
        {
          ...(deviceMode === "existing" ? { deviceId } : { newDevice }),
          faultIds,
          lines: lines.map((line) => ({
            ...(line.id ? { id: line.id } : {}),
            catalogItemId: line.catalogItemId,
            quantity: line.quantity,
            unitPrice: line.unitPrice,
            discount: line.discount,
          })),
          badSector: badSector.trim() === "" ? null : Number(badSector),
          note: note.trim() || null,
        },
        credentials,
        idempotencyKey,
      );
      setDialogOpen(false);
      onSaved();
      return true;
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The ServiceOrder could not be updated.",
      );
      return false;
    } finally {
      setSaving(false);
    }
  }

  return (
    <section
      className="service-order-detail-section"
      aria-label="Edit Service Order"
    >
      <h4>Edit Service Order</h4>
      <p className="form-help">
        Customer details are read-only here. Update customer master data through
        Customers.
      </p>
      {loading && (
        <p role="status">Loading device, catalogue and fault options…</p>
      )}
      {error && (
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
      )}
      <form className="service-order-create-grid" onSubmit={requestSave}>
        <fieldset className="service-order-create-fieldset">
          <legend>Device</legend>
          <label>
            <input
              type="radio"
              checked={deviceMode === "existing"}
              onChange={() => {
                markChanged();
                setDeviceMode("existing");
              }}
            />{" "}
            Select existing device
          </label>
          <label>
            <input
              type="radio"
              checked={deviceMode === "new"}
              onChange={() => {
                markChanged();
                setDeviceMode("new");
              }}
            />{" "}
            Register new device
          </label>
          {deviceMode === "existing" ? (
            <>
              <label className="auth-field">
                Search device
                <input
                  type="search"
                  value={deviceSearch}
                  onChange={(event) =>
                    setDeviceSearch(event.currentTarget.value)
                  }
                  placeholder="Brand, model or serial number"
                />
              </label>
              <label className="auth-field">
                Device
                <select
                  value={deviceId}
                  onChange={(event) => {
                    markChanged();
                    setDeviceId(event.currentTarget.value);
                  }}
                  required
                >
                  <option value="">Select device</option>
                  {!devices.some(
                    (device) => device.id === detail.device.id,
                  ) && (
                    <option value={detail.device.id}>
                      {detail.device.brand} {detail.device.model} ·{" "}
                      {detail.device.serialNumber}
                    </option>
                  )}
                  {devices.map((device) => (
                    <option key={device.id} value={device.id}>
                      {device.brand} {device.model} · {device.serialNumber}
                    </option>
                  ))}
                </select>
              </label>
            </>
          ) : (
            <>
              <label className="auth-field">
                Brand
                <input
                  value={newDevice.brand}
                  onChange={(event) => {
                    markChanged();
                    setNewDevice({
                      ...newDevice,
                      brand: event.currentTarget.value,
                    });
                  }}
                  required
                />
              </label>
              <label className="auth-field">
                Model
                <input
                  value={newDevice.model}
                  onChange={(event) => {
                    markChanged();
                    setNewDevice({
                      ...newDevice,
                      model: event.currentTarget.value,
                    });
                  }}
                  required
                />
              </label>
              <label className="auth-field">
                Serial number
                <input
                  value={newDevice.serialNumber}
                  onChange={(event) => {
                    markChanged();
                    setNewDevice({
                      ...newDevice,
                      serialNumber: event.currentTarget.value,
                    });
                  }}
                  required
                />
              </label>
            </>
          )}
        </fieldset>
        <fieldset className="service-order-create-fieldset">
          <legend>Reported faults</legend>
          <label className="auth-field">
            Search faults
            <input
              type="search"
              value={faultSearch}
              onChange={(event) => setFaultSearch(event.currentTarget.value)}
              placeholder="Search fault descriptions"
            />
          </label>
          <div className="service-order-create-options">
            {faults.map((fault: FaultOption) => (
              <label key={fault.id}>
                <input
                  type="checkbox"
                  checked={faultIds.includes(fault.id)}
                  onChange={(event) =>
                    toggleFault(fault.id, event.currentTarget.checked)
                  }
                />
                {fault.code} · {fault.description}
              </label>
            ))}
            {detail.faults
              .filter(
                (fault) =>
                  !faults.some((option) => option.id === fault.faultId),
              )
              .map((fault) => (
                <label key={fault.faultId}>
                  <input
                    type="checkbox"
                    checked={faultIds.includes(fault.faultId)}
                    onChange={(event) =>
                      toggleFault(fault.faultId, event.currentTarget.checked)
                    }
                  />
                  {fault.descriptionSnapshot}
                </label>
              ))}
          </div>
        </fieldset>
        <fieldset className="service-order-create-fieldset">
          <legend>Product and Service lines</legend>
          {detail.lineEditsLocked ? (
            <p className="form-help">
              Lines and prices are locked after the first stock reservation or
              recorded payment. Other ServiceOrder details remain editable.
            </p>
          ) : (
            <>
              <label className="auth-field">
                Search catalogue
                <input
                  type="search"
                  value={catalogueSearch}
                  onChange={(event) =>
                    setCatalogueSearch(event.currentTarget.value)
                  }
                  placeholder="Product or Service name"
                />
              </label>
              <label className="auth-field">
                Add catalogue item
                <select
                  value={selectedCatalogueId}
                  onChange={(event) =>
                    setSelectedCatalogueId(event.currentTarget.value)
                  }
                >
                  <option value="">Select item</option>
                  {catalogue.map((item) => (
                    <option key={item.id} value={item.id}>
                      {item.kind} · {item.name} · {item.listPrice.toFixed(2)}
                    </option>
                  ))}
                </select>
              </label>
              <label className="auth-field">
                Quantity
                <input
                  type="number"
                  min={1}
                  step={1}
                  value={newLineQuantity}
                  onChange={(event) =>
                    setNewLineQuantity(event.currentTarget.value)
                  }
                  disabled={selectedCatalogue?.kind === "SERVICE"}
                />
              </label>
              <button
                type="button"
                className="secondary"
                onClick={addLine}
                disabled={!selectedCatalogue}
              >
                Add line
              </button>
            </>
          )}
          {lines.map((line, index) => (
            <div
              className="service-order-inline-form"
              key={line.id ?? `new-${index}`}
            >
              <strong>{line.name}</strong>
              {!detail.lineEditsLocked && (
                <>
                  <label className="auth-field">
                    Catalogue item
                    <select
                      value={line.catalogItemId}
                      onChange={(event) =>
                        chooseLineCatalogue(index, event.currentTarget.value)
                      }
                    >
                      {!catalogue.some(
                        (item) => item.id === line.catalogItemId,
                      ) && (
                        <option value={line.catalogItemId}>{line.name}</option>
                      )}
                      {catalogue.map((item) => (
                        <option key={item.id} value={item.id}>
                          {item.kind} · {item.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="auth-field">
                    Quantity
                    <input
                      type="number"
                      min={1}
                      step={1}
                      value={line.quantity}
                      disabled={line.itemType === "SERVICE"}
                      onChange={(event) =>
                        updateLine(index, {
                          quantity: Number(event.currentTarget.value),
                        })
                      }
                    />
                  </label>
                  <label className="auth-field">
                    Unit price
                    <input
                      type="number"
                      min={0}
                      step="0.01"
                      value={line.unitPrice}
                      onChange={(event) =>
                        updateLine(index, {
                          unitPrice: Number(event.currentTarget.value),
                        })
                      }
                    />
                  </label>
                  <label className="auth-field">
                    Discount
                    <input
                      type="number"
                      min={0}
                      step="0.01"
                      value={line.discount}
                      onChange={(event) =>
                        updateLine(index, {
                          discount: Number(event.currentTarget.value),
                        })
                      }
                    />
                  </label>
                  <button
                    type="button"
                    className="secondary"
                    onClick={() => {
                      markChanged();
                      setLines((current) =>
                        current.filter((_, lineIndex) => lineIndex !== index),
                      );
                    }}
                  >
                    Remove line
                  </button>
                </>
              )}
              <span>
                {line.quantity} × {line.unitPrice.toFixed(2)} · Discount{" "}
                {line.discount.toFixed(2)}
              </span>
            </div>
          ))}
        </fieldset>
        <fieldset className="service-order-create-fieldset">
          <legend>HDD bad-sector count</legend>
          <label className="auth-field">
            Bad-sector count{requiresBadSector && " (required)"}
            <input
              type="number"
              min={0}
              step={1}
              value={badSector}
              onChange={(event) => {
                markChanged();
                setBadSector(event.currentTarget.value);
              }}
            />
          </label>
        </fieldset>
        <fieldset className="service-order-create-fieldset">
          <legend>Update note</legend>
          <label className="auth-field">
            Optional note
            <textarea
              rows={3}
              maxLength={1000}
              value={note}
              onChange={(event) => {
                markChanged();
                setNote(event.currentTarget.value);
              }}
            />
          </label>
        </fieldset>
        <div className="dialog-actions">
          <button type="submit" disabled={saving || loading}>
            Review and save
          </button>
          <button
            type="button"
            className="secondary"
            onClick={onCancel}
            disabled={saving}
          >
            Cancel
          </button>
        </div>
      </form>
      <ManagerCredentialsDialog
        open={dialogOpen}
        busy={saving}
        error={error}
        credentialRole="Employee"
        onCancel={() => {
          if (!saving) setDialogOpen(false);
        }}
        onSubmit={confirmSave}
      />
    </section>
  );
}
