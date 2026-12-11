import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  getServiceOrdersPage,
  ServiceOrderListApiError,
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

  it(
    "sends filters, sorting and pagination with the authenticated Shop token",
    async () => {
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
      expect(url.searchParams.get("createdTo")).toBe(
        "2026-12-11T00:00:00.000Z",
      );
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
    },
  );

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
