import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  getServiceOrderHistoryPage,
  ServiceOrderHistoryApiError,
} from "./serviceOrderHistoryApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const getShopAccessTokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();

const page = {
  items: [
    {
      id: 123,
      entryType: "MANUAL_NOTE",
      description: "Part ordered.",
      employeeName: "Alex Employee",
      shopName: "Dublin Central",
      createdAtUtc: "2026-12-10T14:30:00Z",
      isContextOnly: false,
      corrections: [
        {
          id: 124,
          entryType: "CORRECTION",
          description: "Clarification.",
          employeeName: "Alex Employee",
          shopName: "Dublin Central",
          createdAtUtc: "2026-12-10T14:35:00Z",
          isContextOnly: false,
          corrections: [],
        },
      ],
    },
  ],
  nextCursor: "opaque-next-cursor",
};

function jsonResponse(body: unknown, status = 200): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("getServiceOrderHistoryPage", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("requests the authenticated page and preserves repeated filters and correction hierarchy", async () => {
    fetchMock.mockResolvedValue(jsonResponse(page));

    const result = await getServiceOrderHistoryPage("123", {
      filters: {
        entryTypes: ["MANUAL_NOTE", "TRANSFER_RECEIVED"],
        employeeId: "42",
        shopId: "10",
        fromDate: "2026-12-01",
        toDate: "2026-12-10",
      },
      historyCursor: " cursor value/+ ",
    });

    expect(result).toEqual(page);
    expect(result.items[0]?.corrections).toHaveLength(1);
    expect(fetchMock).toHaveBeenCalledOnce();

    const [requestUrl, requestInit] = fetchMock.mock.calls[0]!;
    const url = new URL(String(requestUrl));
    expect(url.pathname).toBe("/api/v1/service-orders/123/history");
    expect(url.searchParams.getAll("entryType")).toEqual([
      "MANUAL_NOTE",
      "TRANSFER_RECEIVED",
    ]);
    expect(url.searchParams.get("employeeId")).toBe("42");
    expect(url.searchParams.get("shopId")).toBe("10");
    expect(url.searchParams.get("fromDate")).toBe("2026-12-01");
    expect(url.searchParams.get("toDate")).toBe("2026-12-10");
    expect(url.searchParams.get("historyCursor")).toBe(" cursor value/+ ");
    expect(requestInit?.method).toBe("GET");
    expect(requestInit?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
  });

  it("omits empty filters and does not send client-authoritative Shop or Company scope", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ items: [], nextCursor: null }));

    await getServiceOrderHistoryPage("order/123", {
      filters: {
        entryTypes: ["", "  "],
        employeeId: " ",
        shopId: null,
        fromDate: null,
        toDate: undefined,
      },
    });

    const [requestUrl] = fetchMock.mock.calls[0]!;
    const url = new URL(String(requestUrl));
    expect(url.pathname).toBe("/api/v1/service-orders/order%2F123/history");
    expect(url.search).toBe("");
    expect(url.searchParams.has("companyId")).toBe(false);
    expect(url.searchParams.has("shopId")).toBe(false);
  });

  it("does not call the API when the Shop token is unavailable", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(getServiceOrderHistoryPage("123")).rejects.toThrow(
      "Your Shop session has expired. Sign in again.",
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("exposes structured API validation errors", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          code: "invalid_cursor",
          message:
            "The historyCursor is invalid or incompatible with these filters.",
          errors: [
            {
              field: "historyCursor",
              code: "invalid_cursor",
              message:
                "The cursor is invalid or incompatible with these filters.",
            },
          ],
        },
        400,
      ),
    );

    await expect(getServiceOrderHistoryPage("123")).rejects.toMatchObject({
      name: "ServiceOrderHistoryApiError",
      status: 400,
      code: "invalid_cursor",
      errors: [
        {
          field: "historyCursor",
          code: "invalid_cursor",
          message: "The cursor is invalid or incompatible with these filters.",
        },
      ],
    } satisfies Partial<ServiceOrderHistoryApiError>);
  });

  it("passes AbortSignal to fetch so superseded queries can be cancelled", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ items: [], nextCursor: null }));
    const controller = new AbortController();

    await getServiceOrderHistoryPage("123", { signal: controller.signal });

    expect(fetchMock.mock.calls[0]?.[1]?.signal).toBe(controller.signal);
  });

  it("rejects a missing ServiceOrder identifier before requesting a token", async () => {
    await expect(getServiceOrderHistoryPage("  ")).rejects.toThrow(
      "A ServiceOrder identifier is required.",
    );
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
