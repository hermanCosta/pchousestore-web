import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import ServiceOrderList from "./ServiceOrderList";
import {
  getServiceOrdersPage,
  getServiceOrderFinancialDetails,
  startServiceOrderWork,
} from "./serviceOrderListApi";
import { getServiceOrderDetail } from "./serviceOrderDetailApi";

vi.mock("./serviceOrderListApi", () => ({
  getServiceOrdersPage: vi.fn(),
  getServiceOrderFinancialDetails: vi.fn(),
  startServiceOrderWork: vi.fn(),
}));

vi.mock("./serviceOrderDetailApi", () => ({
  getServiceOrderDetail: vi.fn(),
}));

vi.mock("./CreateServiceOrder", () => ({
  default: ({ onCreated }: { onCreated: (displayNumber: number) => void }) => (
    <button type="button" onClick={() => onCreated(126)}>
      Complete mock booking
    </button>
  ),
}));

const getPageMock = vi.mocked(getServiceOrdersPage);
const getFinancialDetailsMock = vi.mocked(getServiceOrderFinancialDetails);
const getDetailMock = vi.mocked(getServiceOrderDetail);
const startWorkMock = vi.mocked(startServiceOrderWork);

const startWorkResponse = {
  id: "123",
  displayNumber: 125,
  previousStatus: "CREATED",
  status: "IN_PROGRESS",
  technicalOutcome: null,
  updatedAt: "2026-12-13T10:00:00Z",
  updatedBy: { id: "91", name: "Verified Employee" },
  event: {
    id: "501",
    eventType: "SERVICE_ORDER_STARTED",
    occurredAt: "2026-12-13T10:00:00Z",
  },
  note: {
    id: "601",
    text: "Work started by Verified Employee.",
    createdAt: "2026-12-13T10:00:00Z",
  },
};

const sampleItem = {
  id: "123",
  displayNumber: 125,
  status: "IN_PROGRESS",
  technicalOutcome: null,
  createdAtUtc: "2026-12-10T14:30:00Z",
  customer: {
    id: "42",
    name: "John Smith",
    phone: "+3531234567",
    email: "john@example.ie",
  },
  device: {
    brand: "Dell",
    model: "Inspiron 15",
    serialNumber: "ABC123",
  },
  balanceDue: 50,
};

function page(items = [sampleItem], totalItems = items.length, totalPages = 1) {
  return {
    items,
    page: 1,
    pageSize: 20,
    totalItems,
    totalPages,
  };
}

describe("ServiceOrderList", () => {
  beforeEach(() => {
    getPageMock.mockReset().mockResolvedValue(page());
    getFinancialDetailsMock.mockReset().mockResolvedValue({
      serviceOrderId: "123",
      currencyCode: "EUR",
      total: 50,
      balanceDue: 0,
      settledPaymentsTotal: 50,
      appliedDepositsTotal: 0,
      settledRefundsTotal: 0,
      transactions: [],
      deposits: [],
    });
    startWorkMock.mockReset().mockResolvedValue(startWorkResponse);
    getDetailMock.mockReset().mockResolvedValue({
      id: "123",
      displayNumber: 125,
      status: "IN_PROGRESS",
      technicalOutcome: null,
      createdAtUtc: "2026-12-10T14:30:00Z",
      pickedAtUtc: null,
      currencyCode: "EUR",
      badSector: null,
      lineEditsLocked: false,
      customer: {
        id: "42",
        displayName: "John Smith",
        phone: "+3531234567",
        email: "john@example.ie",
      },
      device: {
        id: "device-1",
        brand: "Dell",
        model: "Inspiron 15",
        serialNumber: "ABC123",
      },
      items: [
        {
          id: "1",
          catalogItemId: "2",
          itemType: "PRODUCT",
          nameSnapshot: "Laptop repair",
          descriptionSnapshot: null,
          quantity: 1,
          unitPrice: 50,
          discount: 0,
          taxableAmount: 50,
          taxCodeSnapshot: null,
          taxRateSnapshot: null,
          taxAmount: 0,
          lineTotal: 50,
        },
      ],
      faults: [
        { id: "1", faultId: "2", descriptionSnapshot: "Does not power on" },
      ],
      financial: {
        serviceOrderId: "123",
        currencyCode: "EUR",
        total: 50,
        balanceDue: 0,
        settledPaymentsTotal: 50,
        appliedDepositsTotal: 0,
        settledRefundsTotal: 0,
        transactions: [],
        deposits: [],
      },
      parts: {
        serviceOrderId: "123",
        requirements: [
          {
            requirementId: "1",
            serviceOrderItemId: "1",
            productCatalogItemId: "3",
            productName: "SSD",
            requiredQuantity: 1,
            blocksWork: true,
            status: "OPEN",
            reservedQuantity: 0,
            coveredQuantity: 0,
            uncoveredQuantity: 1,
            activeReservedQuantity: 0,
            consumedQuantity: 0,
            reversedQuantity: 0,
            releasedQuantity: 0,
          },
        ],
      },
      history: { items: [], nextCursor: null },
    });
  });

  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it("keeps filters collapsed until the operator expands the panel", async () => {
    render(<ServiceOrderList />);
    await screen.findByText("#125");
    expect(
      screen.queryByRole("searchbox", { name: "Search service orders" }),
    ).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    expect(
      screen.getByRole("searchbox", { name: "Search service orders" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Hide filters" }),
    ).toHaveAttribute("aria-expanded", "true");
  });

  it("loads and displays the Shop-scoped list projection", async () => {
    render(<ServiceOrderList />);

    expect(await screen.findByText("#125")).toBeInTheDocument();
    expect(screen.getByText("John Smith")).toBeInTheDocument();
    expect(screen.getByText(/SN: ABC123/)).toBeInTheDocument();
    expect(screen.getByText("€50.00")).toBeInTheDocument();
    expect(getPageMock).toHaveBeenCalledWith(
      expect.objectContaining({
        page: 1,
        pageSize: 20,
        sortBy: "createdAt",
        sortDirection: "desc",
      }),
    );
  });

  it("opens the read-only financial details panel for the selected order", async () => {
    render(<ServiceOrderList />);

    await screen.findByText("#125");
    await userEvent.click(
      screen.getByRole("button", { name: "Financial details" }),
    );

    expect(await screen.findByText("Order total")).toBeInTheDocument();
    expect(getFinancialDetailsMock).toHaveBeenCalledWith(
      "123",
      expect.objectContaining({ signal: expect.any(AbortSignal) }),
    );
    expect(
      screen.getByRole("button", { name: "Hide financial details" }),
    ).toHaveAttribute("aria-expanded", "true");
  });

  it("opens consolidated read-only order details from the list", async () => {
    render(<ServiceOrderList />);
    await screen.findByText("#125");
    await userEvent.click(
      screen.getByRole("button", { name: "Order details" }),
    );

    expect(await screen.findByText("Customer and device")).toBeInTheDocument();
    expect(
      screen
        .getAllByText("Laptop repair")
        .some((element) => element.tagName === "STRONG"),
    ).toBe(true);
    expect(screen.getByText("Does not power on")).toBeInTheDocument();
    expect(screen.getByText("Parts and stock")).toBeInTheDocument();
    expect(screen.getByText("SSD")).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { name: "Financial details" }),
    ).toBeInTheDocument();
    expect(screen.getByText("History")).toBeInTheDocument();
    expect(getDetailMock).toHaveBeenCalledWith(
      "123",
      expect.objectContaining({ signal: expect.any(AbortSignal) }),
    );
  });

  it("offers Start work only for CREATED orders", async () => {
    const createdItem = { ...sampleItem, status: "CREATED" };
    getPageMock.mockResolvedValue(page([createdItem]));

    render(<ServiceOrderList />);

    expect(
      await screen.findByRole("button", { name: "Start work" }),
    ).toBeInTheDocument();
  });

  it("starts a CREATED order only after an employee credential challenge and refreshes the list", async () => {
    const createdItem = { ...sampleItem, status: "CREATED" };
    getPageMock
      .mockResolvedValueOnce(page([createdItem]))
      .mockResolvedValue(page([], 0, 0));
    vi.spyOn(crypto, "randomUUID").mockReturnValue(
      "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
    );

    render(<ServiceOrderList />);

    await screen.findByText("#125");
    await userEvent.click(screen.getByRole("button", { name: "Start work" }));

    expect(
      await screen.findByRole("dialog", { name: "Employee verification" }),
    ).toBeInTheDocument();

    await userEvent.type(
      screen.getByLabelText("Employee employee code"),
      "employee-1",
    );
    await userEvent.type(screen.getByLabelText("Employee password"), "secret");
    await userEvent.click(
      screen.getByRole("button", { name: "Confirm change" }),
    );

    await waitFor(() =>
      expect(startWorkMock).toHaveBeenCalledWith(
        "123",
        { employeeCode: "employee-1", password: "secret" },
        "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
      ),
    );
    expect(await screen.findByRole("status")).toHaveTextContent(
      "Service order #125 started by Verified Employee.",
    );
    await waitFor(() => expect(getPageMock).toHaveBeenCalledTimes(2));
    expect(screen.queryByRole("button", { name: "Start work" })).toBeNull();
  });

  it("debounces search input by 300 ms and resets pagination", async () => {
    vi.useFakeTimers();
    getPageMock.mockResolvedValue(page([sampleItem], 25, 2));
    render(<ServiceOrderList />);
    fireEvent.click(screen.getByRole("button", { name: "Filters" }));

    const search = screen.getByRole("searchbox", {
      name: "Search service orders",
    });
    fireEvent.change(search, { target: { value: "john" } });

    await act(async () => {
      await vi.advanceTimersByTimeAsync(299);
    });
    expect(getPageMock).toHaveBeenCalledTimes(1);

    await act(async () => {
      await vi.advanceTimersByTimeAsync(1);
    });
    expect(getPageMock).toHaveBeenLastCalledWith(
      expect.objectContaining({ search: "john", page: 1 }),
    );
  });

  it("resets to the first page when a status filter changes", async () => {
    getPageMock.mockResolvedValue(page([sampleItem], 25, 2));
    render(<ServiceOrderList />);

    await screen.findByText("#125");
    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    fireEvent.click(screen.getByRole("button", { name: "Next" }));
    await waitFor(() =>
      expect(getPageMock).toHaveBeenLastCalledWith(
        expect.objectContaining({ page: 2 }),
      ),
    );

    fireEvent.click(screen.getByRole("checkbox", { name: "In Progress" }));
    await waitFor(() =>
      expect(getPageMock).toHaveBeenLastCalledWith(
        expect.objectContaining({
          statuses: ["IN_PROGRESS"],
          page: 1,
        }),
      ),
    );
  });

  it("converts inclusive local date filters to an exclusive UTC upper bound", async () => {
    render(<ServiceOrderList />);

    await screen.findByText("#125");
    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    const createdFromInput = screen.getByLabelText("Created from");
    const createdToInput = screen.getByLabelText("Created to");
    expect(createdFromInput).toHaveAttribute("type", "date");
    expect(createdFromInput).toHaveAttribute("lang", "en-IE");
    expect(createdToInput).toHaveAttribute("type", "date");
    expect(createdToInput).toHaveAttribute("lang", "en-IE");
    fireEvent.change(createdFromInput, {
      target: { value: "2026-12-01" },
    });
    fireEvent.change(createdToInput, {
      target: { value: "2026-12-10" },
    });

    await waitFor(() => {
      const lastQuery = getPageMock.mock.calls.at(-1)?.[0];
      expect(lastQuery?.createdFrom).toBe(
        new Date(2026, 11, 1, 0, 0, 0, 0).toISOString(),
      );
      expect(lastQuery?.createdTo).toBe(
        new Date(2026, 11, 11, 0, 0, 0, 0).toISOString(),
      );
    });
  });

  it("rejects a date range when the start date is after the end date", async () => {
    render(<ServiceOrderList />);
    await screen.findByText("#125");
    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    fireEvent.change(screen.getByLabelText("Created from"), {
      target: { value: "2026-12-11" },
    });
    await waitFor(() => expect(getPageMock).toHaveBeenCalledTimes(2));
    getPageMock.mockClear();

    fireEvent.change(screen.getByLabelText("Created to"), {
      target: { value: "2026-12-10" },
    });
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "The start date cannot be after the end date.",
    );
    expect(getPageMock).not.toHaveBeenCalled();
  });

  it("opens the booking form and refreshes the list after creation", async () => {
    getPageMock
      .mockResolvedValueOnce(page([], 0, 0))
      .mockResolvedValue(page([sampleItem]));

    render(<ServiceOrderList />);

    await screen.findByText("No service orders found.");
    await userEvent.click(
      screen.getByRole("button", { name: "Create service order" }),
    );

    await userEvent.click(
      screen.getByRole("button", { name: "Complete mock booking" }),
    );

    expect(await screen.findByRole("status")).toHaveTextContent(
      "Service order #126 created successfully.",
    );
    await waitFor(() => expect(getPageMock).toHaveBeenCalledTimes(2));
    expect(await screen.findByText("#125")).toBeInTheDocument();
  });

  it("shows the empty state for an empty page", async () => {
    getPageMock.mockResolvedValue(page([], 0, 0));
    render(<ServiceOrderList />);

    expect(
      await screen.findByText("No service orders found."),
    ).toBeInTheDocument();
  });

  it("reports API errors without hiding the filter controls", async () => {
    getPageMock.mockRejectedValue(new Error("Service orders are unavailable."));
    render(<ServiceOrderList />);

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Service orders are unavailable.",
    );
    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    expect(
      screen.getByRole("searchbox", { name: "Search service orders" }),
    ).toBeInTheDocument();
  });
});
