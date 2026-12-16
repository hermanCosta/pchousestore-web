import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  getServiceOrderFinancialDetails,
  getServiceOrdersPage,
  ServiceOrderListApiError,
  startServiceOrderWork,
  ServiceOrderStartWorkApiError,
} from "./serviceOrderListApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const getShopAccessTokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();

function jsonResponse(body: unknown, status = 200): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

const page = {
  items: [],
  page: 2,
  pageSize: 25,
  totalItems: 30,
  totalPages: 2,
};

describe("getServiceOrdersPage", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("sends filters, sorting and pagination with the authenticated Shop token", async () => {
    fetchMock.mockResolvedValue(jsonResponse(page));
    const controller = new AbortController();

    await expect(
      getServiceOrdersPage({
        search: " John ",
        statuses: ["CREATED", "IN_PROGRESS"],
        createdFrom: "2026-12-01T00:00:00.000Z",
        createdTo: "2026-12-11T00:00:00.000Z",
        page: 2,
        pageSize: 25,
        sortBy: "displayNumber",
        sortDirection: "asc",
        signal: controller.signal,
      }),
    ).resolves.toEqual(page);

    const [requestUrl, requestInit] = fetchMock.mock.calls[0]!;
    const url = new URL(String(requestUrl));
    expect(url.pathname).toBe("/api/v1/service-orders");
    expect(url.searchParams.get("search")).toBe("John");
    expect(url.searchParams.get("status")).toBe("CREATED,IN_PROGRESS");
    expect(url.searchParams.get("createdFrom")).toBe(
      "2026-12-01T00:00:00.000Z",
    );
    expect(url.searchParams.get("createdTo")).toBe("2026-12-11T00:00:00.000Z");
    expect(url.searchParams.get("page")).toBe("2");
    expect(url.searchParams.get("pageSize")).toBe("25");
    expect(url.searchParams.get("sortBy")).toBe("displayNumber");
    expect(url.searchParams.get("sortDirection")).toBe("asc");
    expect(url.searchParams.has("companyId")).toBe(false);
    expect(url.searchParams.has("shopId")).toBe(false);
    expect(requestInit?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
    expect(requestInit?.signal).toBe(controller.signal);
  });

  it("does not request the API without a Shop token", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);
    await expect(getServiceOrdersPage()).rejects.toThrow(
      "Your Shop session has expired. Sign in again.",
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("exposes the stable API error code and message", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        { code: "validation_failed", message: "Invalid date range." },
        400,
      ),
    );

    await expect(getServiceOrdersPage()).rejects.toMatchObject({
      name: "ServiceOrderListApiError",
      status: 400,
      code: "validation_failed",
      message: "Invalid date range.",
    } satisfies Partial<ServiceOrderListApiError>);
  });
});

describe("startServiceOrderWork", () => {
  const credentials = { employeeCode: "employee-1", password: "secret" };
  const idempotencyKey = "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452";
  const response = {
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

  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("posts the employee challenge and Idempotency-Key without client-supplied Shop scope", async () => {
    fetchMock.mockResolvedValue(jsonResponse(response));

    await expect(
      startServiceOrderWork("123", credentials, idempotencyKey),
    ).resolves.toEqual(response);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/service-orders/123/start-work",
    );
    expect(init?.method).toBe("POST");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    });
    expect(JSON.parse(String(init?.body))).toEqual({
      employeeCode: "employee-1",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
  });

  it("preserves the operation-specific conflict code and message", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          code: "service_order_start_work_conflict",
          message: "Only a ServiceOrder in CREATED status can start work.",
        },
        409,
      ),
    );

    await expect(
      startServiceOrderWork("123", credentials, idempotencyKey),
    ).rejects.toMatchObject({
      name: "ServiceOrderStartWorkApiError",
      status: 409,
      code: "service_order_start_work_conflict",
      message: "Only a ServiceOrder in CREATED status can start work.",
    } satisfies Partial<ServiceOrderStartWorkApiError>);
  });

  it("does not send the command after the Shop session expires", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(
      startServiceOrderWork("123", credentials, idempotencyKey),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("getServiceOrderFinancialDetails", () => {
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

  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("reads the FIN-01 projection with the authenticated Shop token", async () => {
    fetchMock.mockResolvedValue(jsonResponse(details));
    const controller = new AbortController();

    await expect(
      getServiceOrderFinancialDetails("123", {
        signal: controller.signal,
      }),
    ).resolves.toEqual(details);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/service-orders/123/financial-details",
    );
    expect(init?.method).toBe("GET");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
    expect(init?.signal).toBe(controller.signal);
  });

  it("encodes the ServiceOrder identifier and does not send client scope", async () => {
    fetchMock.mockResolvedValue(jsonResponse(details));

    await getServiceOrderFinancialDetails("order/123");

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/service-orders/order%2F123/financial-details",
    );
    expect(init?.headers).not.toHaveProperty("X-Shop-Id");
    expect(init?.headers).not.toHaveProperty("X-Company-Id");
  });

  it("preserves the API error code and message", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          code: "service_order_not_found",
          message: "The ServiceOrder was not found in the active Shop.",
        },
        404,
      ),
    );

    await expect(getServiceOrderFinancialDetails("123")).rejects.toMatchObject({
      name: "ServiceOrderFinancialDetailsApiError",
      status: 404,
      code: "service_order_not_found",
      message: "The ServiceOrder was not found in the active Shop.",
    });
  });

  it("uses a fallback message when the API error body is not JSON", async () => {
    fetchMock.mockResolvedValue({
      ok: false,
      status: 500,
      json: vi.fn().mockRejectedValue(new Error("invalid json")),
    } as unknown as Response);

    await expect(getServiceOrderFinancialDetails("123")).rejects.toMatchObject({
      name: "ServiceOrderFinancialDetailsApiError",
      status: 500,
      code: null,
      message:
        "Service order financial details could not be retrieved (HTTP 500).",
    });
  });

  it("does not call the API after the Shop session expires", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(getServiceOrderFinancialDetails("123")).rejects.toThrow(
      "Your Shop session has expired. Sign in again.",
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
