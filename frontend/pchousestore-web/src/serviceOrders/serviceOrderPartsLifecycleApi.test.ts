import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  moveServiceOrderToAwaitingParts,
  resumeServiceOrderAfterParts,
  ServiceOrderPartsLifecycleApiError,
} from "./serviceOrderPartsLifecycleApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const getShopAccessTokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();
const idempotencyKey = "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452";
const credentials = { employeeCode: "EMP001", password: "secret" };

function response(status: number, body?: unknown): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("ServiceOrder parts lifecycle API", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("explicitly moves an order to awaiting parts with credentials and idempotency", async () => {
    const result = { serviceOrderId: "123", status: "AWAITING_PARTS" };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      moveServiceOrderToAwaitingParts("123", credentials, idempotencyKey),
    ).resolves.toEqual(result);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/service-orders/123/awaiting-parts",
    );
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
  });

  it("explicitly resumes an order after parts are reserved", async () => {
    const result = { serviceOrderId: "123", status: "IN_PROGRESS" };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      resumeServiceOrderAfterParts("123", credentials, idempotencyKey),
    ).resolves.toEqual(result);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/service-orders/123/resume",
    );
    expect(init?.method).toBe("POST");
    expect(init?.headers).toMatchObject({
      Authorization: "Bearer shop-token",
      "Idempotency-Key": idempotencyKey,
    });
  });

  it("rejects missing identifiers and idempotency keys before requesting a token", async () => {
    await expect(
      moveServiceOrderToAwaitingParts(" ", credentials, idempotencyKey),
    ).rejects.toThrow("ServiceOrder identifier");
    await expect(
      resumeServiceOrderAfterParts("123", credentials, " "),
    ).rejects.toThrow("idempotency key");
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("does not call the API without a Shop token", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(
      moveServiceOrderToAwaitingParts("123", credentials, idempotencyKey),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("exposes structured lifecycle errors", async () => {
    fetchMock.mockResolvedValue(
      response(409, {
        code: "service_order_parts_not_fully_reserved",
        message: "Blocking part requirements remain uncovered.",
      }),
    );

    await expect(
      resumeServiceOrderAfterParts("123", credentials, idempotencyKey),
    ).rejects.toMatchObject({
      name: "ServiceOrderPartsLifecycleApiError",
      status: 409,
      code: "service_order_parts_not_fully_reserved",
    } satisfies Partial<ServiceOrderPartsLifecycleApiError>);
  });
});
