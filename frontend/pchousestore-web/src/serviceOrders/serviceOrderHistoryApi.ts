import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

/** Query filters for the ServiceOrder History endpoint. */
export type ServiceOrderHistoryFilters = {
  /** Repeated `entryType` query parameters. An empty collection means all types. */
  entryTypes?: readonly string[];
  employeeId?: string | null;
  shopId?: string | null;
  /** Inclusive Shop-local date in yyyy-MM-dd format. */
  fromDate?: string | null;
  /** Inclusive Shop-local date in yyyy-MM-dd format. */
  toDate?: string | null;
};

/** Mirrors ServiceOrderHistoryEntryDto, including nested corrections. */
export type ServiceOrderHistoryEntry = {
  id: number;
  entryType: string;
  description: string;
  employeeName: string;
  shopName: string;
  createdAtUtc: string;
  isContextOnly: boolean;
  corrections: ServiceOrderHistoryEntry[];
};

/** Mirrors ServiceOrderHistoryPageDto. */
export type ServiceOrderHistoryPage = {
  items: ServiceOrderHistoryEntry[];
  nextCursor: string | null;
};

export type GetServiceOrderHistoryPageOptions = {
  filters?: ServiceOrderHistoryFilters;
  /** Opaque value returned by the previous page. Never parse or modify it. */
  historyCursor?: string | null;
  signal?: AbortSignal;
};

export type ServiceOrderHistoryApiFieldError = {
  field: string;
  code: string;
  message: string;
};

type ApiErrorPayload = {
  code?: unknown;
  message?: unknown;
  detail?: unknown;
  errors?: unknown;
};

export class ServiceOrderHistoryApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
    public readonly errors: readonly ServiceOrderHistoryApiFieldError[] = [],
  ) {
    super(message);
    this.name = "ServiceOrderHistoryApiError";
  }
}

/**
 * Loads one page of the immutable ServiceOrder History timeline.
 * Company and Shop scope are deliberately not accepted from the caller;
 * the API derives them from the authenticated ShopSession.
 */
export async function getServiceOrderHistoryPage(
  serviceOrderId: string,
  options: GetServiceOrderHistoryPageOptions = {},
): Promise<ServiceOrderHistoryPage> {
  if (!serviceOrderId.trim()) {
    throw new TypeError("A ServiceOrder identifier is required.");
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const query = new URLSearchParams();
  for (const entryType of options.filters?.entryTypes ?? []) {
    const normalized = entryType.trim();
    if (normalized) query.append("entryType", normalized);
  }

  appendOptionalQueryValue(query, "employeeId", options.filters?.employeeId);
  appendOptionalQueryValue(query, "shopId", options.filters?.shopId);
  appendOptionalQueryValue(query, "fromDate", options.filters?.fromDate);
  appendOptionalQueryValue(query, "toDate", options.filters?.toDate);
  if (options.historyCursor !== null && options.historyCursor !== undefined) {
    query.set("historyCursor", options.historyCursor);
  }

  const queryString = query.toString();
  const url =
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/history` +
    (queryString ? `?${queryString}` : "");
  const response = await fetch(url, {
    method: "GET",
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
    },
    signal: options.signal,
  });

  if (!response.ok) {
    throw await createHistoryApiError(response);
  }

  return (await response.json()) as ServiceOrderHistoryPage;
}

function appendOptionalQueryValue(
  query: URLSearchParams,
  key: string,
  value: string | null | undefined,
) {
  if (value != null && value.trim()) {
    query.set(key, value.trim());
  }
}

async function createHistoryApiError(
  response: Response,
): Promise<ServiceOrderHistoryApiError> {
  let payload: ApiErrorPayload | null = null;
  try {
    payload = (await response.json()) as ApiErrorPayload;
  } catch {
    // Some infrastructure errors may not return a JSON response.
  }

  const message =
    typeof payload?.message === "string"
      ? payload.message
      : typeof payload?.detail === "string"
        ? payload.detail
        : `The ServiceOrder History request failed (HTTP ${response.status}).`;
  const code = typeof payload?.code === "string" ? payload.code : null;
  const errors = Array.isArray(payload?.errors)
    ? payload.errors.filter(isHistoryFieldError)
    : [];

  return new ServiceOrderHistoryApiError(
    message,
    response.status,
    code,
    errors,
  );
}

function isHistoryFieldError(
  value: unknown,
): value is ServiceOrderHistoryApiFieldError {
  if (typeof value !== "object" || value === null) return false;
  const candidate = value as Record<string, unknown>;
  return (
    typeof candidate.field === "string" &&
    typeof candidate.code === "string" &&
    typeof candidate.message === "string"
  );
}
