import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import ServiceOrderFinancialDetailsPanel from "./ServiceOrderFinancialDetailsPanel";
import { getServiceOrderFinancialDetails } from "./serviceOrderListApi";

vi.mock("./serviceOrderListApi", () => ({
  getServiceOrderFinancialDetails: vi.fn(),
}));

const getDetailsMock = vi.mocked(getServiceOrderFinancialDetails);

const details = {
  serviceOrderId: "123",
  currencyCode: "EUR",
  total: 150,
  balanceDue: 25,
  settledPaymentsTotal: 100,
  appliedDepositsTotal: 25,
  settledRefundsTotal: 0,
  transactions: [
    {
      id: "701",
      targetKind: "SERVICE_ORDER",
      kind: "PAYMENT",
      status: "SETTLED",
      amountApplied: 100,
      currencyCode: "EUR",
      createdAtUtc: "2026-12-15T10:00:00Z",
      settledAtUtc: "2026-12-15T10:00:00Z",
      originalTransactionId: null,
      reason: null,
      allocations: [
        {
          id: "801",
          paymentMethodCode: "CARD",
          amountApplied: 100,
          amountTendered: 100,
          changeAmount: null,
          cashPaidOut: null,
          cardRefundedAmount: null,
          originalPaymentAllocationId: null,
          providerReference: "terminal-123",
        },
      ],
    },
  ],
  deposits: [
    {
      id: "901",
      purpose: "PARTS",
      status: "HELD",
      targetAmount: 25,
      availableHeld: 25,
      receiptsSettled: 25,
      applicationsTotal: 25,
      refundsSettled: 0,
      forfeituresTotal: 0,
      currencyCode: "EUR",
    },
  ],
};

describe("ServiceOrderFinancialDetailsPanel", () => {
  beforeEach(() => {
    getDetailsMock.mockReset().mockResolvedValue(details);
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("shows authoritative totals, transaction allocations and separate deposit balances", async () => {
    render(<ServiceOrderFinancialDetailsPanel serviceOrderId="123" />);

    expect(await screen.findByText("Order total")).toBeInTheDocument();
    expect(screen.getByText("€150.00")).toBeInTheDocument();
    expect(screen.getByText("Settled payments")).toBeInTheDocument();
    expect(screen.getByText("Applied deposits")).toBeInTheDocument();
    expect(screen.getByText("Balance due")).toBeInTheDocument();

    expect(screen.getByText("Payment · Settled")).toBeInTheDocument();
    expect(screen.getByText("Card")).toBeInTheDocument();
    expect(screen.getByText("Tendered: €100.00")).toBeInTheDocument();
    expect(screen.getByText("Reference: terminal-123")).toBeInTheDocument();

    expect(screen.getByText("Parts · Held")).toBeInTheDocument();
    expect(screen.getByText("Available held")).toBeInTheDocument();
    expect(screen.getByText("Receipts settled")).toBeInTheDocument();
    expect(screen.getByText("Applications")).toBeInTheDocument();
    expect(
      screen.getByText(
        "Totals and balances are supplied by the FIN-01 financial projection.",
      ),
    ).toBeInTheDocument();
    expect(getDetailsMock).toHaveBeenCalledWith(
      "123",
      expect.objectContaining({ signal: expect.any(AbortSignal) }),
    );
  });

  it("shows an error and retries the read request", async () => {
    getDetailsMock
      .mockRejectedValueOnce(new Error("Financial details unavailable."))
      .mockResolvedValueOnce(details);

    render(<ServiceOrderFinancialDetailsPanel serviceOrderId="123" />);

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Financial details unavailable.",
    );
    await userEvent.click(screen.getByRole("button", { name: "Retry" }));

    expect(await screen.findByText("Order total")).toBeInTheDocument();
    expect(getDetailsMock).toHaveBeenCalledTimes(2);
  });
});
