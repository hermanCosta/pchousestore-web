import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  createManualPartsToBuyEntry,
  getCatalogProductOptions,
  getPartsToBuy,
  PartsToBuyApiError,
  removeManualPartsToBuyEntry,
  updateManualPartsToBuyEntry,
} from "./partsToBuyApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const tokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();
const credentials = { employeeCode: "employee-1", password: "secret" };
const writePayload = {
  productCatalogItemId: null,
  description: "USB-C adapter",
  quantity: 2,
  referenceUrls: ["https://parts.example/usb-c"],
};

function jsonResponse(body: unknown, status = 200): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("Parts to Buy API", () => {
  beforeEach(() => {
    tokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("loads calculated demand and independent manual entries within the Shop session", async () => {
    const response = {
      serviceOrderDemand: [],
      manualEntries: [],
    };
    fetchMock.mockResolvedValue(jsonResponse(response));

    await expect(getPartsToBuy(" memory ")).resolves.toEqual(response);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/parts-to-buy?search=memory",
    );
    expect(init?.method).toBe("GET");
    expect(init?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
    });
    expect(init?.signal).toBeUndefined();
  });

  it("does not send a request when the Shop token is unavailable", async () => {
    tokenMock.mockResolvedValue(null);
    await expect(getPartsToBuy()).rejects.toThrow(
      "Your Shop session has expired. Sign in again.",
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("loads only active catalogue Products for manual entry selection", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse({
        items: [
          {
            id: "1",
            kind: "PRODUCT",
            name: "Memory",
            sku: "SKU-12345678",
            isActive: true,
            referenceUrls: ["https://parts.example/memory"],
          },
          {
            id: "2",
            kind: "SERVICE",
            name: "Repair",
            sku: null,
            isActive: true,
            referenceUrls: [],
          },
          {
            id: "3",
            kind: "PRODUCT",
            name: "Inactive",
            sku: null,
            isActive: false,
            referenceUrls: [],
          },
        ],
      }),
    );

    await expect(getCatalogProductOptions("mem")).resolves.toEqual([
      expect.objectContaining({ id: "1", name: "Memory" }),
    ]);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe("https://api.test/api/v1/catalog-items/queries");
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      search: "mem",
      includeInactive: false,
      page: 1,
      pageSize: 100,
    });
  });

  it("creates a manual entry with the employee challenge and no client-supplied Shop scope", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ id: "17" }, 201));

    await createManualPartsToBuyEntry(writePayload, credentials);

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/parts-to-buy/manual-entries",
    );
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      ...writePayload,
      employeeCode: "employee-1",
      employeePassword: "secret",
    });
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("companyId");
    expect(JSON.parse(String(init?.body))).not.toHaveProperty("shopId");
  });

  it("updates an existing manual entry using its identifier", async () => {
    fetchMock.mockResolvedValue(jsonResponse({ id: "17" }));

    await updateManualPartsToBuyEntry("17", writePayload, credentials);

    expect(String(fetchMock.mock.calls[0]![0])).toBe(
      "https://api.test/api/v1/parts-to-buy/manual-entries/17",
    );
    expect(fetchMock.mock.calls[0]![1]?.method).toBe("PUT");
  });

  it("permanently removes a manual entry through the protected removal endpoint", async () => {
    fetchMock.mockResolvedValue({
      ok: true,
      status: 204,
    } as Response);

    await expect(
      removeManualPartsToBuyEntry("17", credentials),
    ).resolves.toBeUndefined();

    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toBe(
      "https://api.test/api/v1/parts-to-buy/manual-entries/17/removals",
    );
    expect(init?.method).toBe("POST");
    expect(JSON.parse(String(init?.body))).toEqual({
      employeeCode: "employee-1",
      employeePassword: "secret",
    });
  });

  it("preserves structured API failures", async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        { code: "invalid_employee_credentials", message: "Challenge failed." },
        401,
      ),
    );

    await expect(
      createManualPartsToBuyEntry(writePayload, credentials),
    ).rejects.toMatchObject({
      name: "PartsToBuyApiError",
      status: 401,
      code: "invalid_employee_credentials",
      message: "Challenge failed.",
    } satisfies Partial<PartsToBuyApiError>);
  });
});
