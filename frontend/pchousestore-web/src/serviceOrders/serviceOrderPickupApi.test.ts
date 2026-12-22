import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  getServiceOrderPickupPreview,
  pickUpServiceOrder,
  ServiceOrderPickupApiError,
} from "./serviceOrderPickupApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const getShopAccessTokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();
const key = "d15abda7-3f37-4b3a-8d9a-08d0b22a2d54";
const credentials = { employeeCode: "EMP001", password: "secret" };

function response(status: number, body?: unknown): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("ServiceOrder Pickup API", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("loads the Shop-scoped Pickup preview", async () => {
    const preview = {
      serviceOrderId: "123",
      displayNumber: 42,
      status: "NOT_FIXED",
      technicalOutcome: "NOT_FIXED",
      customerName: "Customer One",
      deviceBrand: "Dell",
      deviceModel: "Latitude",
      deviceSerialNumber: "SN-01",
      balanceDue: 75,
      activeReservations: [
        {
          reservationLineId: "91",
          productName: "SSD",
          remainingActiveReservedQuantity: 2,
        },
      ],
    };
    fetchMock.mockResolvedValue(response(200, preview));

    await expect(getServiceOrderPickupPreview("123")).resolves.toEqual(preview);
    expect(String(fetchMock.mock.calls[0]?.[0])).toBe(
      "https://api.test/api/v1/service-orders/123/pickup-preview",
    );
    expect(fetchMock.mock.calls[0]?.[1]).toMatchObject({
      method: "GET",
      headers: {
        Authorization: "Bearer shop-token",
        Accept: "application/json",
      },
    });
  });

  it("submits explicit NOT_FIXED part usage and fresh employee credentials", async () => {
    const result = {
      serviceOrderId: "123",
      displayNumber: 42,
      previousStatus: "NOT_FIXED",
      status: "PICKED",
      technicalOutcome: "NOT_FIXED",
      pickedAtUtc: "2026-12-21T10:00:00Z",
      employeeName: "Employee One",
      parts: [
        {
          reservationLineId: 91,
          previouslyActiveQuantity: 2,
          usedQuantity: 1,
          releasedQuantity: 1,
        },
      ],
    };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      pickUpServiceOrder(
        "123",
        [{ reservationLineId: "91", usedQuantity: 1 }],
        credentials,
        key,
      ),
    ).resolves.toEqual(result);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/service-orders/123/pickup",
    );
    expect(init?.method).toBe("POST");
    expect(init?.headers).toMatchObject({ "Idempotency-Key": key });
    expect(JSON.parse(String(init?.body))).toEqual({
      partUsage: [{ reservationLineId: "91", usedQuantity: 1 }],
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("rejects invalid identifiers before requesting a token", async () => {
    await expect(getServiceOrderPickupPreview(" ")).rejects.toThrow(
      "ServiceOrder identifier",
    );
    await expect(
      pickUpServiceOrder("123", [], credentials, " "),
    ).rejects.toThrow("idempotency key");
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("surfaces structured API errors", async () => {
    fetchMock.mockResolvedValue(
      response(409, {
        code: "service_order_status_conflict",
        message: "Pickup is only allowed after technical outcome.",
      }),
    );

    await expect(getServiceOrderPickupPreview("123")).rejects.toMatchObject({
      name: "ServiceOrderPickupApiError",
      status: 409,
      code: "service_order_status_conflict",
    } satisfies Partial<ServiceOrderPickupApiError>);
  });
});
