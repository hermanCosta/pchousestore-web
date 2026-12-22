import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import ServiceOrderPhysicalReturnsPanel from "./ServiceOrderPhysicalReturnsPanel";
import {
  createStockReturn,
  inspectStockReturnLine,
  listStockReturnsForServiceOrder,
} from "../sales/stockReturnsApi";
import type { ServiceOrderDetail } from "./serviceOrderDetailApi";

vi.mock("../sales/stockReturnsApi", () => ({
  createStockReturn: vi.fn(),
  inspectStockReturnLine: vi.fn(),
  listStockReturnsForServiceOrder: vi.fn(),
}));

const detail: ServiceOrderDetail = {
  id: "5001",
  displayNumber: 12,
  status: "CANCELLED",
  technicalOutcome: "NOT_FIXED",
  createdAtUtc: "2026-12-20T10:00:00Z",
  pickedAtUtc: null,
  currencyCode: "EUR",
  badSector: null,
  customer: {
    id: "100",
    displayName: "Test Customer",
    phone: "+353000000000",
    email: null,
  },
  device: {
    id: "200",
    brand: "Dell",
    model: "Latitude",
    serialNumber: "SN-001",
  },
  items: [
    {
      id: "501",
      catalogItemId: "301",
      itemType: "PRODUCT",
      nameSnapshot: "Replacement SSD",
      descriptionSnapshot: null,
      quantity: 2,
      unitPrice: 50,
      discount: 0,
      taxableAmount: 100,
      taxCodeSnapshot: null,
      taxRateSnapshot: null,
      taxAmount: 0,
      lineTotal: 100,
    },
  ],
  faults: [],
  lineEditsLocked: true,
  financial: {
    serviceOrderId: "5001",
    currencyCode: "EUR",
    total: 100,
    balanceDue: 100,
    settledPaymentsTotal: 0,
    appliedDepositsTotal: 0,
    settledRefundsTotal: 0,
    transactions: [],
    deposits: [],
  },
  parts: {
    serviceOrderId: "5001",
    requirements: [
      {
        requirementId: "601",
        serviceOrderItemId: "501",
        productCatalogItemId: "301",
        productName: "Replacement SSD",
        requiredQuantity: 2,
        blocksWork: true,
        status: "CONSUMED",
        reservedQuantity: 2,
        coveredQuantity: 2,
        uncoveredQuantity: 0,
        activeReservedQuantity: 0,
        consumedQuantity: 2,
        reversedQuantity: 0,
        releasedQuantity: 0,
      },
    ],
  },
  history: { items: [], nextCursor: null },
};

const pendingReturn = {
  id: "7001",
  saleId: null,
  serviceOrderId: "5001",
  refundPaymentTransactionId: null,
  status: "RECEIVED",
  returnedAtUtc: "2026-12-21T10:00:00Z",
  returnedByEmployeeId: 41,
  notes: "Customer returned the part",
  lines: [
    {
      id: "7101",
      sourceItemId: "501",
      productCatalogItemId: "301",
      quantityReceived: 1,
      inspectionStatus: "PENDING_INSPECTION",
      disposition: null,
      inspectedByEmployeeId: null,
      inspectedAtUtc: null,
      notes: null,
    },
  ],
};

describe("ServiceOrderPhysicalReturnsPanel", () => {
  beforeEach(() => {
    vi.mocked(listStockReturnsForServiceOrder)
      .mockReset()
      .mockResolvedValue([]);
    vi.mocked(createStockReturn)
      .mockReset()
      .mockResolvedValue({
        id: "7001",
        saleId: null,
        serviceOrderId: "5001",
        refundPaymentTransactionId: null,
        status: "RECEIVED",
        returnedAtUtc: "2026-12-21T10:00:00Z",
        returnedByEmployeeId: 41,
        employeeNameSnapshot: "Return Employee",
        lines: [
          {
            id: "7101",
            sourceItemId: "501",
            productCatalogItemId: "301",
            quantityReceived: 1,
            inspectionStatus: "PENDING_INSPECTION",
          },
        ],
      });
    vi.mocked(inspectStockReturnLine).mockReset().mockResolvedValue({
      stockReturnId: "7001",
      stockReturnLineId: "7101",
      inspectionStatus: "INSPECTED",
      disposition: "RESTOCK",
      inspectedAtUtc: "2026-12-21T10:10:00Z",
      inspectedByEmployeeId: 42,
      employeeNameSnapshot: "Inspection Employee",
      pendingRemainderLineId: null,
    });
  });

  afterEach(() => {
    cleanup();
  });

  it("registers only selected consumed ServiceOrder product quantities", async () => {
    const onChanged = vi.fn();
    render(
      <ServiceOrderPhysicalReturnsPanel
        detail={detail}
        onChanged={onChanged}
      />,
    );

    const quantity = await screen.findByLabelText(
      "Return quantity for Replacement SSD (available: 2)",
    );
    fireEvent.change(quantity, { target: { value: "1" } });
    fireEvent.click(
      screen.getByRole("button", { name: "Receive physical return" }),
    );

    fireEvent.change(screen.getByLabelText("Employee employee code"), {
      target: { value: "EMP001" },
    });
    fireEvent.change(screen.getByLabelText("Employee password"), {
      target: { value: "secret" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Confirm change" }));

    await waitFor(() =>
      expect(createStockReturn).toHaveBeenCalledWith(
        {
          serviceOrderId: "5001",
          refundPaymentTransactionId: null,
          lines: [{ sourceItemId: "501", quantity: 1 }],
          notes: null,
        },
        { employeeCode: "EMP001", password: "secret" },
        expect.any(String),
      ),
    );
    await waitFor(() => expect(onChanged).toHaveBeenCalledOnce());
  });

  it("restores pending return inspection and authorizes the RESTOCK decision", async () => {
    vi.mocked(listStockReturnsForServiceOrder)
      .mockResolvedValueOnce([pendingReturn])
      .mockResolvedValueOnce([
        {
          ...pendingReturn,
          status: "DISPOSED",
          lines: [
            {
              ...pendingReturn.lines[0],
              inspectionStatus: "INSPECTED",
              disposition: "RESTOCK",
              inspectedByEmployeeId: 42,
              inspectedAtUtc: "2026-12-21T10:10:00Z",
            },
          ],
        },
      ]);
    const onChanged = vi.fn();
    render(
      <ServiceOrderPhysicalReturnsPanel
        detail={detail}
        onChanged={onChanged}
      />,
    );

    expect(await screen.findByText("Return line #7101")).toBeInTheDocument();
    expect(
      screen.getByLabelText(
        "Return quantity for Replacement SSD (available: 1)",
      ),
    ).toBeInTheDocument();
    fireEvent.click(
      screen.getByRole("button", { name: "Inspect returned quantity" }),
    );
    fireEvent.change(screen.getByLabelText("Employee employee code"), {
      target: { value: "EMP001" },
    });
    fireEvent.change(screen.getByLabelText("Employee password"), {
      target: { value: "secret" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Confirm change" }));

    await waitFor(() =>
      expect(inspectStockReturnLine).toHaveBeenCalledWith(
        "7001",
        "7101",
        "RESTOCK",
        { employeeCode: "EMP001", password: "secret" },
        expect.any(String),
        1,
      ),
    );
    await waitFor(() => expect(onChanged).toHaveBeenCalledOnce());
  });

  it("does not offer a physical return for NOT_FIXED without a settled refund", async () => {
    const notFixed = {
      ...detail,
      status: "NOT_FIXED",
    };
    render(
      <ServiceOrderPhysicalReturnsPanel
        detail={notFixed}
        onChanged={vi.fn()}
      />,
    );

    await waitFor(() =>
      expect(
        screen.queryByRole("region", { name: "Physical stock returns" }),
      ).not.toBeInTheDocument(),
    );
  });
});
