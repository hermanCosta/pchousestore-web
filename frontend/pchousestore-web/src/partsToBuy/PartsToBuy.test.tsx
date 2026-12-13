import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import PartsToBuy from "./PartsToBuy";
import {
  createManualPartsToBuyEntry,
  getCatalogProductOptions,
  getPartsToBuy,
  removeManualPartsToBuyEntry,
  updateManualPartsToBuyEntry,
} from "./partsToBuyApi";

vi.mock("./partsToBuyApi", () => ({
  createManualPartsToBuyEntry: vi.fn(),
  getCatalogProductOptions: vi.fn(),
  getPartsToBuy: vi.fn(),
  removeManualPartsToBuyEntry: vi.fn(),
  updateManualPartsToBuyEntry: vi.fn(),
}));

const demandResponse = {
  serviceOrderDemand: [
    {
      productId: "5",
      productName: "SSD 1TB",
      totalUncoveredQuantity: 6,
      availableStockQuantity: 2,
      quantityToBuy: 4,
      latestServiceOrderCreatedAtUtc: "2026-12-13T10:00:00Z",
      serviceOrders: [
        {
          serviceOrderId: "90",
          displayNumber: 104,
          createdAtUtc: "2026-12-13T10:00:00Z",
          customerName: "Test Customer",
          deviceBrand: "Dell",
          deviceModel: "Latitude 5420",
          uncoveredQuantity: 6,
        },
      ],
    },
  ],
  manualEntries: [
    {
      id: "31",
      productCatalogItemId: null,
      productName: null,
      description: "USB-C adapter",
      quantity: 3,
      referenceUrls: ["https://parts.example/usb-c"],
      createdAtUtc: "2026-12-12T10:00:00Z",
      updatedAtUtc: "2026-12-12T10:00:00Z",
    },
  ],
};

const getPartsMock = vi.mocked(getPartsToBuy);
const getProductsMock = vi.mocked(getCatalogProductOptions);
const createMock = vi.mocked(createManualPartsToBuyEntry);
const updateMock = vi.mocked(updateManualPartsToBuyEntry);
const removeMock = vi.mocked(removeManualPartsToBuyEntry);

describe("Parts to Buy workspace", () => {
  beforeEach(() => {
    getPartsMock.mockReset().mockResolvedValue(demandResponse);
    getProductsMock.mockReset().mockResolvedValue([
      {
        id: "5",
        kind: "PRODUCT",
        name: "SSD 1TB",
        sku: "SKU-12345678",
        isActive: true,
        referenceUrls: ["https://parts.example/ssd"],
      },
    ]);
    createMock.mockReset().mockResolvedValue({
      id: "32",
      productCatalogItemId: null,
      productName: null,
      description: "USB hub",
      quantity: 2,
      referenceUrls: [],
      createdAtUtc: "2026-12-13T11:00:00Z",
      updatedAtUtc: "2026-12-13T11:00:00Z",
    });
    updateMock.mockReset().mockResolvedValue({
      id: "31",
      productCatalogItemId: null,
      productName: null,
      description: "USB-C adapter",
      quantity: 3,
      referenceUrls: [],
      createdAtUtc: "2026-12-12T10:00:00Z",
      updatedAtUtc: "2026-12-13T11:00:00Z",
    });
    removeMock.mockReset().mockResolvedValue(undefined);
  });

  afterEach(() => {
    cleanup();
  });

  it(
    "keeps calculated service order demand separate from manual entries",
    async () => {
      render(<PartsToBuy />);

      expect(
        await screen.findByRole("heading", { name: "Service order demand" }),
      ).toBeInTheDocument();
      expect(screen.getByText("SSD 1TB")).toBeInTheDocument();
      expect(screen.getByText("4 unit(s) to buy")).toBeInTheDocument();
      expect(screen.getByText("#104")).toBeInTheDocument();
      expect(screen.getByText("Test Customer")).toBeInTheDocument();
      expect(screen.getByText("Dell Latitude 5420")).toBeInTheDocument();
      expect(
        screen.getByRole("heading", { name: "Manual entries" }),
      ).toBeInTheDocument();
      expect(screen.getByText("USB-C adapter")).toBeInTheDocument();
      expect(
        screen.getByRole("link", { name: "https://parts.example/usb-c" }),
      ).toHaveAttribute("target", "_blank");
      expect(getPartsMock).toHaveBeenCalledWith("", expect.any(AbortSignal));
    },
  );

  it(
    "shows the empty workspace message and keeps manual entry available",
    async () => {
      getPartsMock.mockResolvedValue({
        serviceOrderDemand: [],
        manualEntries: [],
      });
      render(<PartsToBuy />);

      expect(await screen.findByRole("status")).toHaveTextContent(
        "No parts to buy yet",
      );
      expect(
        screen.getByRole("button", { name: "Add manual entry" }),
      ).toBeInTheDocument();
    },
  );

  it(
    "creates a free-text manual entry only after employee verification",
    async () => {
      const user = userEvent.setup();
      render(<PartsToBuy />);

      await user.click(
        screen.getByRole("button", { name: "Add manual entry" }),
      );
      await user.selectOptions(
        screen.getByLabelText("Entry type"),
        "description",
      );
      await user.type(screen.getByLabelText("Part description"), "USB hub");
      await user.clear(screen.getByLabelText("Quantity"));
      await user.type(screen.getByLabelText("Quantity"), "2");
      await user.type(
        screen.getByLabelText("Reference URLs (one per line)"),
        "https://parts.example/usb-hub",
      );
      await user.click(
        screen.getByRole("button", {
          name: "Continue with employee verification",
        }),
      );

      await user.type(
        await screen.findByLabelText("Employee employee code"),
        "parts-employee",
      );
      await user.type(
        screen.getByLabelText("Employee password"),
        "correct-horse",
      );
      await user.click(
        screen.getByRole("button", { name: "Confirm change" }),
      );

      await waitFor(() =>
        expect(createMock).toHaveBeenCalledWith(
          {
            productCatalogItemId: null,
            description: "USB hub",
            quantity: 2,
            referenceUrls: ["https://parts.example/usb-hub"],
          },
          { employeeCode: "parts-employee", password: "correct-horse" },
        ),
      );
      expect(await screen.findByRole("status")).toHaveTextContent(
        "Manual Parts to Buy entry created.",
      );
      expect(getPartsMock).toHaveBeenCalledTimes(2);
    },
  );

  it(
    "requires an employee challenge before permanently removing a manual entry",
    async () => {
      const user = userEvent.setup();
      render(<PartsToBuy />);

      await user.click(
        await screen.findByRole("button", { name: "Remove permanently" }),
      );
      expect(
        screen.getByText(/cannot be restored/i),
      ).toBeInTheDocument();
      await user.type(
        await screen.findByLabelText("Employee employee code"),
        "parts-employee",
      );
      await user.type(
        screen.getByLabelText("Employee password"),
        "correct-horse",
      );
      await user.click(screen.getByRole("button", { name: "Confirm change" }));

      await waitFor(() =>
        expect(removeMock).toHaveBeenCalledWith("31", {
          employeeCode: "parts-employee",
          password: "correct-horse",
        }),
      );
      expect(await screen.findByRole("status")).toHaveTextContent(
        "Manual entry permanently removed.",
      );
    },
  );
});
