import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  closeDailyClosing,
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

const credentials = { employeeCode: "manager-1", password: "secret" };
const payload = { id: "51", businessDate: "2026-12-16" };

describe("cashClosingApi", () => {
  beforeEach(() => {
    getShopAccessToken.mockResolvedValue("shop-token");
    vi.spyOn(window.crypto, "randomUUID").mockReturnValue(
      "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
    );
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue({
        ok: true,
        status: 201,
        json: async () => payload,
      }),
    );
  });

  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it(
    "maps the credential password to employeePassword when opening the drawer",
    async () => {
      await openDailyClosing(100, credentials);

      expect(fetch).toHaveBeenCalledWith(
        "https://api.test/api/v1/cash/daily-closing/openings",
        expect.objectContaining({
          method: "POST",
          headers: expect.objectContaining({
            Authorization: "Bearer shop-token",
            "Idempotency-Key": "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
          }),
          body: JSON.stringify({
            openingFloat: 100,
            employeeCode: "manager-1",
            employeePassword: "secret",
          }),
        }),
      );
    },
  );

  it("uses the cash movement endpoint and employeePassword contract", async () => {
    await recordCashMovement("CASH_OUT", 10, "Petty cash", credentials);

    expect(fetch).toHaveBeenCalledWith(
      "https://api.test/api/v1/cash/daily-closing/movements",
      expect.objectContaining({
        body: JSON.stringify({
          movementType: "CASH_OUT",
          amount: 10,
          reason: "Petty cash",
          employeeCode: "manager-1",
          employeePassword: "secret",
        }),
      }),
    );
  });

  it("sends denomination counts and variance reason when closing", async () => {
    await closeDailyClosing(
      [{ denomination: 10, quantity: 2 }],
      "Short by two euro",
      credentials,
    );

    expect(fetch).toHaveBeenCalledWith(
      "https://api.test/api/v1/cash/daily-closing/close",
      expect.objectContaining({
        body: JSON.stringify({
          denominations: [{ denomination: 10, quantity: 2 }],
          varianceReason: "Short by two euro",
          employeeCode: "manager-1",
          employeePassword: "secret",
        }),
      }),
    );
  });

  it("encodes the closing identifier when appending a correction", async () => {
    await createDailyClosingCorrection("51/1", -2, "Documented variance", credentials);

    expect(fetch).toHaveBeenCalledWith(
      "https://api.test/api/v1/cash/daily-closing/51%2F1/corrections",
      expect.objectContaining({
        body: JSON.stringify({
          signedAmount: -2,
          reason: "Documented variance",
          employeeCode: "manager-1",
          employeePassword: "secret",
        }),
      }),
    );
  });

  it("returns null when no current daily closing exists", async () => {
    vi.mocked(fetch).mockResolvedValueOnce({
      ok: true,
      status: 204,
      json: async () => null,
    } as Response);

    await expect(getCurrentDailyClosing()).resolves.toBeNull();
  });
});
