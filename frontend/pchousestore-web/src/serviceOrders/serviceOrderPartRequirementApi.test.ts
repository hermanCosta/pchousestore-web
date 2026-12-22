import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { getShopAccessToken } from "../auth/oidc";
import {
  createServiceOrderPartRequirement,
  updateServiceOrderPartRequirement,
  reserveServiceOrderPartRequirement,
  releaseServiceOrderPartReservation,
  ServiceOrderPartRequirementApiError,
} from "./serviceOrderPartRequirementApi";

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

describe("createServiceOrderPartRequirement", () => {
  beforeEach(() => {
    getShopAccessTokenMock.mockReset().mockResolvedValue("shop-token");
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("posts Product demand with employee credentials and an idempotency key", async () => {
    const result = {
      requirementId: "77",
      status: "OPEN",
      requiredQuantity: 3,
      coveredQuantity: 0,
      uncoveredQuantity: 3,
    };
    fetchMock.mockResolvedValue(response(201, result));

    await expect(
      createServiceOrderPartRequirement(
        "123",
        "456",
        3,
        true,
        { employeeCode: "EMP001", password: "secret" },
        "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
      ),
    ).resolves.toEqual(result);

    expect(fetchMock).toHaveBeenCalledOnce();
    const [requestUrl, requestInit] = fetchMock.mock.calls[0]!;
    expect(String(requestUrl)).toBe(
      "https://api.test/api/v1/service-orders/123/part-requirements",
    );
    expect(requestInit?.method).toBe("POST");
    expect(requestInit?.headers).toEqual({
      Accept: "application/json",
      Authorization: "Bearer shop-token",
      "Content-Type": "application/json",
      "Idempotency-Key": "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
    });
    expect(JSON.parse(String(requestInit?.body))).toEqual({
      serviceOrderItemId: "456",
      requiredQuantity: 3,
      blocksWork: true,
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("updates a requirement with explicit quantity and blocks-work values", async () => {
    const result = {
      requirementId: "77",
      status: "PARTIALLY_RESERVED",
      requiredQuantity: 4,
      coveredQuantity: 2,
      uncoveredQuantity: 2,
    };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      updateServiceOrderPartRequirement(
        "123",
        "77",
        4,
        false,
        { employeeCode: "EMP001", password: "secret" },
        "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
      ),
    ).resolves.toEqual(result);

    const [requestUrl, requestInit] = fetchMock.mock.calls[0]!;
    expect(String(requestUrl)).toBe(
      "https://api.test/api/v1/service-orders/123/part-requirements/77",
    );
    expect(requestInit?.method).toBe("PUT");
    expect(requestInit?.headers).toMatchObject({
      Authorization: "Bearer shop-token",
      "Idempotency-Key": "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
    });
    expect(JSON.parse(String(requestInit?.body))).toEqual({
      requiredQuantity: 4,
      blocksWork: false,
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("posts an explicit reservation and returns the actual partial allocation", async () => {
    const result = {
      requirementId: "77",
      status: "PARTIALLY_RESERVED",
      requiredQuantity: 3,
      coveredQuantity: 2,
      uncoveredQuantity: 1,
      reservedQuantity: 2,
    };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      reserveServiceOrderPartRequirement(
        "123",
        "77",
        3,
        { employeeCode: "EMP001", password: "secret" },
        "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
      ),
    ).resolves.toEqual(result);

    const [requestUrl, requestInit] = fetchMock.mock.calls[0]!;
    expect(String(requestUrl)).toBe(
      "https://api.test/api/v1/service-orders/123/part-requirements/77/reservations",
    );
    expect(requestInit?.method).toBe("POST");
    expect(requestInit?.headers).toMatchObject({
      Authorization: "Bearer shop-token",
      "Idempotency-Key": "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
    });
    expect(JSON.parse(String(requestInit?.body))).toEqual({
      requestedQuantity: 3,
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("posts an explicit reservation release and returns the updated uncovered quantity", async () => {
    const result = {
      requirementId: "77",
      status: "OPEN",
      requiredQuantity: 3,
      coveredQuantity: 0,
      uncoveredQuantity: 3,
      releasedQuantity: 2,
    };
    fetchMock.mockResolvedValue(response(200, result));

    await expect(
      releaseServiceOrderPartReservation(
        "123",
        "77",
        2,
        { employeeCode: "EMP001", password: "secret" },
        "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
      ),
    ).resolves.toEqual(result);

    const [requestUrl, requestInit] = fetchMock.mock.calls[0]!;
    expect(String(requestUrl)).toBe(
      "https://api.test/api/v1/service-orders/123/part-requirements/77/reservation-releases",
    );
    expect(requestInit?.method).toBe("POST");
    expect(requestInit?.headers).toMatchObject({
      Authorization: "Bearer shop-token",
      "Idempotency-Key": "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
    });
    expect(JSON.parse(String(requestInit?.body))).toEqual({
      quantity: 2,
      employeeCode: "EMP001",
      employeePassword: "secret",
    });
  });

  it("rejects invalid quantities and missing identifiers before requesting a token", async () => {
    const credentials = { employeeCode: "EMP001", password: "secret" };
    const key = "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452";

    await expect(
      createServiceOrderPartRequirement(
        "123",
        "456",
        0,
        true,
        credentials,
        key,
      ),
    ).rejects.toThrow("positive whole number");
    await expect(
      createServiceOrderPartRequirement(
        "123",
        "456",
        1.5,
        true,
        credentials,
        key,
      ),
    ).rejects.toThrow("positive whole number");
    await expect(
      createServiceOrderPartRequirement(
        "123",
        "456",
        2147483648,
        true,
        credentials,
        key,
      ),
    ).rejects.toThrow("positive whole number");
    await expect(
      createServiceOrderPartRequirement(" ", "456", 1, true, credentials, key),
    ).rejects.toThrow("ServiceOrder and Product line");
    await expect(
      createServiceOrderPartRequirement(
        "123",
        "456",
        1,
        true,
        credentials,
        " ",
      ),
    ).rejects.toThrow("idempotency key");
    expect(getShopAccessTokenMock).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("does not call the API when the Shop token is unavailable", async () => {
    getShopAccessTokenMock.mockResolvedValue(null);

    await expect(
      createServiceOrderPartRequirement(
        "123",
        "456",
        1,
        true,
        { employeeCode: "EMP001", password: "secret" },
        "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
      ),
    ).rejects.toThrow("Your Shop session has expired. Sign in again.");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("exposes structured API errors", async () => {
    fetchMock.mockResolvedValue(
      response(409, {
        code: "idempotency_key_reused",
        message: "The idempotency key was already used.",
      }),
    );

    await expect(
      createServiceOrderPartRequirement(
        "123",
        "456",
        1,
        true,
        { employeeCode: "EMP001", password: "secret" },
        "2e7bcf9c-f40d-4f9e-bdc7-fef2e8e4c452",
      ),
    ).rejects.toMatchObject({
      name: "ServiceOrderPartRequirementApiError",
      status: 409,
      code: "idempotency_key_reused",
    } satisfies Partial<ServiceOrderPartRequirementApiError>);
  });
});
