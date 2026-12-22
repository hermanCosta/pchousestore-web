import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type ServiceOrderPickupReservationPreview = {
  reservationLineId: string;
  productName: string;
  remainingActiveReservedQuantity: number;
};

export type ServiceOrderPickupPreview = {
  serviceOrderId: string;
  displayNumber: number;
  status: "FIXED" | "NOT_FIXED";
  technicalOutcome: "FIXED" | "NOT_FIXED";
  customerName: string;
  deviceBrand: string;
  deviceModel: string;
  deviceSerialNumber: string;
  balanceDue: number;
  activeReservations: ServiceOrderPickupReservationPreview[];
};

export type ServiceOrderPickupResponse = {
  serviceOrderId: string;
  displayNumber: number;
  previousStatus: "FIXED" | "NOT_FIXED";
  status: "PICKED";
  technicalOutcome: "FIXED" | "NOT_FIXED";
  pickedAtUtc: string;
  employeeName: string;
  parts: {
    reservationLineId: number;
    previouslyActiveQuantity: number;
    usedQuantity: number;
    releasedQuantity: number;
  }[];
};

export class ServiceOrderPickupApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderPickupApiError";
  }
}

async function getToken(): Promise<string> {
  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }
  return token;
}

async function throwApiError(response: Response): Promise<never> {
  let payload: { code?: unknown; message?: unknown } | null = null;
  try {
    payload = (await response.json()) as {
      code?: unknown;
      message?: unknown;
    };
  } catch {
    // Infrastructure errors may not include a JSON response.
  }
  throw new ServiceOrderPickupApiError(
    typeof payload?.message === "string"
      ? payload.message
      : `The ServiceOrder Pickup request failed (HTTP ${response.status}).`,
    response.status,
    typeof payload?.code === "string" ? payload.code : null,
  );
}

export async function getServiceOrderPickupPreview(
  serviceOrderId: string,
): Promise<ServiceOrderPickupPreview> {
  if (!serviceOrderId.trim()) {
    throw new TypeError("A ServiceOrder identifier is required.");
  }
  const token = await getToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/pickup-preview`,
    {
      method: "GET",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
      },
    },
  );
  if (!response.ok) return throwApiError(response);
  return (await response.json()) as ServiceOrderPickupPreview;
}

export async function pickUpServiceOrder(
  serviceOrderId: string,
  partUsage: { reservationLineId: string; usedQuantity: number }[],
  credentials: { employeeCode: string; password: string },
  idempotencyKey: string,
): Promise<ServiceOrderPickupResponse> {
  if (!serviceOrderId.trim()) {
    throw new TypeError("A ServiceOrder identifier is required.");
  }
  if (!idempotencyKey.trim()) {
    throw new TypeError("An idempotency key is required.");
  }
  const token = await getToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/pickup`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        partUsage,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );
  if (!response.ok) return throwApiError(response);
  return (await response.json()) as ServiceOrderPickupResponse;
}
