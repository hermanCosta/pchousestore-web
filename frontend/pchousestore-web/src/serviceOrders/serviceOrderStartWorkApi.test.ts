import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  startServiceOrderWork,
  ServiceOrderStartWorkApiError,
} from "./serviceOrderStartWorkApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const getShopAccessTokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();
const idempotencyKey = "d15abda7-3f37-4b3a-8d9a-08d0b22a2d54";
const credentials = { employeeCode: "EMP001", password: "secret" };

function response(status: number, body?: unknown): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("ServiceOrder Start Work API", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("starts work with fresh employee credentials and an idempotency key", async () => {
    const result = {
      id: "123",
      displayNumber: 42,
      previousStatus: "CREATED",
      status: "IN_PROGRESS",
      technicalOutcome: null,
      updatedAt: "2026-12-21T10:00:00Z",
      updatedBy: { id: "91", name: "Employee One" },
      event: {
        id: "501",
        eventType: "SERVICE_ORDER_STARTED",
        occurredAt: "2026-12-21T10:00:00Z",
      },
      note: {
        id: "502",
        text: "Work started by Employee One.",
        createdAt: "2026-12-21T10:00:00Z",
      },
    };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      startServiceOrderWork("123", credentials, idempotencyKey),
    ).resolves.toEqual(result);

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
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("rejects missing identifiers and idempotency keys before requesting a token", async () => {
    await expect(
      startServiceOrderWork(" ", credentials, idempotencyKey),
    ).rejects.toThrow("ServiceOrder identifier");
    await expect(
      startServiceOrderWork("123", credentials, " "),
    ).rejects.toThrow("idempotency key");
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("does not call the API without a Shop token", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(
      startServiceOrderWork("123", credentials, idempotencyKey),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("exposes structured API errors", async () => {
    fetchMock.mockResolvedValue(
      response(409, {
        code: "invalid_status_transition",
        message: "Only CREATED service orders can start work.",
      }),
    );

    await expect(
      startServiceOrderWork("123", credentials, idempotencyKey),
    ).rejects.toMatchObject({
      name: "ServiceOrderStartWorkApiError",
      status: 409,
      code: "invalid_status_transition",
    } satisfies Partial<ServiceOrderStartWorkApiError>);
  });
});
