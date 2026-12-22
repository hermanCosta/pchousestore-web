import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type ServiceOrderPartsLifecycleResponse = {
  id: string;
  displayNumber: number;
  previousStatus: string;
  status: string;
  updatedAt: string;
  employeeName: string;
  eventType: string;
  note: string;
};

export class ServiceOrderPartsLifecycleApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderPartsLifecycleApiError";
  }
}

async function changePartsLifecycle(
  serviceOrderId: string,
  action: "awaiting-parts" | "resume",
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPartsLifecycleResponse> {
  if (!serviceOrderId.trim()) {
    throw new TypeError("A ServiceOrder identifier is required.");
  }
  if (!idempotencyKey.trim()) {
    throw new TypeError("An idempotency key is required.");
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/${action}`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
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

    throw new ServiceOrderPartsLifecycleApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The ServiceOrder status could not be changed (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderPartsLifecycleResponse;
}

/** Explicitly moves a CREATED or IN_PROGRESS order to AWAITING_PARTS. */
export function moveServiceOrderToAwaitingParts(
  serviceOrderId: string,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPartsLifecycleResponse> {
  return changePartsLifecycle(
    serviceOrderId,
    "awaiting-parts",
    credentials,
    idempotencyKey,
  );
}

/** Explicitly resumes an AWAITING_PARTS order after all blocking parts are covered. */
export function resumeServiceOrderAfterParts(
  serviceOrderId: string,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPartsLifecycleResponse> {
  return changePartsLifecycle(
    serviceOrderId,
    "resume",
    credentials,
    idempotencyKey,
  );
}
