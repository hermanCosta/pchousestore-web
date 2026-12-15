import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Sales from "./Sales";
import {
  createSale,
  listSales,
  searchSaleCatalogue,
  searchSaleCustomers,
} from "./salesApi";

vi.mock("./salesApi", () => ({
  createSale: vi.fn(),
  listSales: vi.fn(),
  searchSaleCatalogue: vi.fn(),
  searchSaleCustomers: vi.fn(),
}));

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
    vi.mocked(searchSaleCustomers).mockReset().mockResolvedValue({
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
    vi.mocked(searchSaleCatalogue).mockReset().mockResolvedValue({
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

  it(
    "creates a Sale with employee challenge and an idempotency key",
    async () => {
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

      await user.type(
        screen.getByLabelText("Find Product or Service"),
        "Laptop",
      );
      await user.click(screen.getByRole("button", { name: "Find items" }));
      await user.click(await screen.findByRole("button", { name: /Laptop/ }));

      await user.type(screen.getByLabelText("Your employee code"), "EMP001");
      await user.type(
        screen.getByLabelText("Your employee password"),
        "secret",
      );
      await user.click(screen.getByRole("button", { name: "Create Sale" }));

      await waitFor(() =>
        expect(createSale).toHaveBeenCalledWith(
          "20",
          [{ catalogueItemId: "50", quantity: 1 }],
          { employeeCode: "EMP001", password: "secret" },
          "idempotency-key",
        ),
      );
      expect(await screen.findByRole("status")).toHaveTextContent(
        "Sale #1002 created successfully",
      );
    },
  );
});
