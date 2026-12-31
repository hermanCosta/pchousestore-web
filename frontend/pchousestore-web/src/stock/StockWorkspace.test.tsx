import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import StockWorkspace from "./StockWorkspace";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn().mockResolvedValue("shop-token"),
}));

const fetchMock = vi.fn();

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  fetchMock.mockImplementation(async (input: RequestInfo | URL) => {
    const url = String(input);
    let body: unknown;

    if (url.includes("/stock/inventory-balances")) {
      body = {
        items: [
          {
            productId: "101",
            productName: "DDR4 Memory",
            sku: "MEM-101",
            quantityOnHand: 8,
            quantityReserved: 3,
            quantityAvailable: 5,
            reservationDeficit: 0,
          },
        ],
      };
    } else if (url.includes("/stock/reservations")) {
      body = { items: [] };
    } else {
      body = {
        items: [],
        page: 1,
        pageSize: 25,
        totalCount: 0,
        hasMore: false,
      };
    }

    return {
      ok: true,
      json: async () => body,
    } as Response;
  });
});

describe("StockWorkspace", () => {
  it("filters movement history by a quantity-tracked Product", async () => {
    render(<StockWorkspace />);

    const productFilter = await screen.findByRole("combobox", {
      name: "Product",
    });

    fireEvent.change(productFilter, { target: { value: "101" } });

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(([input]) =>
          String(input).includes("productId=101"),
        ),
      ).toBe(true);
    });
  });

  it("shows empty states when the Shop has no reservations or matching movements", async () => {
    render(<StockWorkspace />);

    expect(
      await screen.findByText("No reservation history for this Shop."),
    ).toBeInTheDocument();
    expect(
      await screen.findByText("No movements match these filters."),
    ).toBeInTheDocument();
  });
});
