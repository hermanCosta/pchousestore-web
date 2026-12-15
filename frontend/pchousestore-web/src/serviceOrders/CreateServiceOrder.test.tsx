import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import CreateServiceOrder from "./CreateServiceOrder";
import {
  createCustomer,
  createServiceOrder,
  searchCatalogueItems,
  searchCustomers,
  searchDevices,
  searchFaults,
} from "./serviceOrderCreationApi";

vi.mock("./serviceOrderCreationApi", () => ({
  createCustomer: vi.fn(),
  createServiceOrder: vi.fn(),
  searchCatalogueItems: vi.fn(),
  searchCustomers: vi.fn(),
  searchDevices: vi.fn(),
  searchFaults: vi.fn(),
}));

const customer = {
  id: "10",
  firstName: "John",
  lastName: "Smith",
  phone: "+3531234567",
  phoneE164: "+3531234567",
  email: "john@example.ie",
  isActive: true,
};

const product = {
  id: "20",
  kind: "PRODUCT" as const,
  name: "SSD 500GB",
  sku: "SKU-12345678",
  listPrice: 50,
  description: null,
  requiresBadSectorCount: false,
  isActive: true,
};

const service = {
  id: "21",
  kind: "SERVICE" as const,
  name: "Operating system installation",
  sku: null,
  listPrice: 80,
  description: "Install operating system",
  requiresBadSectorCount: true,
  isActive: true,
};

const fault = {
  id: "30",
  code: "FLT-000001",
  description: "Device does not start",
  isActive: true,
};

const created = {
  id: "100",
  displayNumber: 126,
  status: "CREATED",
  technicalOutcome: null,
  createdAtUtc: "2026-12-15T10:00:00Z",
  customer: { id: "10", name: "John Smith", phone: "+3531234567" },
  device: {
    id: "40",
    brand: "Dell",
    model: "Latitude",
    serialNumber: "ABC123",
  },
  lines: [],
  faults: [],
  badSector: null,
  totalAmount: 50,
  balanceDue: 50,
  history: [],
};

const mocks = {
  searchCustomers: vi.mocked(searchCustomers),
  searchDevices: vi.mocked(searchDevices),
  searchCatalogueItems: vi.mocked(searchCatalogueItems),
  searchFaults: vi.mocked(searchFaults),
  createCustomer: vi.mocked(createCustomer),
  createServiceOrder: vi.mocked(createServiceOrder),
};

describe("CreateServiceOrder", () => {
  beforeEach(() => {
    mocks.searchCustomers.mockReset().mockResolvedValue([customer]);
    mocks.searchDevices.mockReset().mockResolvedValue([]);
    mocks.searchCatalogueItems
      .mockReset()
      .mockResolvedValue([product, service]);
    mocks.searchFaults.mockReset().mockResolvedValue([fault]);
    mocks.createCustomer.mockReset();
    mocks.createServiceOrder.mockReset().mockResolvedValue(created);
    vi.spyOn(crypto, "randomUUID").mockReturnValue(
      "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
    );
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it(
    "creates a ServiceOrder with the canonical booking payload and fresh employee challenge",
    async () => {
      const user = userEvent.setup();
      const onCreated = vi.fn();
      render(<CreateServiceOrder onCreated={onCreated} />);

      await screen.findByRole("option", { name: /John Smith/ });
      await user.selectOptions(screen.getByLabelText("Select customer"), "10");
      await user.type(screen.getByLabelText("Brand"), "Dell");
      await user.type(screen.getByLabelText("Model"), "Latitude");
      await user.type(screen.getByLabelText("Serial number"), "ABC123");
      await user.click(
        screen.getByRole("checkbox", { name: /Device does not start/ }),
      );
      await user.selectOptions(screen.getByLabelText("Catalogue item"), "20");
      await user.click(screen.getByRole("button", { name: "Add item" }));
      await user.type(
        screen.getByLabelText("Initial note (optional)"),
        "Customer reports random shutdowns.",
      );

      await user.click(
        screen.getByRole("button", {
          name: "Verify employee and create Service Order",
        }),
      );
      expect(
        await screen.findByRole("dialog", { name: "Employee verification" }),
      ).toBeInTheDocument();

      await user.type(
        screen.getByLabelText("Employee employee code"),
        "EMP001",
      );
      await user.type(
        screen.getByLabelText("Employee password"),
        "employee-secret",
      );
      await user.click(screen.getByRole("button", { name: "Confirm change" }));

      await waitFor(() =>
        expect(mocks.createServiceOrder).toHaveBeenCalledWith(
          expect.objectContaining({
            customerId: "10",
            newDevice: {
              brand: "Dell",
              model: "Latitude",
              serialNumber: "ABC123",
            },
            faultIds: ["30"],
            lines: [{ catalogueItemId: "20", quantity: 1, discount: 0 }],
            badSector: null,
            initialNote: "Customer reports random shutdowns.",
            employeeCode: "EMP001",
            employeePassword: "employee-secret",
          }),
          "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
        ),
      );
      expect(onCreated).toHaveBeenCalledWith(126);
    },
  );

  it(
    "requires a bad-sector count when a selected Service requires it",
    async () => {
      const user = userEvent.setup();
      render(<CreateServiceOrder onCreated={vi.fn()} />);
      await screen.findByRole("option", { name: /John Smith/ });

      await user.selectOptions(screen.getByLabelText("Select customer"), "10");
      await user.type(screen.getByLabelText("Brand"), "Dell");
      await user.type(screen.getByLabelText("Model"), "Latitude");
      await user.type(screen.getByLabelText("Serial number"), "ABC123");
      await user.click(
        screen.getByRole("checkbox", { name: /Device does not start/ }),
      );
      await user.selectOptions(screen.getByLabelText("Catalogue item"), "21");
      await user.click(screen.getByRole("button", { name: "Add item" }));

      expect(screen.getByLabelText(/HDD bad-sector count/)).toBeRequired();
      await user.click(
        screen.getByRole("button", {
          name: "Verify employee and create Service Order",
        }),
      );
      expect(await screen.findByRole("alert")).toHaveTextContent(
        "Enter a whole-number HDD bad-sector count",
      );
      expect(mocks.createServiceOrder).not.toHaveBeenCalled();
    },
  );

  it(
    "creates a customer through CAT-01 and selects the returned record",
    async () => {
      const user = userEvent.setup();
      mocks.createCustomer.mockResolvedValue(customer);
      render(<CreateServiceOrder onCreated={vi.fn()} />);
      await screen.findByRole("option", { name: /John Smith/ });
      await user.click(
        screen.getByRole("button", { name: "Create customer" }),
      );

      await user.type(screen.getByLabelText("First name"), "John");
      await user.type(screen.getByLabelText("Last name"), "Smith");
      await user.type(screen.getByLabelText("Phone"), "+3531234567");
      await user.click(
        screen.getByRole("button", { name: "Save and select customer" }),
      );

      await waitFor(() =>
        expect(mocks.createCustomer).toHaveBeenCalledWith({
          firstName: "John",
          lastName: "Smith",
          phone: "+3531234567",
          isInternational: false,
          email: null,
        }),
      );
      expect(screen.getByLabelText("Select customer")).toHaveValue("10");
    },
  );
});
