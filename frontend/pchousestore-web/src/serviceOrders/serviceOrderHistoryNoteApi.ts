import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export class ServiceOrderHistoryNoteApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderHistoryNoteApiError";
  }
}

/**
 * Appends one immutable manual note to a ServiceOrder History.
 * The backend resolves the employee and Shop from the authenticated request.
 */
export async function addServiceOrderHistoryNote(
  serviceOrderId: string,
  description: string,
  credentials: { employeeCode: string; password: string },
): Promise<void> {
  if (!serviceOrderId.trim()) {
    throw new TypeError("A ServiceOrder identifier is required.");
  }

  const normalizedDescription = description.trim();
  if (!normalizedDescription || normalizedDescription.length > 1000) {
    throw new TypeError(
      "A History note must contain between 1 and 1,000 characters.",
    );
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/notes`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
      },
      body: JSON.stringify({
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
        description: normalizedDescription,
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

    throw new ServiceOrderHistoryNoteApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `The History note could not be added (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }
}
