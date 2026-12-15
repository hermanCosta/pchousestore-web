import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Sales from "./Sales";
import {
  createSale,
  getSaleDetails,
  listSales,
  releaseSaleStock,
  reserveSaleStock,
  searchSaleCatalogue,
  searchSaleCustomers,
} from "./salesApi";

vi.mock("./salesApi", () => ({
  createSale: vi.fn(),
  getSaleDetails: vi.fn(),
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
  lines: [
    {
      id: "3001",
      catalogueItemId: "50",
      itemKind: "PRODUCT" as const,
      description: "Laptop",
      quantity: 3,
      unitPrice: 50,
      lineTotal: 150,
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
    vi.mocked(getSaleDetails).mockReset().mockResolvedValue(saleDetails);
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

  it("creates a Sale with employee challenge and an idempotency key", async () => {
    const user = userEvent.setup();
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
  });
});
