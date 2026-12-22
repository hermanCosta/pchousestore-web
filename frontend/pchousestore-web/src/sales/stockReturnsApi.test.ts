import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  createStockReturn,
  inspectStockReturnLine,
  listStockReturnsForSale,
  listStockReturnsForServiceOrder,
  StockReturnApiError,
} from "./stockReturnsApi";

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

describe("Stock returns API", () => {
  beforeEach(() => {
    tokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("loads physical returns for a Sale with inspection state", async () => {
    const returns = [
      {
        id: "7001",
        saleId: "1001",
        serviceOrderId: null,
        refundPaymentTransactionId: "9001",
        status: "PARTIALLY_DISPOSED",
        returnedAtUtc: "2026-12-21T10:00:00Z",
        returnedByEmployeeId: 41,
        notes: "Customer return",
        lines: [
          {
            id: "7101",
            sourceItemId: "1101",
            productCatalogItemId: "2101",
            quantityReceived: 2,
            inspectionStatus: "INSPECTED",
            disposition: "RESTOCK",
            inspectedByEmployeeId: 42,
            inspectedAtUtc: "2026-12-21T10:10:00Z",
            notes: null,
          },
        ],
      },
    ];
    fetchMock.mockResolvedValue(jsonResponse(returns));

    await expect(listStockReturnsForSale("1001")).resolves.toEqual(returns);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/stock-returns?saleId=1001",
    );
    expect(init?.method).toBe("GET");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
  });

  it("loads physical returns for a ServiceOrder", async () => {
    const returns = [
      {
        id: "7002",
        saleId: null,
        serviceOrderId: "2001",
        refundPaymentTransactionId: null,
        status: "RECEIVED",
        returnedAtUtc: "2026-12-21T10:00:00Z",
        returnedByEmployeeId: 41,
        notes: "Service part returned",
        lines: [
          {
            id: "7102",
            sourceItemId: "2101",
            productCatalogItemId: "3101",
            quantityReceived: 1,
            inspectionStatus: "PENDING_INSPECTION",
            disposition: null,
            inspectedByEmployeeId: null,
            inspectedAtUtc: null,
            notes: null,
          },
        ],
      },
    ];
    fetchMock.mockResolvedValue(jsonResponse(returns));

    await expect(listStockReturnsForServiceOrder("2001")).resolves.toEqual(
      returns,
    );

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/stock-returns?serviceOrderId=2001",
    );
    expect(init?.method).toBe("GET");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
  });

  it("registers selected SaleItem quantities as pending physical inspection", async () => {
    const stockReturn = {
      id: "7001",
      saleId: "1001",
      serviceOrderId: null,
      refundPaymentTransactionId: "9001",
      status: "RECEIVED",
      returnedAtUtc: "2026-12-21T10:00:00Z",
      returnedByEmployeeId: 41,
      employeeNameSnapshot: "Alex Employee",
      lines: [
        {
          id: "7101",
          sourceItemId: "1101",
          productCatalogItemId: "2101",
          quantityReceived: 2,
          inspectionStatus: "PENDING_INSPECTION",
        },
      ],
    };
    fetchMock.mockResolvedValue(jsonResponse(stockReturn, 201));

    await expect(
      createStockReturn(
        {
          saleId: "1001",
          refundPaymentTransactionId: "9001",
          lines: [{ sourceItemId: "1101", quantity: 2 }],
          notes: "Customer returned two units.",
        },
        credentials,
        idempotencyKey,
      ),
    ).resolves.toEqual(stockReturn);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe("https://api.test/api/v1/stock-returns");
    expect(init?.method).toBe("POST");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    });
    expect(JSON.parse(String(init?.body))).toEqual({
      saleId: "1001",
      serviceOrderId: null,
      refundPaymentTransactionId: "9001",
      lines: [{ sourceItemId: "1101", quantity: 2 }],
      notes: "Customer returned two units.",
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
  });

  it("inspects a return line with RESTOCK disposition and an explicit partial quantity", async () => {
    const inspection = {
      stockReturnId: "7001",
      stockReturnLineId: "7101",
      inspectionStatus: "INSPECTED",
      disposition: "RESTOCK",
      inspectedAtUtc: "2026-12-21T10:10:00Z",
      inspectedByEmployeeId: 41,
      employeeNameSnapshot: "Alex Employee",
      pendingRemainderLineId: "7102",
    };
    fetchMock.mockResolvedValue(jsonResponse(inspection));

    await expect(
      inspectStockReturnLine(
        "7001",
        "7101",
        "RESTOCK",
        credentials,
        idempotencyKey,
        1,
      ),
    ).resolves.toEqual(inspection);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/stock-returns/7001/lines/7101/inspection",
    );
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      disposition: "RESTOCK",
      employeeCode: "EMP001",
      employeePassword: "secret",
      restockQuantity: 1,
    });
    expect(init?.headers).toMatchObject({
      Authorization: "Bearer shop-token",
      "Idempotency-Key": idempotencyKey,
    });
  });

  it("sends QUARANTINE or DISPOSE without a restock quantity", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse({
        stockReturnId: "7001",
        stockReturnLineId: "7101",
        inspectionStatus: "INSPECTED",
        disposition: "QUARANTINE",
        inspectedAtUtc: "2026-12-21T10:10:00Z",
        inspectedByEmployeeId: 41,
        employeeNameSnapshot: "Alex Employee",
        pendingRemainderLineId: null,
      }),
    );

    await inspectStockReturnLine(
      "7001",
      "7101",
      "QUARANTINE",
      credentials,
      idempotencyKey,
    );

    const [, init] = fetchMock.mock.calls[0]!;
    expect(JSON.parse(String(init?.body))).toEqual({
      disposition: "QUARANTINE",
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("preserves API error code and message for return conflicts", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          code: "stock_return_exceeds_net_consumed_quantity",
          message: "The return quantity exceeds the net consumed quantity.",
        },
        409,
      ),
    );

    const error = await createStockReturn(
      {
        saleId: "1001",
        lines: [{ sourceItemId: "1101", quantity: 3 }],
      },
      credentials,
      idempotencyKey,
    ).catch((caught: unknown) => caught);

    expect(error).toBeInstanceOf(StockReturnApiError);
    expect(error).toMatchObject({
      status: 409,
      code: "stock_return_exceeds_net_consumed_quantity",
      message: "The return quantity exceeds the net consumed quantity.",
    });
  });

  it("does not send a request when the Shop session token is missing", async () => {
    tokenMock.mockResolvedValue(null);

    await expect(
      createStockReturn(
        {
          saleId: "1001",
          lines: [{ sourceItemId: "1101", quantity: 1 }],
        },
        credentials,
        idempotencyKey,
      ),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");

    expect(fetchMock).not.toHaveBeenCalled();
  });
});
