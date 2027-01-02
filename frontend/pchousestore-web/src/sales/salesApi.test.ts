import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  cancelSale,
  createSale,
  deliverSale,
  getSaleDetails,
  listSales,
  recordSalePayment,
  releaseSaleStock,
  reserveSaleStock,
  SalesApiError,
  searchSaleCatalogue,
  searchSaleCustomers,
  searchAvailableRefurbishedUnits,
} from "./salesApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const tokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();
const credentials = { employeeCode: "EMP001", password: "secret" };
const idempotencyKey = "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452";

function jsonResponse(body: unknown, status = 200): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("Sales API", () => {
  beforeEach(() => {
    tokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("lists Shop sales with supported filters and pagination", async () => {
    const page = {
      items: [],
      page: 2,
      pageSize: 20,
      totalCount: 21,
      totalPages: 2,
    };
    fetchMock.mockResolvedValue(jsonResponse(page));

    await expect(
      listSales({
        search: " Customer ",
        status: "OPEN",
        page: 2,
        pageSize: 20,
      }),
    ).resolves.toEqual(page);

    const [url, init] = fetchMock.mock.calls[0]!;
    const parsed = new URL(String(url));
    expect(parsed.pathname).toBe("/api/v1/sales");
    expect(parsed.searchParams.get("search")).toBe("Customer");
    expect(parsed.searchParams.get("status")).toBe("OPEN");
    expect(parsed.searchParams.get("page")).toBe("2");
    expect(parsed.searchParams.get("pageSize")).toBe("20");
    expect(parsed.searchParams.get("sortDirection")).toBe("desc");
    expect(parsed.searchParams.has("companyId")).toBe(false);
    expect(parsed.searchParams.has("shopId")).toBe(false);
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
  });

  it("requests only available refurbished units not linked to an active Sale", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse({
        items: [],
        totalPages: 1,
      }),
    );

    await expect(searchAvailableRefurbishedUnits("42")).resolves.toEqual([]);

    const [url, init] = fetchMock.mock.calls[0]!;
    const parsed = new URL(String(url));
    expect(parsed.pathname).toBe("/api/v1/refurbished-units");
    expect(parsed.searchParams.get("status")).toBe("AVAILABLE");
    expect(parsed.searchParams.get("productCatalogItemId")).toBe("42");
    expect(parsed.searchParams.get("excludeLinkedToNonCancelledSale")).toBe("true");
    expect(parsed.searchParams.get("page")).toBe("1");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
  });

  it("searches customers and catalogue using their existing query contracts", async () => {
    fetchMock
      .mockResolvedValueOnce(jsonResponse({ items: [] }))
      .mockResolvedValueOnce(jsonResponse({ items: [] }));

    await expect(searchSaleCustomers("Customer")).resolves.toEqual({
      items: [],
    });
    await expect(searchSaleCatalogue("Laptop")).resolves.toEqual({
      items: [],
    });

    expect(String(fetchMock.mock.calls[0]![0])).toBe(
      "https://api.test/api/v1/customers/queries",
    );
    expect(JSON.parse(String(fetchMock.mock.calls[0]![1]?.body))).toEqual({
      search: "Customer",
      includeInactive: false,
      page: 1,
      pageSize: 20,
    });
    expect(String(fetchMock.mock.calls[1]![0])).toBe(
      "https://api.test/api/v1/catalog-items/queries",
    );
    expect(JSON.parse(String(fetchMock.mock.calls[1]![1]?.body))).toEqual({
      search: "Laptop",
      includeInactive: false,
      page: 1,
      pageSize: 50,
    });
  });

  it("retrieves Sale details scoped by the authenticated Shop session", async () => {
    const details = {
      id: "1001",
      status: "OPEN",
      total: 100,
      amountPaid: 25,
      balanceDue: 75,
      deliveredAtUtc: null,
      deliveredByEmployeeNameSnapshot: null,
      cancelledAtUtc: null,
      cancelledByEmployeeNameSnapshot: null,
      cancellationReason: null,
      releasedReservationQuantity: null,
      lines: [],
    };
    fetchMock.mockResolvedValue(jsonResponse(details));

    await expect(getSaleDetails("1001")).resolves.toEqual(details);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe("https://api.test/api/v1/sales/1001");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
  });

  it("reserves and releases SaleItem stock with separate idempotent operations", async () => {
    fetchMock
      .mockResolvedValueOnce(jsonResponse({ reservedQuantity: 2 }))
      .mockResolvedValueOnce(jsonResponse({ releasedQuantity: 1 }));

    await reserveSaleStock("1001", "3001", 2, credentials, idempotencyKey);
    await releaseSaleStock("1001", "3001", 1, credentials, idempotencyKey);

    expect(String(fetchMock.mock.calls[0]![0])).toBe(
      "https://api.test/api/v1/sales/1001/items/3001/reservations",
    );
    expect(fetchMock.mock.calls[0]![1]?.headers).toMatchObject({
      "Idempotency-Key": idempotencyKey,
      "Content-Type": "application/json",
    });
    expect(JSON.parse(String(fetchMock.mock.calls[0]![1]?.body))).toEqual({
      requestedQuantity: 2,
      employeeCode: "EMP001",
      employeePassword: "secret",
    });

    expect(String(fetchMock.mock.calls[1]![0])).toBe(
      "https://api.test/api/v1/sales/1001/items/3001/reservation-releases",
    );
    expect(fetchMock.mock.calls[1]![1]?.headers).toMatchObject({
      "Idempotency-Key": idempotencyKey,
      "Content-Type": "application/json",
    });
    expect(JSON.parse(String(fetchMock.mock.calls[1]![1]?.body))).toEqual({
      quantity: 1,
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("creates a Sale with the HTTP contract's employee challenge and idempotency key", async () => {
    const created = {
      id: "1001",
      status: "OPEN",
      currencyCode: "EUR",
      createdAtUtc: "2026-12-15T10:00:00Z",
      customerId: "20",
      customerName: "Test Customer",
      total: 100,
      lines: [],
    };
    fetchMock.mockResolvedValue(jsonResponse(created, 201));

    await expect(
      createSale(
        "20",
        [{ catalogueItemId: "50", quantity: 2 }],
        credentials,
        idempotencyKey,
      ),
    ).resolves.toEqual(created);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe("https://api.test/api/v1/sales");
    expect(init?.method).toBe("POST");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    });
    expect(JSON.parse(String(init?.body))).toEqual({
      customerId: "20",
      lines: [{ catalogueItemId: "50", quantity: 2 }],
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
  });

  it("cancels an unpaid Sale with a reason and fresh employee challenge", async () => {
    const cancellation = {
      saleId: "1001",
      status: "CANCELLED",
      cancelledAtUtc: "2026-12-16T12:00:00Z",
      cancelledByEmployeeId: 91,
      employeeNameSnapshot: "Cancellation Employee",
      reason: "Customer changed mind",
      releasedReservationQuantity: 2,
    };
    fetchMock.mockResolvedValue(jsonResponse(cancellation));

    await expect(
      cancelSale("1001", "Customer changed mind", credentials, idempotencyKey),
    ).resolves.toEqual(cancellation);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/sales/1001/cancellations",
    );
    expect(init?.method).toBe("POST");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    });
    expect(JSON.parse(String(init?.body))).toEqual({
      reason: "Customer changed mind",
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
  });

  it("delivers a fully settled Sale with a fresh employee challenge", async () => {
    const delivery = {
      saleId: "1001",
      status: "DELIVERED",
      deliveredAtUtc: "2026-12-16T11:00:00Z",
      deliveredByEmployeeId: 91,
      employeeNameSnapshot: "Delivery Employee",
    };
    fetchMock.mockResolvedValue(jsonResponse(delivery));

    await expect(
      deliverSale("1001", credentials, idempotencyKey),
    ).resolves.toEqual(delivery);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe("https://api.test/api/v1/sales/1001/deliveries");
    expect(init?.method).toBe("POST");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    });
    expect(JSON.parse(String(init?.body))).toEqual({
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
  });

  it("records a Sale payment through the shared FIN-01 ledger contract", async () => {
    const receipt = {
      id: "7001",
      targetType: "SALE",
      targetId: "1001",
      kind: "PAYMENT",
      status: "SETTLED",
      amountApplied: 20,
      currencyCode: "EUR",
      createdAtUtc: "2026-12-16T10:00:00Z",
      settledAtUtc: "2026-12-16T10:00:00Z",
      balanceDue: 80,
      allocations: [
        {
          paymentMethodCode: "CASH",
          amountApplied: 20,
          amountTendered: 25,
          changeAmount: 5,
          providerReference: null,
        },
      ],
    };
    fetchMock.mockResolvedValue(jsonResponse(receipt));

    await expect(
      recordSalePayment(
        "1001",
        [
          {
            paymentMethodCode: "CASH",
            amountApplied: 20,
            amountTendered: 25,
            changeAmount: 5,
          },
        ],
        credentials,
        idempotencyKey,
      ),
    ).resolves.toEqual(receipt);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe("https://api.test/api/v1/sales/1001/payments");
    expect(init?.method).toBe("POST");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    });
    expect(JSON.parse(String(init?.body))).toEqual({
      allocations: [
        {
          paymentMethodCode: "CASH",
          amountApplied: 20,
          amountTendered: 25,
          changeAmount: 5,
        },
      ],
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
  });

  it("preserves structured API errors and does not request without a Shop token", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          code: "invalid_employee_credentials",
          message: "Challenge failed.",
        },
        401,
      ),
    );

    await expect(
      createSale(
        "20",
        [{ catalogueItemId: "50", quantity: 1 }],
        credentials,
        idempotencyKey,
      ),
    ).rejects.toMatchObject({
      name: "SalesApiError",
      status: 401,
      code: "invalid_employee_credentials",
      message: "Challenge failed.",
    } satisfies Partial<SalesApiError>);

    tokenMock.mockResolvedValue(null);
    fetchMock.mockReset();
    await expect(listSales()).rejects.toThrow(
      "Your Shop session has expired. Sign in again.",
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
