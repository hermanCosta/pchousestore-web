import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  markServiceOrderFixed,
  ServiceOrderMarkFixedApiError,
} from "./serviceOrderMarkFixedApi";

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

describe("ServiceOrder Mark Fixed API", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("marks an order fixed with employee credentials and idempotency", async () => {
    const result = {
      id: "123",
      status: "FIXED",
      technicalOutcome: "FIXED",
      markedFixedAtUtc: "2026-12-21T10:00:00Z",
      employeeName: "Employee One",
    };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      markServiceOrderFixed("123", credentials, idempotencyKey),
    ).resolves.toEqual(result);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/service-orders/123/mark-fixed",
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

  it("rejects missing identifiers and idempotency keys before requesting a token", async () => {
    await expect(
      markServiceOrderFixed(" ", credentials, idempotencyKey),
    ).rejects.toThrow("ServiceOrder identifier");
    await expect(
      markServiceOrderFixed("123", credentials, " "),
    ).rejects.toThrow("idempotency key");
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("does not call the API without a Shop token", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(
      markServiceOrderFixed("123", credentials, idempotencyKey),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("exposes structured API errors", async () => {
    fetchMock.mockResolvedValue(
      response(409, {
        code: "blocking_parts_not_reserved",
        message: "Every blocking part requirement must be fully reserved.",
      }),
    );

    await expect(
      markServiceOrderFixed("123", credentials, idempotencyKey),
    ).rejects.toMatchObject({
      name: "ServiceOrderMarkFixedApiError",
      status: 409,
      code: "blocking_parts_not_reserved",
    } satisfies Partial<ServiceOrderMarkFixedApiError>);
  });
});
