import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type ServiceOrderStartWorkResponse = {
  id: string;
  displayNumber: number;
  previousStatus: "CREATED";
  status: "IN_PROGRESS";
  technicalOutcome: string | null;
  updatedAt: string;
  updatedBy: { id: string; name: string };
  event: { id: string; eventType: "SERVICE_ORDER_STARTED"; occurredAt: string };
  note: { id: string; text: string; createdAt: string };
};

export class ServiceOrderStartWorkApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderStartWorkApiError";
  }
}

export async function startServiceOrderWork(
  serviceOrderId: string,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderStartWorkResponse> {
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
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/start-work`,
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

    throw new ServiceOrderStartWorkApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The ServiceOrder work could not be started (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderStartWorkResponse;
}
