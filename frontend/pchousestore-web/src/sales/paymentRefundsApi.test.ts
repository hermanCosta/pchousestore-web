import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  createPaymentRefund,
  PaymentRefundApiError,
  settlePaymentRefund,
  voidPaymentRefund,
} from "./paymentRefundsApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const tokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();
const credentials = { employeeCode: "MGR001", password: "secret" };
const idempotencyKey = "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452";

function jsonResponse(body: unknown, status = 200): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("Payment refunds API", () => {
  beforeEach(() => {
    tokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("creates a pending refund with original allocation references and manager challenge", async () => {
    const refund = {
      transactionId: "9001",
      targetKind: "SALE",
      targetId: "1001",
      originalTransactionId: "8001",
      kind: "REFUND",
      status: "PENDING",
      amountApplied: 30,
      currencyCode: "EUR",
      reason: "Customer returned items",
      createdAtUtc: "2026-12-16T10:00:00Z",
      settledAtUtc: null,
      allocations: [],
    };
    fetchMock.mockResolvedValue(jsonResponse(refund, 201));

    await expect(
      createPaymentRefund(
        "SALE",
        "1001",
        "8001",
        [{ originalPaymentAllocationId: "8101", amountApplied: 30 }],
        "Customer returned items",
        credentials,
        idempotencyKey,
      ),
    ).resolves.toEqual(refund);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe("https://api.test/api/v1/finance/refunds/");
    expect(init?.method).toBe("POST");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    });
    expect(JSON.parse(String(init?.body))).toEqual({
      targetKind: "SALE",
      targetId: "1001",
      originalPaymentTransactionId: "8001",
      allocations: [
        { originalPaymentAllocationId: "8101", amountApplied: 30 },
      ],
      reason: "Customer returned items",
      employeeCode: "MGR001",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
  });

  it("settles CASH and CARD refund allocations using their original tenders", async () => {
    const refund = {
      transactionId: "9001",
      targetKind: "SALE",
      targetId: "1001",
      originalTransactionId: "8001",
      kind: "REFUND",
      status: "SETTLED",
      amountApplied: 30,
      currencyCode: "EUR",
      reason: "Customer returned items",
      createdAtUtc: "2026-12-16T10:00:00Z",
      settledAtUtc: "2026-12-16T10:05:00Z",
      allocations: [],
    };
    fetchMock.mockResolvedValue(jsonResponse(refund));

    await expect(
      settlePaymentRefund(
        "9001",
        [
          {
            refundAllocationId: "9101",
            cashPaidOut: 10,
            cardRefundedAmount: null,
            providerReference: null,
          },
          {
            refundAllocationId: "9102",
            cashPaidOut: null,
            cardRefundedAmount: 20,
            providerReference: "terminal-refund-200",
          },
        ],
        credentials,
        idempotencyKey,
      ),
    ).resolves.toEqual(refund);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/finance/refunds/9001/settlement",
    );
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      allocations: [
        {
          refundAllocationId: "9101",
          cashPaidOut: 10,
          cardRefundedAmount: null,
          providerReference: null,
        },
        {
          refundAllocationId: "9102",
          cashPaidOut: null,
          cardRefundedAmount: 20,
          providerReference: "terminal-refund-200",
        },
      ],
      employeeCode: "MGR001",
      employeePassword: "secret",
    });
    expect(init?.headers).toMatchObject({
      Authorization: "Bearer shop-token",
      "Idempotency-Key": idempotencyKey,
    });
  });

  it("voids a pending refund with a documented reason and fresh manager challenge", async () => {
    const refund = {
      transactionId: "9001",
      targetKind: "SERVICE_DEPOSIT",
      targetId: "2001",
      originalTransactionId: "8001",
      kind: "DEPOSIT_REFUND",
      status: "VOIDED",
      amountApplied: 30,
      currencyCode: "EUR",
      reason: "Terminal declined the payout",
      createdAtUtc: "2026-12-16T10:00:00Z",
      settledAtUtc: null,
      allocations: [],
    };
    fetchMock.mockResolvedValue(jsonResponse(refund));

    await expect(
      voidPaymentRefund(
        "9001",
        "Terminal declined the payout",
        credentials,
        idempotencyKey,
      ),
    ).resolves.toEqual(refund);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/finance/refunds/9001/void",
    );
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      reason: "Terminal declined the payout",
      employeeCode: "MGR001",
      employeePassword: "secret",
    });
  });

  it("preserves API error code and message for refund conflicts", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          code: "refund_exceeds_original_allocation",
          message: "The requested refund exceeds the remaining capacity.",
        },
        409,
      ),
    );

    const error = await createPaymentRefund(
      "SALE",
      "1001",
      "8001",
      [{ originalPaymentAllocationId: "8101", amountApplied: 40 }],
      "Customer returned items",
      credentials,
      idempotencyKey,
    ).catch((caught: unknown) => caught);

    expect(error).toBeInstanceOf(PaymentRefundApiError);
    expect(error).toMatchObject({
      status: 409,
      code: "refund_exceeds_original_allocation",
      message: "The requested refund exceeds the remaining capacity.",
    });
  });

  it("does not send a request when the Shop session token is missing", async () => {
    tokenMock.mockResolvedValue(null);

    await expect(
      createPaymentRefund(
        "SALE",
        "1001",
        "8001",
        [{ originalPaymentAllocationId: "8101", amountApplied: 30 }],
        "Customer returned items",
        credentials,
        idempotencyKey,
      ),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");

    expect(fetchMock).not.toHaveBeenCalled();
  });
});
