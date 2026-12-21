import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";
import type { ManagerCredentials } from "../app/ManagerCredentialsDialog";
import { ServiceOrderCreationApiError } from "./serviceOrderCreationApi";

export type ServiceOrderEditInput = {
  deviceId?: string;
  newDevice?: { brand: string; model: string; serialNumber: string };
  faultIds: string[];
  lines: Array<{
    id?: string;
    catalogItemId: string;
    quantity: number;
    unitPrice: number;
    discount: number;
  }>;
  badSector: number | null;
  note: string | null;
};

export type ServiceOrderEdited = {
  id: string;
  displayNumber: number;
  status: string;
  updatedAtUtc: string;
  employeeName: string;
  totalAmount: number;
  balanceDue: number;
};

export async function updateServiceOrder(
  serviceOrderId: string,
  input: ServiceOrderEditInput,
  credentials: ManagerCredentials,
  idempotencyKey: string,
): Promise<ServiceOrderEdited> {
  if (!serviceOrderId.trim())
    throw new TypeError("A ServiceOrder identifier is required.");
  if (!idempotencyKey.trim())
    throw new TypeError("An Idempotency-Key is required.");
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");
  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}`,
    {
      method: "PUT",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        ...(input.deviceId
          ? { deviceId: input.deviceId }
          : { newDevice: input.newDevice }),
        faultIds: input.faultIds,
        lines: input.lines,
        badSector: input.badSector,
        note: input.note,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );
  if (!response.ok) {
    let payload: {
      code?: unknown;
      message?: unknown;
      detail?: unknown;
    } | null = null;
    try {
      payload = (await response.json()) as {
        code?: unknown;
        message?: unknown;
        detail?: unknown;
      };
    } catch {
      // Infrastructure errors may not include a JSON body.
    }
    throw new ServiceOrderCreationApiError(
      typeof payload?.message === "string"
        ? payload.message
        : typeof payload?.detail === "string"
          ? payload.detail
          : `The ServiceOrder could not be updated (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }
  return (await response.json()) as ServiceOrderEdited;
}
