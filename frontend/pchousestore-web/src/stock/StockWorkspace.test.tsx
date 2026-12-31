import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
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

  it("preserves negative availability and reservation deficits", async () => {
    fetchMock.mockImplementation(async (input: RequestInfo | URL) => {
      const url = String(input);
      let body: unknown;

      if (url.includes("/stock/inventory-balances")) {
        body = {
          items: [
            {
              productId: "201",
              productName: "Negative stock",
              sku: "NEG-201",
              quantityOnHand: -2,
              quantityReserved: 0,
              quantityAvailable: -2,
              reservationDeficit: 0,
            },
            {
              productId: "202",
              productName: "Over-reserved stock",
              sku: "OVR-202",
              quantityOnHand: 3,
              quantityReserved: 5,
              quantityAvailable: -2,
              reservationDeficit: 2,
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

    render(<StockWorkspace />);

    const negativeRow = await screen.findByRole("row", {
      name: /Negative stock/,
    });
    const overReservedRow = screen.getByRole("row", {
      name: /Over-reserved stock/,
    });

    expect(within(negativeRow).getAllByText("-2")).toHaveLength(2);
    expect(within(overReservedRow).getByText("-2")).toBeInTheDocument();
    expect(within(overReservedRow).getByText("2")).toBeInTheDocument();
  });

  it("shows empty states when the Shop has no reservations or matching movements", async () => {
    render(<StockWorkspace />);

    const reservationsHeading = screen.getByRole("heading", {
      name: "Reservations",
    });
    const reservationsSection = reservationsHeading.closest("section");
    expect(reservationsSection).not.toBeNull();
    expect(
      await within(reservationsSection!).findByText(
        "No reservation history for this Shop.",
      ),
    ).toBeInTheDocument();
    expect(
      await screen.findByText("No movements match these filters."),
    ).toBeInTheDocument();
  });
});
