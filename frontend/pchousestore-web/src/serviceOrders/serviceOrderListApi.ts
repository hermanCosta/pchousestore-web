import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type ServiceOrderListItem = {
  id: string;
  displayNumber: number;
  status: string;
  technicalOutcome: string | null;
  createdAtUtc: string;
  customer: {
    id: string;
    name: string;
    phone: string;
    email: string | null;
  };
  device: {
    brand: string;
    model: string;
    serialNumber: string;
  };
  balanceDue: number;
};

export type ServiceOrderListPage = {
  items: ServiceOrderListItem[];
  page: number;
  pageSize: number;
  totalItems: number;
  totalPages: number;
};

export type ServiceOrderListQuery = {
  search?: string;
  statuses?: readonly string[];
  createdFrom?: string;
  createdTo?: string;
  page?: number;
  pageSize?: number;
  sortBy?: "createdAt" | "displayNumber";
  sortDirection?: "asc" | "desc";
  signal?: AbortSignal;
};

export class ServiceOrderListApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderListApiError";
  }
}

/**
 * Lists ServiceOrders in the authenticated Shop. Company and Shop scope are
 * intentionally not accepted from the caller; the API derives both from the
 * active ShopSession.
 */
export async function getServiceOrdersPage(
  options: ServiceOrderListQuery = {},
): Promise<ServiceOrderListPage> {
  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const query = new URLSearchParams();
  if (options.search?.trim()) query.set("search", options.search.trim());
  if (options.statuses?.length) query.set("status", options.statuses.join(","));
  if (options.createdFrom) query.set("createdFrom", options.createdFrom);
  if (options.createdTo) query.set("createdTo", options.createdTo);
  query.set("page", String(options.page ?? 1));
  query.set("pageSize", String(options.pageSize ?? 20));
  query.set("sortBy", options.sortBy ?? "createdAt");
  query.set("sortDirection", options.sortDirection ?? "desc");

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders?${query.toString()}`,
    {
      method: "GET",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
      },
      signal: options.signal,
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
      // Infrastructure errors may not include a JSON body.
    }
    const message =
      typeof payload?.message === "string"
        ? payload.message
        : `Service orders could not be retrieved (HTTP ${response.status}).`;
    throw new ServiceOrderListApiError(
      message,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderListPage;
}

export type EmployeeCredentialChallenge = {
  employeeCode: string;
  password: string;
};

export type ServiceOrderStatusResponse = {
  id: string;
  displayNumber: number;
  previousStatus: string;
  status: string;
  technicalOutcome: string | null;
  updatedAt: string;
  updatedBy: {
    id: string;
    name: string;
  };
  event: {
    id: string;
    eventType: string;
    occurredAt: string;
  };
  note: {
    id: string;
    text: string;
    createdAt: string;
  };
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

/**
 * Starts a ServiceOrder using fresh employee credentials and an idempotency
 * key retained by the caller for retries of the same user action.
 */
export async function startServiceOrderWork(
  serviceOrderId: string,
  credentials: EmployeeCredentialChallenge,
  idempotencyKey: string,
): Promise<ServiceOrderStatusResponse> {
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
      // Infrastructure errors may not include a JSON body.
    }

    throw new ServiceOrderStartWorkApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `Service order work could not be started (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderStatusResponse;
}

export type ServiceOrderFinancialAllocation = {
  id: string;
  paymentMethodCode: string;
  amountApplied: number;
  amountTendered: number | null;
  changeAmount: number | null;
  cashPaidOut: number | null;
  cardRefundedAmount: number | null;
  originalPaymentAllocationId: string | null;
  providerReference: string | null;
};

export type ServiceOrderFinancialTransaction = {
  id: string;
  targetKind: string;
  kind: string;
  status: string;
  amountApplied: number;
  currencyCode: string;
  createdAtUtc: string;
  settledAtUtc: string | null;
  originalTransactionId: string | null;
  reason: string | null;
  allocations: ServiceOrderFinancialAllocation[];
};

export type ServiceOrderDepositFinancial = {
  id: string;
  purpose: string;
  status: string;
  targetAmount: number;
  availableHeld: number;
  receiptsSettled: number;
  applicationsTotal: number;
  refundsSettled: number;
  forfeituresTotal: number;
  currencyCode: string;
};

export type ServiceOrderFinancialDetails = {
  serviceOrderId: string;
  currencyCode: string;
  total: number;
  balanceDue: number;
  settledPaymentsTotal: number;
  appliedDepositsTotal: number;
  settledRefundsTotal: number;
  transactions: ServiceOrderFinancialTransaction[];
  deposits: ServiceOrderDepositFinancial[];
};

export class ServiceOrderFinancialDetailsApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderFinancialDetailsApiError";
  }
}

/**
 * Reads the authoritative FIN-01 projection for an order in the authenticated
 * Shop. The client cannot provide Company or Shop scope.
 */
export async function getServiceOrderFinancialDetails(
  serviceOrderId: string,
  options: { signal?: AbortSignal } = {},
): Promise<ServiceOrderFinancialDetails> {
  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const response = await fetch(
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}/financial-details`,
    {
      method: "GET",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
      },
      signal: options.signal,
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
      // Infrastructure errors may not include a JSON body.
    }

    throw new ServiceOrderFinancialDetailsApiError(
      typeof payload?.message === "string"
        ? payload.message
        : `Service order financial details could not be retrieved (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderFinancialDetails;
}
