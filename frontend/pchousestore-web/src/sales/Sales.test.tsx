import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Sales from "./Sales";
import { createPaymentRefund, settlePaymentRefund } from "./paymentRefundsApi";
import {
  createStockReturn,
  inspectStockReturnLine,
  listStockReturnsForSale,
} from "./stockReturnsApi";
import {
  cancelSale,
  createSale,
  deliverSale,
  getSaleDetails,
  listSales,
  recordSalePayment,
  releaseSaleStock,
  reserveSaleStock,
  searchSaleCatalogue,
  searchSaleCustomers,
} from "./salesApi";

vi.mock("./stockReturnsApi", () => ({
  createStockReturn: vi.fn(),
  inspectStockReturnLine: vi.fn(),
  listStockReturnsForSale: vi.fn(),
}));

vi.mock("./paymentRefundsApi", () => ({
  createPaymentRefund: vi.fn(),
  settlePaymentRefund: vi.fn(),
}));

vi.mock("./salesApi", () => ({
  cancelSale: vi.fn(),
  createSale: vi.fn(),
  deliverSale: vi.fn(),
  getSaleDetails: vi.fn(),
  recordSalePayment: vi.fn(),
  listSales: vi.fn(),
  releaseSaleStock: vi.fn(),
  reserveSaleStock: vi.fn(),
  searchSaleCatalogue: vi.fn(),
  searchSaleCustomers: vi.fn(),
}));

const saleDetails = {
  id: "1001",
  status: "OPEN" as const,
  createdAtUtc: "2026-12-14T10:00:00Z",
  customerId: "20",
  customerName: "Test Customer",
  customerPhone: "+353000000000",
  currencyCode: "EUR",
  total: 100,
  amountPaid: 0,
  balanceDue: 100,
  deliveredAtUtc: null,
  deliveredByEmployeeNameSnapshot: null,
  cancelledAtUtc: null,
  cancelledByEmployeeNameSnapshot: null,
  cancellationReason: null,
  releasedReservationQuantity: null,
  payments: [],
  refunds: [],
  lines: [
    {
      id: "3001",
      catalogueItemId: "50",
      itemKind: "PRODUCT" as const,
      description: "Laptop",
      quantity: 3,
      unitPrice: 50,
      lineTotal: 150,
      refurbishedUnitId: null,
      refurbishedUnitSnapshot: null,
      activeReservedQuantity: 2,
      availableStock: 4,
      canReserveStock: true,
    },
  ],
};

const salePage = {
  items: [
    {
      id: "1001",
      status: "OPEN" as const,
      createdAtUtc: "2026-12-14T10:00:00Z",
      customerId: "20",
      customerName: "Test Customer",
      customerPhone: "+353000000000",
      total: 100,
      currencyCode: "EUR" as const,
      lineCount: 1,
    },
  ],
  page: 1,
  pageSize: 20,
  totalCount: 1,
  totalPages: 1,
};

describe("Sales workspace", () => {
  beforeEach(() => {
    vi.mocked(listSales).mockReset().mockResolvedValue(salePage);
    vi.mocked(listStockReturnsForSale).mockReset().mockResolvedValue([]);
    vi.mocked(getSaleDetails).mockReset().mockResolvedValue(saleDetails);
    vi.mocked(cancelSale).mockReset().mockResolvedValue({
      saleId: "1001",
      status: "CANCELLED",
      cancelledAtUtc: "2026-12-16T12:00:00Z",
      cancelledByEmployeeId: 91,
      employeeNameSnapshot: "Cancellation Employee",
      reason: "Customer changed mind",
      releasedReservationQuantity: 2,
    });
    vi.mocked(deliverSale).mockReset().mockResolvedValue({
      saleId: "1001",
      status: "DELIVERED",
      deliveredAtUtc: "2026-12-16T11:00:00Z",
      deliveredByEmployeeId: 91,
      employeeNameSnapshot: "Delivery Employee",
    });
    vi.mocked(inspectStockReturnLine).mockReset().mockResolvedValue({
      stockReturnId: "9501",
      stockReturnLineId: "9601",
      inspectionStatus: "INSPECTED",
      disposition: "RESTOCK",
      inspectedAtUtc: "2026-12-18T12:10:00Z",
      inspectedByEmployeeId: 91,
      employeeNameSnapshot: "Inspection Employee",
      pendingRemainderLineId: null,
    });
    vi.mocked(createStockReturn)
      .mockReset()
      .mockResolvedValue({
        id: "9501",
        saleId: "1001",
        serviceOrderId: null,
        refundPaymentTransactionId: "9001",
        status: "PENDING_INSPECTION",
        returnedAtUtc: "2026-12-18T12:00:00Z",
        returnedByEmployeeId: 91,
        employeeNameSnapshot: "Return Employee",
        lines: [
          {
            id: "9601",
            sourceItemId: "3001",
            productCatalogItemId: "50",
            quantityReceived: 1,
            inspectionStatus: "PENDING_INSPECTION",
          },
        ],
      });
    vi.mocked(createPaymentRefund)
      .mockReset()
      .mockResolvedValue({
        transactionId: "9001",
        targetKind: "SALE",
        targetId: "1001",
        originalTransactionId: "7001",
        kind: "REFUND",
        status: "PENDING",
        amountApplied: 15,
        currencyCode: "EUR",
        reason: "Customer returned item",
        createdAtUtc: "2026-12-16T12:00:00Z",
        settledAtUtc: null,
        allocations: [
          {
            id: "9101",
            originalPaymentAllocationId: "7101",
            paymentMethodCode: "CARD",
            amountApplied: 15,
            cashPaidOut: null,
            cardRefundedAmount: null,
            providerReference: null,
          },
        ],
      });
    vi.mocked(settlePaymentRefund)
      .mockReset()
      .mockResolvedValue({
        transactionId: "9001",
        targetKind: "SALE",
        targetId: "1001",
        originalTransactionId: "7001",
        kind: "REFUND",
        status: "SETTLED",
        amountApplied: 15,
        currencyCode: "EUR",
        reason: "Customer returned item",
        createdAtUtc: "2026-12-16T12:00:00Z",
        settledAtUtc: "2026-12-16T12:05:00Z",
        allocations: [
          {
            id: "9101",
            originalPaymentAllocationId: "7101",
            paymentMethodCode: "CARD",
            amountApplied: 15,
            cashPaidOut: null,
            cardRefundedAmount: 15,
            providerReference: "terminal-refund-123",
          },
        ],
      });
    vi.mocked(recordSalePayment)
      .mockReset()
      .mockResolvedValue({
        id: "7001",
        targetType: "SALE",
        targetId: "1001",
        kind: "PAYMENT",
        status: "SETTLED",
        amountApplied: 30,
        currencyCode: "EUR",
        createdAtUtc: "2026-12-16T10:00:00Z",
        settledAtUtc: "2026-12-16T10:00:00Z",
        balanceDue: 70,
        allocations: [
          {
            paymentMethodCode: "CASH",
            amountApplied: 30,
            amountTendered: 30,
            changeAmount: 0,
          },
        ],
      });
    vi.mocked(reserveSaleStock).mockReset().mockResolvedValue({
      saleId: "1001",
      saleItemId: "3001",
      reservedQuantity: 1,
      activeReservedQuantity: 3,
      availableQuantity: 3,
    });
    vi.mocked(releaseSaleStock).mockReset().mockResolvedValue({
      saleId: "1001",
      saleItemId: "3001",
      reservedQuantity: 0,
      activeReservedQuantity: 1,
      availableQuantity: 5,
      releasedQuantity: 1,
    });
    vi.mocked(searchSaleCustomers)
      .mockReset()
      .mockResolvedValue({
        items: [
          {
            id: "20",
            firstName: "Test",
            lastName: "Customer",
            phone: "+353000000000",
            phoneE164: "+353000000000",
            isActive: true,
          },
        ],
      });
    vi.mocked(searchSaleCatalogue)
      .mockReset()
      .mockResolvedValue({
        items: [
          {
            id: "50",
            kind: "PRODUCT",
            name: "Laptop",
            listPrice: 50,
            inventoryTrackingMode: "QUANTITY",
            isActive: true,
          },
        ],
      });
    vi.mocked(createSale).mockReset().mockResolvedValue({
      id: "1002",
      status: "OPEN",
      currencyCode: "EUR",
      createdAtUtc: "2026-12-14T11:00:00Z",
      customerId: "20",
      customerName: "Test Customer",
      total: 50,
      lines: [],
    });
    vi.stubGlobal("crypto", {
      ...globalThis.crypto,
      randomUUID: vi.fn(() => "idempotency-key"),
    });
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("loads and displays Shop sales", async () => {
    render(<Sales />);

    expect(await screen.findByText("#1001")).toBeInTheDocument();
    expect(screen.getByText("Test Customer")).toBeInTheDocument();
    expect(screen.getByText("€100.00")).toBeInTheDocument();
    expect(listSales).toHaveBeenCalledWith({
      search: "",
      status: "",
      page: 1,
      pageSize: 20,
    });
  });

  it("shows settled payment allocations and their remaining refundable amounts", async () => {
    const user = userEvent.setup();
    vi.mocked(getSaleDetails).mockResolvedValueOnce({
      ...saleDetails,
      amountPaid: 60,
      balanceDue: 40,
      payments: [
        {
          id: "7001",
          amountApplied: 60,
          createdAtUtc: "2026-12-16T10:00:00Z",
          settledAtUtc: "2026-12-16T10:00:00Z",
          allocations: [
            {
              id: "7101",
              paymentMethodCode: "CARD",
              amountApplied: 60,
              refundableAmountRemaining: 45,
              providerReference: "terminal-approval-1",
            },
          ],
        },
      ],
    });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));

    expect(
      await screen.findByRole("region", { name: "Payment history" }),
    ).toBeInTheDocument();
    expect(screen.getByText("Payment #7001")).toBeInTheDocument();
    expect(
      screen.getByText(/CARD · €60.00 · Refundable: €45.00/),
    ).toBeInTheDocument();
    expect(screen.getByText(/terminal-approval-1/)).toBeInTheDocument();
  });

  it("creates a pending refund against a refundable Sale payment allocation", async () => {
    const user = userEvent.setup();
    vi.mocked(getSaleDetails).mockResolvedValue({
      ...saleDetails,
      amountPaid: 60,
      balanceDue: 40,
      payments: [
        {
          id: "7001",
          amountApplied: 60,
          createdAtUtc: "2026-12-16T10:00:00Z",
          settledAtUtc: "2026-12-16T10:00:00Z",
          allocations: [
            {
              id: "7101",
              paymentMethodCode: "CARD",
              amountApplied: 60,
              refundableAmountRemaining: 45,
              providerReference: "terminal-approval-1",
            },
          ],
        },
      ],
    });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByRole("region", { name: "Request a refund" });

    await user.type(screen.getByLabelText("Refund amount (€)"), "15");
    await user.type(
      screen.getByLabelText("Refund reason"),
      "Customer returned item",
    );
    await user.type(
      screen.getByLabelText("Manager or administrator code"),
      "MGR001",
    );
    await user.type(
      screen.getByLabelText("Manager or administrator password"),
      "secret",
    );
    await user.click(
      screen.getByRole("button", { name: "Create refund request" }),
    );

    await waitFor(() =>
      expect(createPaymentRefund).toHaveBeenCalledWith(
        "SALE",
        "1001",
        "7001",
        [{ originalPaymentAllocationId: "7101", amountApplied: 15 }],
        "Customer returned item",
        { employeeCode: "MGR001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(
      await screen.findByText(
        "Refund request #9001 created and awaiting settlement.",
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("region", { name: "Settle pending refund" }),
    ).toBeInTheDocument();
    await user.type(
      screen.getByLabelText("Card terminal refund approval reference"),
      "terminal-refund-123",
    );
    await user.type(
      screen.getByLabelText("Manager or administrator code for settlement"),
      "MGR001",
    );
    await user.type(
      screen.getByLabelText("Manager or administrator password for settlement"),
      "secret",
    );
    await user.click(
      screen.getByLabelText(
        "I confirm the card terminal refund has been approved and completed.",
      ),
    );
    await user.click(
      screen.getByRole("button", { name: "Confirm refund settlement" }),
    );
    await waitFor(() =>
      expect(settlePaymentRefund).toHaveBeenCalledWith(
        "9001",
        [
          {
            refundAllocationId: "9101",
            cashPaidOut: null,
            cardRefundedAmount: 15,
            providerReference: "terminal-refund-123",
          },
        ],
        { employeeCode: "MGR001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(
      await screen.findByText("Refund #9001 settled successfully."),
    ).toBeInTheDocument();
    expect(screen.getByText("Refund #9001 is settled.")).toBeInTheDocument();
    expect(
      screen.queryByRole("region", { name: "Settle pending refund" }),
    ).not.toBeInTheDocument();
  });

  it("recovers and settles a pending refund after closing and reopening Sale details", async () => {
    const user = userEvent.setup();
    const pendingRefund = {
      transactionId: "9001",
      targetKind: "SALE" as const,
      targetId: "1001",
      originalTransactionId: "7001",
      kind: "REFUND" as const,
      status: "PENDING" as const,
      amountApplied: 15,
      currencyCode: "EUR" as const,
      reason: "Customer returned item",
      createdAtUtc: "2026-12-16T12:00:00Z",
      settledAtUtc: null,
      allocations: [
        {
          id: "9101",
          originalPaymentAllocationId: "7101",
          paymentMethodCode: "CARD" as const,
          amountApplied: 15,
          cashPaidOut: null,
          cardRefundedAmount: null,
          providerReference: null,
        },
      ],
    };
    vi.mocked(getSaleDetails).mockResolvedValue({
      ...saleDetails,
      refunds: [pendingRefund],
    });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    expect(
      await screen.findByRole("region", { name: "Refund history" }),
    ).toBeInTheDocument();
    expect(screen.getByText("Refund #9001")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Hide details" }));
    await user.click(screen.getByRole("button", { name: "View details" }));

    expect(
      await screen.findByRole("region", { name: "Settle pending refund" }),
    ).toBeInTheDocument();
    await user.type(
      screen.getByLabelText("Card terminal refund approval reference"),
      "terminal-refund-123",
    );
    await user.type(
      screen.getByLabelText("Manager or administrator code for settlement"),
      "MGR001",
    );
    await user.type(
      screen.getByLabelText("Manager or administrator password for settlement"),
      "secret",
    );
    await user.click(
      screen.getByLabelText(
        "I confirm the card terminal refund has been approved and completed.",
      ),
    );
    await user.click(
      screen.getByRole("button", { name: "Confirm refund settlement" }),
    );

    await waitFor(() =>
      expect(settlePaymentRefund).toHaveBeenCalledWith(
        "9001",
        [
          {
            refundAllocationId: "9101",
            cashPaidOut: null,
            cardRefundedAmount: 15,
            providerReference: "terminal-refund-123",
          },
        ],
        { employeeCode: "MGR001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(
      await screen.findByText("Refund #9001 settled successfully."),
    ).toBeInTheDocument();
  });

  it("restores a pending physical return when reopening Sale details", async () => {
    const user = userEvent.setup();
    vi.mocked(getSaleDetails).mockResolvedValue({
      ...saleDetails,
      status: "CANCELLED",
    });
    vi.mocked(listStockReturnsForSale).mockResolvedValue([
      {
        id: "9501",
        saleId: "1001",
        serviceOrderId: null,
        refundPaymentTransactionId: null,
        status: "RECEIVED",
        returnedAtUtc: "2026-12-18T12:00:00Z",
        returnedByEmployeeId: 91,
        notes: "Customer return",
        lines: [
          {
            id: "9601",
            sourceItemId: "3001",
            productCatalogItemId: "50",
            quantityReceived: 2,
            inspectionStatus: "PENDING_INSPECTION",
            disposition: null,
            inspectedByEmployeeId: null,
            inspectedAtUtc: null,
            notes: null,
          },
        ],
      },
    ]);

    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));

    expect(
      await screen.findByRole("region", { name: "Physical return inspection" }),
    ).toBeInTheDocument();
    expect(screen.getByText("Return #9501 inspection")).toBeInTheDocument();
    expect(screen.getByText("Qty 2 · PENDING_INSPECTION")).toBeInTheDocument();
    expect(listStockReturnsForSale).toHaveBeenCalledWith("1001");
  });

  it("registers a physical return for a delivered Sale with a settled refund", async () => {
    const user = userEvent.setup();
    const settledRefund = {
      transactionId: "9001",
      targetKind: "SALE" as const,
      targetId: "1001",
      originalTransactionId: "7001",
      kind: "REFUND" as const,
      status: "SETTLED" as const,
      amountApplied: 15,
      currencyCode: "EUR" as const,
      reason: "Customer returned item",
      createdAtUtc: "2026-12-18T11:00:00Z",
      settledAtUtc: "2026-12-18T11:05:00Z",
      allocations: [],
    };
    vi.mocked(getSaleDetails).mockResolvedValue({
      ...saleDetails,
      status: "DELIVERED",
      refunds: [settledRefund],
    });
    vi.mocked(createStockReturn).mockResolvedValueOnce({
      id: "9501",
      saleId: "1001",
      serviceOrderId: null,
      refundPaymentTransactionId: "9001",
      status: "PENDING_INSPECTION",
      returnedAtUtc: "2026-12-18T12:00:00Z",
      returnedByEmployeeId: 91,
      employeeNameSnapshot: "Return Employee",
      lines: [
        {
          id: "9601",
          sourceItemId: "3001",
          productCatalogItemId: "50",
          quantityReceived: 2,
          inspectionStatus: "PENDING_INSPECTION",
        },
      ],
    });
    vi.mocked(listStockReturnsForSale)
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([
        {
          id: "9501",
          saleId: "1001",
          serviceOrderId: null,
          refundPaymentTransactionId: "9001",
          status: "RECEIVED",
          returnedAtUtc: "2026-12-18T12:00:00Z",
          returnedByEmployeeId: 91,
          notes: null,
          lines: [
            {
              id: "9601",
              sourceItemId: "3001",
              productCatalogItemId: "50",
              quantityReceived: 2,
              inspectionStatus: "PENDING_INSPECTION",
              disposition: null,
              inspectedByEmployeeId: null,
              inspectedAtUtc: null,
              notes: null,
            },
          ],
        },
      ]);

    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByRole("region", { name: "Register physical return" });

    await user.clear(
      screen.getByLabelText("Return quantity for Laptop (sold: 3)"),
    );
    await user.type(
      screen.getByLabelText("Return quantity for Laptop (sold: 3)"),
      "1",
    );
    await user.type(
      screen.getByLabelText("Employee code for physical return"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for physical return"),
      "secret",
    );
    await user.click(
      screen.getByRole("button", { name: "Receive physical return" }),
    );

    await waitFor(() =>
      expect(createStockReturn).toHaveBeenCalledWith(
        {
          saleId: "1001",
          refundPaymentTransactionId: "9001",
          lines: [{ sourceItemId: "3001", quantity: 1 }],
          notes: null,
        },
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(
      await screen.findByText(
        /Physical return #9501 received.*pending inspection/,
      ),
    ).toBeInTheDocument();
  });

  it("inspects a received return line and confirms the RESTOCK disposition", async () => {
    const user = userEvent.setup();
    const settledRefund = {
      transactionId: "9001",
      targetKind: "SALE" as const,
      targetId: "1001",
      originalTransactionId: "7001",
      kind: "REFUND" as const,
      status: "SETTLED" as const,
      amountApplied: 15,
      currencyCode: "EUR" as const,
      reason: "Customer returned item",
      createdAtUtc: "2026-12-18T11:00:00Z",
      settledAtUtc: "2026-12-18T11:05:00Z",
      allocations: [],
    };
    vi.mocked(getSaleDetails).mockResolvedValue({
      ...saleDetails,
      status: "DELIVERED",
      refunds: [settledRefund],
    });
    vi.mocked(listStockReturnsForSale)
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([
        {
          id: "9501",
          saleId: "1001",
          serviceOrderId: null,
          refundPaymentTransactionId: "9001",
          status: "RECEIVED",
          returnedAtUtc: "2026-12-18T12:00:00Z",
          returnedByEmployeeId: 91,
          notes: null,
          lines: [
            {
              id: "9601",
              sourceItemId: "3001",
              productCatalogItemId: "50",
              quantityReceived: 2,
              inspectionStatus: "PENDING_INSPECTION",
              disposition: null,
              inspectedByEmployeeId: null,
              inspectedAtUtc: null,
              notes: null,
            },
          ],
        },
      ])
      .mockResolvedValueOnce([
        {
          id: "9501",
          saleId: "1001",
          serviceOrderId: null,
          refundPaymentTransactionId: "9001",
          status: "DISPOSED",
          returnedAtUtc: "2026-12-18T12:00:00Z",
          returnedByEmployeeId: 91,
          notes: null,
          lines: [
            {
              id: "9601",
              sourceItemId: "3001",
              productCatalogItemId: "50",
              quantityReceived: 2,
              inspectionStatus: "INSPECTED",
              disposition: "RESTOCK",
              inspectedByEmployeeId: 91,
              inspectedAtUtc: "2026-12-18T12:10:00Z",
              notes: null,
            },
          ],
        },
      ]);
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByRole("region", { name: "Register physical return" });
    await user.clear(
      screen.getByLabelText("Return quantity for Laptop (sold: 3)"),
    );
    await user.type(
      screen.getByLabelText("Return quantity for Laptop (sold: 3)"),
      "2",
    );
    await user.type(
      screen.getByLabelText("Employee code for physical return"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for physical return"),
      "secret",
    );
    await user.click(
      screen.getByRole("button", { name: "Receive physical return" }),
    );

    await screen.findByRole("region", { name: "Physical return inspection" });
    await user.type(
      screen.getByLabelText("Employee code for inspection"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for inspection"),
      "secret",
    );
    await user.click(
      screen.getByRole("button", { name: "Confirm inspection" }),
    );

    await waitFor(() =>
      expect(inspectStockReturnLine).toHaveBeenCalledWith(
        "9501",
        "9601",
        "RESTOCK",
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
        2,
      ),
    );
    expect(
      await screen.findByText("Inspection completed."),
    ).toBeInTheDocument();
  });

  it("does not expose physical return for a delivered Sale without a settled refund", async () => {
    const user = userEvent.setup();
    vi.mocked(getSaleDetails).mockResolvedValue({
      ...saleDetails,
      status: "DELIVERED",
    });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));

    expect(await screen.findByText("Sale #1001")).toBeInTheDocument();
    expect(
      screen.queryByRole("region", { name: "Register physical return" }),
    ).not.toBeInTheDocument();
  });

  it("loads SaleItem details and reserves stock with a fresh employee challenge", async () => {
    const user = userEvent.setup();
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));

    expect(await screen.findByText("Sale #1001")).toBeInTheDocument();
    expect(getSaleDetails).toHaveBeenCalledWith("1001");
    expect(screen.getByText(/Reserved 2 · Available 4/)).toBeInTheDocument();

    await user.type(
      screen.getByLabelText("Employee code for stock operation"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for stock operation"),
      "secret",
    );
    await user.click(screen.getByRole("button", { name: "Reserve" }));

    await waitFor(() =>
      expect(reserveSaleStock).toHaveBeenCalledWith(
        "1001",
        "3001",
        1,
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(getSaleDetails).toHaveBeenCalledTimes(2);
    expect(
      await screen.findByText("Stock reservation updated successfully."),
    ).toBeInTheDocument();
  });

  it("releases an active SaleItem stock reservation", async () => {
    const user = userEvent.setup();
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByText("Sale #1001");

    await user.type(
      screen.getByLabelText("Employee code for stock operation"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for stock operation"),
      "secret",
    );
    await user.click(screen.getByRole("button", { name: "Release" }));

    await waitFor(() =>
      expect(releaseSaleStock).toHaveBeenCalledWith(
        "1001",
        "3001",
        1,
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
  });

  it("records a partial cash payment with a fresh employee challenge", async () => {
    const user = userEvent.setup();
    vi.mocked(getSaleDetails)
      .mockReset()
      .mockResolvedValueOnce(saleDetails)
      .mockResolvedValueOnce({
        ...saleDetails,
        amountPaid: 30,
        balanceDue: 70,
      });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByText("Sale #1001");

    await user.type(screen.getByLabelText("Amount applied (€)"), "30");
    await user.type(screen.getByLabelText("Cash received (€)"), "30");
    await user.type(
      screen.getByLabelText("Employee code for payment"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for payment"),
      "secret",
    );
    await user.click(screen.getByRole("button", { name: "Record payment" }));

    await waitFor(() =>
      expect(recordSalePayment).toHaveBeenCalledWith(
        "1001",
        [
          {
            paymentMethodCode: "CASH",
            amountApplied: 30,
            amountTendered: 30,
            changeAmount: 0,
          },
        ],
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(await screen.findByText("€70.00")).toBeInTheDocument();
    expect(
      await screen.findByText("Payment recorded. Remaining balance: €70.00."),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Mark as delivered" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Cancel unpaid Sale" }),
    ).not.toBeInTheDocument();
    expect(
      screen.getByText(
        /Cancellation is unavailable because this Sale has settled payments/,
      ),
    ).toBeInTheDocument();
  });

  it("records a card payment only with an external terminal approval reference", async () => {
    const user = userEvent.setup();
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByText("Sale #1001");

    await user.selectOptions(screen.getByLabelText("Payment method"), "CARD");
    expect(
      screen.queryByLabelText("Cash received (€)"),
    ).not.toBeInTheDocument();
    expect(
      screen.getByText(
        "Take payment on the external card terminal first. Record it here only after approval.",
      ),
    ).toBeInTheDocument();
    await user.type(screen.getByLabelText("Amount applied (€)"), "20");
    await user.type(
      screen.getByLabelText("Terminal approval reference"),
      "terminal-approved-123",
    );
    await user.type(
      screen.getByLabelText("Employee code for payment"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for payment"),
      "secret",
    );
    await user.click(screen.getByRole("button", { name: "Record payment" }));

    await waitFor(() =>
      expect(recordSalePayment).toHaveBeenCalledWith(
        "1001",
        [
          {
            paymentMethodCode: "CARD",
            amountApplied: 20,
            providerReference: "terminal-approved-123",
          },
        ],
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
  });

  it("requires a reason, final confirmation and employee credentials to cancel an unpaid Sale", async () => {
    const user = userEvent.setup();
    vi.mocked(listSales)
      .mockReset()
      .mockResolvedValueOnce(salePage)
      .mockResolvedValueOnce({
        ...salePage,
        items: [{ ...salePage.items[0]!, status: "CANCELLED" }],
      });
    vi.mocked(getSaleDetails)
      .mockReset()
      .mockResolvedValueOnce(saleDetails)
      .mockResolvedValueOnce({
        ...saleDetails,
        status: "CANCELLED",
        cancelledAtUtc: "2026-12-16T12:00:00Z",
        cancelledByEmployeeNameSnapshot: "Cancellation Employee",
        cancellationReason: "Customer changed mind",
        releasedReservationQuantity: 2,
        lines: [
          {
            ...saleDetails.lines[0]!,
            activeReservedQuantity: 0,
            canReserveStock: false,
          },
        ],
      });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByText("Sale #1001");
    await user.click(
      screen.getByRole("button", { name: "Cancel unpaid Sale" }),
    );

    expect(cancelSale).not.toHaveBeenCalled();
    await user.type(
      screen.getByLabelText("Cancellation reason"),
      "Customer changed mind",
    );
    await user.type(
      screen.getByLabelText("Employee code for cancellation"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for cancellation"),
      "secret",
    );
    await user.click(
      screen.getByRole("button", { name: "Confirm cancellation" }),
    );

    await waitFor(() =>
      expect(cancelSale).toHaveBeenCalledWith(
        "1001",
        "Customer changed mind",
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(await screen.findByText("Sale cancelled")).toBeInTheDocument();
    expect(
      screen.getByText(/Cancelled by Cancellation Employee at/),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Reason: Customer changed mind"),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Stock reservation quantity released: 2"),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Cancel unpaid Sale" }),
    ).not.toBeInTheDocument();
    await waitFor(() =>
      expect(screen.getByText("CANCELLED")).toBeInTheDocument(),
    );
    expect(
      screen.getByText(/Test Customer · CANCELLED · €100.00/),
    ).toBeInTheDocument();
  });

  it("requires explicit final confirmation and employee credentials to deliver a Sale", async () => {
    const user = userEvent.setup();
    const settledSale = {
      ...saleDetails,
      amountPaid: 100,
      balanceDue: 0,
      lines: [
        {
          ...saleDetails.lines[0]!,
          activeReservedQuantity: 0,
          canReserveStock: false,
        },
      ],
    };
    vi.mocked(listSales)
      .mockReset()
      .mockResolvedValueOnce(salePage)
      .mockResolvedValueOnce({
        ...salePage,
        items: [{ ...salePage.items[0]!, status: "DELIVERED" }],
      });
    vi.mocked(getSaleDetails)
      .mockReset()
      .mockResolvedValueOnce(settledSale)
      .mockResolvedValueOnce({
        ...settledSale,
        status: "DELIVERED",
        deliveredAtUtc: "2026-12-16T11:00:00Z",
        deliveredByEmployeeNameSnapshot: "Delivery Employee",
      });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByText("Sale #1001");
    await user.click(screen.getByRole("button", { name: "Mark as delivered" }));

    expect(deliverSale).not.toHaveBeenCalled();
    await user.type(
      screen.getByLabelText("Employee code for delivery"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for delivery"),
      "secret",
    );
    await user.click(screen.getByRole("button", { name: "Confirm delivery" }));

    await waitFor(() =>
      expect(deliverSale).toHaveBeenCalledWith(
        "1001",
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(
      await screen.findByText(/Sale #1001 delivered by Delivery Employee at/),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.getByText("DELIVERED")).toBeInTheDocument(),
    );
    expect(
      screen.getByText(/Test Customer · DELIVERED · €100.00/),
    ).toBeInTheDocument();
  });

  it("hides payment and stock reservation actions after full settlement", async () => {
    const user = userEvent.setup();
    vi.mocked(getSaleDetails)
      .mockReset()
      .mockResolvedValueOnce(saleDetails)
      .mockResolvedValueOnce({
        ...saleDetails,
        amountPaid: 100,
        balanceDue: 0,
        lines: [
          {
            ...saleDetails.lines[0]!,
            activeReservedQuantity: 0,
            canReserveStock: false,
          },
        ],
      });
    vi.mocked(recordSalePayment).mockResolvedValueOnce({
      id: "7002",
      targetType: "SALE",
      targetId: "1001",
      kind: "PAYMENT",
      status: "SETTLED",
      amountApplied: 100,
      currencyCode: "EUR",
      createdAtUtc: "2026-12-16T10:00:00Z",
      settledAtUtc: "2026-12-16T10:00:00Z",
      balanceDue: 0,
      allocations: [
        {
          paymentMethodCode: "CASH",
          amountApplied: 100,
          amountTendered: 100,
          changeAmount: 0,
        },
      ],
    });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.click(screen.getByRole("button", { name: "View details" }));
    await screen.findByText("Sale #1001");
    await user.type(screen.getByLabelText("Amount applied (€)"), "100");
    await user.type(screen.getByLabelText("Cash received (€)"), "100");
    await user.type(
      screen.getByLabelText("Employee code for payment"),
      "EMP001",
    );
    await user.type(
      screen.getByLabelText("Employee password for payment"),
      "secret",
    );
    await user.click(screen.getByRole("button", { name: "Record payment" }));

    expect(
      await screen.findByText(
        "Fully settled. This Sale is awaiting customer delivery.",
      ),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Reserve" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Record payment" }),
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Mark as delivered" }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: "Cancel unpaid Sale" }),
    ).not.toBeInTheDocument();
  });

  it("creates a Sale and opens its details with the physical-unit snapshot", async () => {
    const user = userEvent.setup();
    vi.mocked(getSaleDetails).mockResolvedValueOnce({
      ...saleDetails,
      id: "1002",
      lines: [
        {
          id: "3002",
          catalogueItemId: "50",
          itemKind: "PRODUCT",
          description: "Refurbished Laptop",
          quantity: 1,
          unitPrice: 125,
          lineTotal: 125,
          refurbishedUnitId: "7002",
          refurbishedUnitSnapshot: {
            assetCode: "refurb-000702",
            brand: "Test Brand",
            model: "Test Model",
            manufacturerSerial: "SERIAL-702",
            conditionGradeCode: "B",
            knownCosmeticDefects: "Minor screen scratch",
            accessories: [
              { name: "Power adapter", status: "INCLUDED", notes: null },
            ],
          },
          activeReservedQuantity: 0,
          availableStock: null,
          canReserveStock: false,
        },
      ],
    });
    render(<Sales />);

    await screen.findByText("#1001");
    await user.type(
      screen.getByLabelText("Find customer by name or phone"),
      "Test",
    );
    await user.click(screen.getByRole("button", { name: "Find customer" }));
    await user.click(
      await screen.findByRole("button", { name: /Test Customer/ }),
    );

    await user.type(screen.getByLabelText("Find Product or Service"), "Laptop");
    await user.click(screen.getByRole("button", { name: "Find items" }));
    await user.click(await screen.findByRole("button", { name: /Laptop/ }));

    await user.type(screen.getByLabelText("Your employee code"), "EMP001");
    await user.type(screen.getByLabelText("Your employee password"), "secret");
    await user.click(screen.getByRole("button", { name: "Create Sale" }));

    await waitFor(() =>
      expect(createSale).toHaveBeenCalledWith(
        "20",
        [{ catalogueItemId: "50", quantity: 1 }],
        { employeeCode: "EMP001", password: "secret" },
        "idempotency-key",
      ),
    );
    expect(
      await screen.findByText(/Sale #1002 created successfully/),
    ).toBeInTheDocument();
    expect(getSaleDetails).toHaveBeenCalledWith("1002");
    expect(await screen.findByText("Sale #1002")).toBeInTheDocument();
    expect(screen.getByText(/Asset refurb-000702/)).toBeInTheDocument();
    expect(screen.getByText(/Disclosed defects: Minor screen scratch/)).toBeInTheDocument();
    expect(screen.getByText(/Power adapter \(INCLUDED\)/)).toBeInTheDocument();
  });
});
