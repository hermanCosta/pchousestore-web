import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  getRefurbishedUnitDetails,
  getRefurbishedUnitImage,
} from "./refurbishedUnitApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(async () => "shop-access-token"),
}));

describe("refurbishedUnitApi details and image retrieval", () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  it("requests details with the Shop token and preserves the complete camelCase response contract", async () => {
    const payload = {
      id: "42",
      assetCode: "REF-000042",
      acquisitionDate: "2026-12-01",
      acquisitionCost: 125.5,
      salePrice: 240,
      attributes: [
        {
          definitionId: 3,
          code: "RAM",
          name: "RAM",
          dataType: "TEXT",
          unitOfMeasure: null,
          textValue: "16",
          numberValue: null,
          booleanValue: null,
          dateValue: null,
          optionValue: null,
        },
      ],
      acquisitionCostHistory: [
        {
          id: 11,
          previousAmount: null,
          newAmount: 125.5,
          recordedAtUtc: "2026-12-01T10:00:00Z",
          employeeId: 7,
          reason: "Initial cost",
        },
      ],
      salePriceHistory: [
        {
          id: 12,
          previousAmount: null,
          newAmount: 240,
          recordedAtUtc: "2026-12-01T10:00:00Z",
          employeeId: 7,
          reason: "Initial price",
        },
      ],
      inspections: [
        {
          id: 13,
          shopId: 2,
          employeeId: 7,
          employeeName: "Alex Employee",
          shopName: "Dublin Central",
          gradeCode: "B",
          functionalTestStatus: "PASSED",
          checklistVersion: "v2",
          requiredItemConfigurationSnapshotJson: "[]",
          checklistResultsJson: "[]",
          knownCosmeticDefects: "",
          missingAccessoriesJson: "[]",
          inspectedAtUtc: "2026-12-02T10:00:00Z",
          notes: null,
        },
      ],
      images: [
        {
          id: 14,
          contentType: "image/webp",
          lengthBytes: 4096,
          displayOrder: 0,
          addedAtUtc: "2026-12-02T11:00:00Z",
        },
      ],
    };
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify(payload), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );

    const details = await getRefurbishedUnitDetails("42");

    expect(fetchMock).toHaveBeenCalledWith(
      "https://api.test/api/v1/refurbished-units/42",
      {
        headers: {
          Accept: "application/json",
          Authorization: "Bearer shop-access-token",
        },
        signal: undefined,
      },
    );
    expect(details.id).toBe("42");
    expect(details.acquisitionDate).toBe("2026-12-01");
    expect(details.attributes[0].numberValue).toBeNull();
    expect(details.acquisitionCostHistory[0].previousAmount).toBeNull();
    expect(details.inspections[0].employeeName).toBe("Alex Employee");
    expect(details.inspections[0].shopName).toBe("Dublin Central");
    expect(details.images[0].contentType).toBe("image/webp");
  });

  it.each([
    ["processed", false, "?representation=processed"],
    ["original", true, "?representation=original"],
  ])(
    "requests the %s image representation with fresh employee credentials",
    async (_label, original, query) => {
      const imageBytes = new Uint8Array([
        105, 109, 97, 103, 101, 45, 98, 121, 116, 101, 115,
      ]);
      fetchMock.mockResolvedValueOnce(
        new Response(imageBytes, {
          status: 200,
          headers: { "Content-Type": "image/webp" },
        }),
      );

      const result = await getRefurbishedUnitImage("42", 14, original, {
        employeeCode: "EMP007",
        password: "fresh-password",
      });

      expect(fetchMock).toHaveBeenCalledWith(
        `https://api.test/api/v1/refurbished-units/42/images/14${query}`,
        {
          headers: {
            Accept: "image/jpeg, image/png, image/webp",
            Authorization: "Bearer shop-access-token",
            "X-Employee-Code": "EMP007",
            "X-Employee-Password": "fresh-password",
          },
        },
      );
      expect(result.type).toBe("image/webp");
      expect(result.size).toBe(imageBytes.byteLength);
    },
  );

  it("surfaces the API problem code when details are not found", async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          title: "refurbished_unit_not_found",
          detail: "The RefurbishedUnit was not found in the active Company.",
          code: "refurbished_unit_not_found",
        }),
        {
          status: 404,
          headers: { "Content-Type": "application/problem+json" },
        },
      ),
    );

    await expect(getRefurbishedUnitDetails("999")).rejects.toMatchObject({
      name: "RefurbishedUnitApiError",
      status: 404,
      code: "refurbished_unit_not_found",
    });
  });
});
