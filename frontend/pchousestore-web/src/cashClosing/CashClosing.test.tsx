import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import CashClosing from "./CashClosing";
import {
  createDailyClosingCorrection,
  getCurrentDailyClosing,
  openDailyClosing,
  recordCashMovement,
} from "./cashClosingApi";

const { getShopAccessToken } = vi.hoisted(() => ({
  getShopAccessToken: vi.fn(),
}));

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken,
}));

vi.mock("../app/ManagerCredentialsDialog", () => ({
  default: ({
    open,
    credentialRole,
    onSubmit,
  }: {
    open: boolean;
    credentialRole: string;
    onSubmit: (credentials: {
      employeeCode: string;
      password: string;
    }) => Promise<boolean>;
  }) =>
    open ? (
      <div role="dialog">
        <span>{credentialRole}</span>
        <button
          onClick={() =>
            void onSubmit({ employeeCode: "manager-1", password: "secret" })
          }
        >
          Confirm credentials
        </button>
      </div>
    ) : null,
}));

vi.mock("./cashClosingApi", () => ({
  getCurrentDailyClosing: vi.fn(),
  openDailyClosing: vi.fn(),
  recordCashMovement: vi.fn(),
  closeDailyClosing: vi.fn(),
  createDailyClosingCorrection: vi.fn(),
}));

const openClosing = {
  id: "51",
  businessDate: "2026-12-16",
  status: "OPEN" as const,
  openingFloat: 100,
  expectedCash: null,
  countedCash: null,
  cashVariance: null,
  varianceReason: null,
  openedAtUtc: "2026-12-16T08:00:00Z",
  openedByEmployeeId: 8,
  closedAtUtc: null,
  closedByEmployeeId: null,
  cashCount: [],
  corrections: [],
  electronicTenderSummary: [
    {
      paymentMethodCode: "CARD",
      displayName: "Card",
      family: "ELECTRONIC",
      amountReceived: 125,
      amountRefunded: 10,
      netAmount: 115,
      receiptTransactionCount: 3,
      refundTransactionCount: 1,
    },
  ],
};

const closedClosing = {
  ...openClosing,
  status: "CLOSED" as const,
  expectedCash: 110,
  countedCash: 108,
  cashVariance: -2,
  varianceReason: "Short by two euro",
  closedAtUtc: "2026-12-16T18:00:00Z",
  closedByEmployeeId: 8,
  corrections: [
    {
      id: "77",
      dailyClosingId: "51",
      signedAmount: -2,
      reason: "Documented till correction",
      createdAtUtc: "2026-12-16T18:10:00Z",
      employeeId: 8,
    },
  ],
};

describe("Cash closing workspace", () => {
  beforeEach(() => {
    getShopAccessToken.mockResolvedValue("shop-token");
    vi.mocked(getCurrentDailyClosing).mockReset();
    vi.mocked(openDailyClosing).mockReset();
    vi.mocked(recordCashMovement).mockReset();
    vi.mocked(createDailyClosingCorrection).mockReset();
  });

  afterEach(() => {
    cleanup();
  });

  it("opens the daily drawer after Manager or Admin verification", async () => {
    const user = userEvent.setup();
    vi.mocked(getCurrentDailyClosing).mockResolvedValue(null);
    vi.mocked(openDailyClosing).mockResolvedValue(openClosing);

    render(<CashClosing />);
    await screen.findByRole("heading", { name: "Open today's cash drawer" });
    await user.click(screen.getByRole("button", { name: "Open cash drawer" }));

    expect(screen.getByRole("dialog")).toHaveTextContent("Manager or Admin");
    await user.click(
      screen.getByRole("button", { name: "Confirm credentials" }),
    );

    await waitFor(() =>
      expect(openDailyClosing).toHaveBeenCalledWith(0, {
        employeeCode: "manager-1",
        password: "secret",
      }),
    );
    expect(
      await screen.findByRole("heading", { name: "Daily cash drawer" }),
    ).toBeInTheDocument();
  });

  it("records employee-attributed cash movements and refreshes the drawer", async () => {
      const user = userEvent.setup();
      vi.mocked(getCurrentDailyClosing)
        .mockResolvedValueOnce(openClosing)
        .mockResolvedValueOnce(openClosing);
      vi.mocked(recordCashMovement).mockResolvedValue({
        id: "90",
        dailyClosingId: "51",
        movementType: "CASH_IN",
        amount: 20,
        reason: "Float top-up",
        occurredAtUtc: "2026-12-16T09:00:00Z",
        employeeId: 9,
        employeeNameSnapshot: "Shop Employee",
      });

      render(<CashClosing />);
      await screen.findByRole("heading", { name: "Record cash movement" });
      await user.selectOptions(screen.getByLabelText("Movement"), "CASH_IN");
      await user.type(screen.getByLabelText("Amount (€)"), "20");
      await user.type(screen.getByLabelText("Reason"), "Float top-up");
      await user.click(screen.getByRole("button", { name: "Record movement" }));

      expect(screen.getByRole("dialog")).toHaveTextContent("Employee");
      await user.click(
        screen.getByRole("button", { name: "Confirm credentials" }),
      );

      await waitFor(() =>
        expect(recordCashMovement).toHaveBeenCalledWith(
          "CASH_IN",
          20,
          "Float top-up",
          { employeeCode: "manager-1", password: "secret" },
        ),
      );
      expect(await screen.findByRole("status")).toHaveTextContent(
        "CASH IN of €20.00 recorded.",
      );
  });

  it("shows electronic tender separately from the cash drawer", async () => {
    vi.mocked(getCurrentDailyClosing).mockResolvedValue(openClosing);
    render(<CashClosing />);

    expect(await screen.findByText("Electronic tender")).toBeInTheDocument();
    expect(screen.getByText("€125.00")).toBeInTheDocument();
    const cardTenderRow = screen.getByRole("row", { name: /CARD/ });
    expect(cardTenderRow).toHaveTextContent("€10.00");
    expect(screen.getByText("€115.00")).toBeInTheDocument();
  });

  it("shows post-close corrections without changing the original snapshot", async () => {
      const user = userEvent.setup();
      vi.mocked(getCurrentDailyClosing).mockResolvedValue(closedClosing);
      vi.mocked(createDailyClosingCorrection).mockResolvedValue(
        closedClosing.corrections[0]!,
      );

      render(<CashClosing />);
      await screen.findByRole("heading", { name: "Post-close correction" });
      expect(screen.getByText("€110.00")).toBeInTheDocument();
      expect(screen.getByText("€108.00")).toBeInTheDocument();
      expect(screen.getByText("Documented till correction")).toBeInTheDocument();

      await user.type(screen.getByLabelText("Signed amount (€)"), "-1");
      await user.type(screen.getByLabelText("Reason"), "Additional correction");
      await user.click(screen.getByRole("button", { name: "Add correction" }));
      await user.click(
        screen.getByRole("button", { name: "Confirm credentials" }),
      );

      await waitFor(() =>
        expect(createDailyClosingCorrection).toHaveBeenCalledWith(
          "51",
          -1,
          "Additional correction",
          { employeeCode: "manager-1", password: "secret" },
        ),
      );
  });
});
