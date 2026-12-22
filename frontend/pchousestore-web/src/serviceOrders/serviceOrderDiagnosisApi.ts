import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type ServiceOrderDiagnosisResponse = {
  id: string;
  serviceOrderId: string;
  eventType: "SERVICE_ORDER_DIAGNOSIS_RECORDED";
  description: string;
  createdAt: string;
  createdBy: {
    id: string;
    name: string;
  };
  note: {
    id: string;
    text: string;
    createdAt: string;
  };
};

export class ServiceOrderDiagnosisApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderDiagnosisApiError";
  }
}

/**
 * Appends one immutable diagnosis observation to an IN_PROGRESS ServiceOrder.
 * The caller retains the idempotency key when retrying the same submission.
 */
export async function recordServiceOrderDiagnosis(
  serviceOrderId: string,
  description: string,
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderDiagnosisResponse> {
  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/diagnosis`,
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
        description,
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

    throw new ServiceOrderDiagnosisApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The diagnosis could not be recorded (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderDiagnosisResponse;
}
