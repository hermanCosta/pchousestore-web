import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type ServiceOrderPartRequirementResponse = {
  requirementId: string;
  status: string;
  requiredQuantity: number;
  coveredQuantity: number;
  uncoveredQuantity: number;
  reservedQuantity?: number | null;
  releasedQuantity?: number | null;
};

export class ServiceOrderPartRequirementApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderPartRequirementApiError";
  }
}

/**
 * Records Product-part demand for an existing Product line.
 * Creating a requirement never reserves stock.
 */
export async function createServiceOrderPartRequirement(
  serviceOrderId: string,
  serviceOrderItemId: string,
  requiredQuantity: number,
  blocksWork: boolean,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPartRequirementResponse> {
  if (!serviceOrderId.trim() || !serviceOrderItemId.trim()) {
    throw new TypeError("A ServiceOrder and Product line are required.");
  }
  if (
    !Number.isSafeInteger(requiredQuantity) ||
    requiredQuantity <= 0 ||
    requiredQuantity > 2147483647
  ) {
    throw new TypeError(
      "The required quantity must be a positive whole number.",
    );
  }
  if (!idempotencyKey.trim()) {
    throw new TypeError("An idempotency key is required.");
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/part-requirements`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        serviceOrderItemId,
        requiredQuantity,
        blocksWork,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );

  if (!response.ok) {
    let payload: { code?: unknown; message?: unknown } | null = null;
    try {
      payload = (await response.json()) as {
        code?: unknown;
        message?: unknown;
      };
    } catch {
      // Infrastructure errors may not include a JSON response.
    }

    throw new ServiceOrderPartRequirementApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The part requirement could not be recorded (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderPartRequirementResponse;
}

/**
 * Updates the required quantity and work-blocking behaviour of a Product-part requirement.
 * Quantity changes never reserve or release stock.
 */
export async function updateServiceOrderPartRequirement(
  serviceOrderId: string,
  requirementId: string,
  requiredQuantity: number,
  blocksWork: boolean,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPartRequirementResponse> {
  if (!serviceOrderId.trim() || !requirementId.trim()) {
    throw new TypeError("A ServiceOrder and part requirement are required.");
  }
  if (
    !Number.isSafeInteger(requiredQuantity) ||
    requiredQuantity <= 0 ||
    requiredQuantity > 2147483647
  ) {
    throw new TypeError("Required quantity must be a positive whole number.");
  }
  if (!idempotencyKey.trim()) {
    throw new TypeError("An idempotency key is required.");
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/part-requirements/${encodeURIComponent(requirementId)}`,
    {
      method: "PUT",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        requiredQuantity,
        blocksWork,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );

  if (!response.ok) {
    let payload: { code?: unknown; message?: unknown } | null = null;
    try {
      payload = (await response.json()) as {
        code?: unknown;
        message?: unknown;
      };
    } catch {
      // Infrastructure errors may not include JSON.
    }

    throw new ServiceOrderPartRequirementApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The part requirement could not be updated (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderPartRequirementResponse;
}

/**
 * Explicitly reserves available stock for an existing Product-part requirement.
 * The response reports the actual allocation, which may be partial.
 */
export async function reserveServiceOrderPartRequirement(
  serviceOrderId: string,
  requirementId: string,
  requestedQuantity: number,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPartRequirementResponse> {
  if (!serviceOrderId.trim() || !requirementId.trim()) {
    throw new TypeError("A ServiceOrder and part requirement are required.");
  }
  if (
    !Number.isSafeInteger(requestedQuantity) ||
    requestedQuantity <= 0 ||
    requestedQuantity > 2147483647
  ) {
    throw new TypeError("Requested quantity must be a positive whole number.");
  }
  if (!idempotencyKey.trim()) {
    throw new TypeError("An idempotency key is required.");
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/part-requirements/${encodeURIComponent(requirementId)}/reservations`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        requestedQuantity,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );

  if (!response.ok) {
    let payload: { code?: unknown; message?: unknown } | null = null;
    try {
      payload = (await response.json()) as {
        code?: unknown;
        message?: unknown;
      };
    } catch {
      // Infrastructure errors may not include JSON.
    }

    throw new ServiceOrderPartRequirementApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The stock reservation could not be created (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderPartRequirementResponse;
}

/**
 * Explicitly releases active reserved units for a Product-part requirement.
 * Releasing a reservation does not change physical on-hand stock.
 */
export async function releaseServiceOrderPartReservation(
  serviceOrderId: string,
  requirementId: string,
  quantity: number,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPartRequirementResponse> {
  if (!serviceOrderId.trim() || !requirementId.trim()) {
    throw new TypeError("A ServiceOrder and part requirement are required.");
  }
  if (
    !Number.isSafeInteger(quantity) ||
    quantity <= 0 ||
    quantity > 2147483647
  ) {
    throw new TypeError("Release quantity must be a positive whole number.");
  }
  if (!idempotencyKey.trim()) {
    throw new TypeError("An idempotency key is required.");
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/part-requirements/${encodeURIComponent(requirementId)}/reservation-releases`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        quantity,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );

  if (!response.ok) {
    let payload: { code?: unknown; message?: unknown } | null = null;
    try {
      payload = (await response.json()) as {
        code?: unknown;
        message?: unknown;
      };
    } catch {
      // Infrastructure errors may not include JSON.
    }

    throw new ServiceOrderPartRequirementApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The reservation could not be released (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderPartRequirementResponse;
}
