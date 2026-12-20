import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  addServiceOrderHistoryNote,
  ServiceOrderHistoryNoteApiError,
} from "./serviceOrderHistoryNoteApi";

vi.mock("../auth/oidc", () => ({
  apiBaseUrl: "https://api.test",
  getShopAccessToken: vi.fn(),
}));

const getShopAccessTokenMock = vi.mocked(getShopAccessToken);
const fetchMock = vi.fn<typeof fetch>();

function response(status: number, body?: unknown): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: vi.fn().mockResolvedValue(body),
  } as unknown as Response;
}

describe("addServiceOrderHistoryNote", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("posts a trimmed note with fresh employee credentials and Shop authentication", async () => {
    fetchMock.mockResolvedValue(response(204));

    await expect(
      addServiceOrderHistoryNote(
        "order/123",
        "  Customer requested a call before collection.  ",
        { employeeCode: "EMP001", password: "secret" },
      ),
    ).resolves.toBeUndefined();

    expect(fetchMock).toHaveBeenCalledOnce();
    const [requestUrl, requestInit] = fetchMock.mock.calls[0]!;
    expect(String(requestUrl)).toBe(
      "https://api.test/api/v1/service-orders/order%2F123/notes",
    );
    expect(requestInit?.method).toBe("POST");
    expect(requestInit?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
    });
    expect(JSON.parse(String(requestInit?.body))).toEqual({
      employeeCode: "EMP001",
      employeePassword: "secret",
      description: "Customer requested a call before collection.",
    });
  });

  it("does not call the API when the Shop token is unavailable", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(
      addServiceOrderHistoryNote("123", "A note", {
        employeeCode: "EMP001",
        password: "secret",
      }),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("rejects blank or overlong notes before requesting a token", async () => {
    await expect(
      addServiceOrderHistoryNote("123", "   ", {
        employeeCode: "EMP001",
        password: "secret",
      }),
    ).rejects.toThrow("between 1 and 1,000 characters");
    await expect(
      addServiceOrderHistoryNote("123", "x".repeat(1001), {
        employeeCode: "EMP001",
        password: "secret",
      }),
    ).rejects.toThrow("between 1 and 1,000 characters");
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("exposes structured API errors", async () => {
    fetchMock.mockResolvedValue(
      response(422, {
        code: "validation_failed",
        message: "The note is invalid.",
      }),
    );

    await expect(
      addServiceOrderHistoryNote("123", "A note", {
        employeeCode: "EMP001",
        password: "secret",
      }),
    ).rejects.toMatchObject({
      name: "ServiceOrderHistoryNoteApiError",
      status: 422,
      code: "validation_failed",
      message: "The note is invalid.",
    } satisfies Partial<ServiceOrderHistoryNoteApiError>);
  });

  it("rejects an empty ServiceOrder identifier before requesting a token", async () => {
    await expect(
      addServiceOrderHistoryNote(" ", "A note", {
        employeeCode: "EMP001",
        password: "secret",
      }),
    ).rejects.toThrow("A ServiceOrder identifier is required.");
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
  });
});
