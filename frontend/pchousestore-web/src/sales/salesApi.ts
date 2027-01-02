import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";
import type { PaymentRefund } from "./paymentRefundsApi";

export type SaleListItem = {
  id: string;
  status: "OPEN" | "DELIVERED" | "CANCELLED";
  createdAtUtc: string;
  customerId: string;
  customerName: string;
  customerPhone: string;
  total: number;
  currencyCode: "EUR";
  lineCount: number;
};

export type SaleListPage = {
  items: SaleListItem[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
};

export type SaleCreateLine = {
  catalogueItemId: string;
  quantity: number;
  refurbishedUnitId?: string | null;
};

export type AvailableRefurbishedUnit = {
  id: string;
  assetCode: string;
  productCatalogItemId: number;
  brand: string;
  model: string;
  serialNumber: string | null;
  gradeCode: string;
  status: string;
  salePrice: number;
};

export type SaleCreated = {
  id: string;
  status: string;
  currencyCode: string;
  createdAtUtc: string;
  customerId: string;
  customerName: string;
  total: number;
  lines: {
    id: string;
    catalogueItemId: string;
    itemKind: "PRODUCT" | "SERVICE";
    description: string;
    quantity: number;
    unitPrice: number;
    lineTotal: number;
    refurbishedUnitId: string | null;
  }[];
};

export type SaleRefurbishedUnitAccessorySnapshot = {
  name: string;
  status: string;
  notes: string | null;
};

export type SaleRefurbishedUnitSnapshot = {
  assetCode: string;
  brand: string;
  model: string;
  manufacturerSerial: string | null;
  conditionGradeCode: string;
  knownCosmeticDefects: string | null;
  accessories: SaleRefurbishedUnitAccessorySnapshot[];
};

export type SaleDetailsLine = {
  id: string;
  catalogueItemId: string;
  itemKind: "PRODUCT" | "SERVICE";
  description: string;
  quantity: number;
  unitPrice: number;
  lineTotal: number;
  refurbishedUnitId: string | null;
  refurbishedUnitSnapshot: SaleRefurbishedUnitSnapshot | null;
  activeReservedQuantity: number;
  availableStock: number | null;
  canReserveStock: boolean;
};

export type SalePaymentRefundAllocation = {
  id: string;
  paymentMethodCode: "CASH" | "CARD";
  amountApplied: number;
  refundableAmountRemaining: number;
  providerReference: string | null;
};

export type SalePaymentRecord = {
  id: string;
  amountApplied: number;
  createdAtUtc: string;
  settledAtUtc: string;
  allocations: SalePaymentRefundAllocation[];
};

export type SaleDetails = {
  id: string;
  status: "OPEN" | "DELIVERED" | "CANCELLED";
  createdAtUtc: string;
  customerId: string;
  customerName: string;
  customerPhone: string;
  currencyCode: string;
  total: number;
  amountPaid: number;
  balanceDue: number;
  deliveredAtUtc: string | null;
  deliveredByEmployeeNameSnapshot: string | null;
  cancelledAtUtc: string | null;
  cancelledByEmployeeNameSnapshot: string | null;
  cancellationReason: string | null;
  releasedReservationQuantity: number | null;
  lines: SaleDetailsLine[];
  payments: SalePaymentRecord[];
  refunds: PaymentRefund[];
};

export type SaleStockReservationResult = {
  saleId: string;
  saleItemId: string;
  reservedQuantity: number;
  activeReservedQuantity: number;
  availableQuantity: number;
  reservationId?: string | null;
  reservationLineId?: string | null;
  releasedQuantity?: number | null;
};

export type SaleEmployeeCredentials = {
  employeeCode: string;
  password: string;
};

export type SalePaymentAllocation = {
  paymentMethodCode: "CASH" | "CARD";
  amountApplied: number;
  amountTendered?: number | null;
  changeAmount?: number | null;
  providerReference?: string | null;
};

export type SaleCancellationReceipt = {
  saleId: string;
  status: "CANCELLED";
  cancelledAtUtc: string;
  cancelledByEmployeeId: number;
  employeeNameSnapshot: string;
  reason: string;
  releasedReservationQuantity: number;
};

export type SaleDeliveryReceipt = {
  saleId: string;
  status: "DELIVERED";
  deliveredAtUtc: string;
  deliveredByEmployeeId: number;
  employeeNameSnapshot: string;
};

export type SalePaymentReceipt = {
  id: string;
  targetType: "SALE";
  targetId: string;
  kind: "PAYMENT";
  status: "SETTLED";
  amountApplied: number;
  currencyCode: "EUR";
  createdAtUtc: string;
  settledAtUtc: string;
  balanceDue: number;
  allocations: SalePaymentAllocation[];
};

export class SalesApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "SalesApiError";
  }
}

export async function listSales(
  options: {
    search?: string;
    status?: string;
    page?: number;
    pageSize?: number;
  } = {},
): Promise<SaleListPage> {
  const token = await requireToken();
  const query = new URLSearchParams();

  if (options.search?.trim()) {
    query.set("search", options.search.trim());
  }
  if (options.status) {
    query.set("status", options.status);
  }

  query.set("page", String(options.page ?? 1));
  query.set("pageSize", String(options.pageSize ?? 20));
  query.set("sortDirection", "desc");

  const response = await fetch(
    `${apiBaseUrl}/api/v1/sales?${query.toString()}`,
    {
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
      },
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as SaleListPage;
}

export async function searchAvailableRefurbishedUnits(productCatalogItemId: string): Promise<AvailableRefurbishedUnit[]> {
  const token = await requireToken();
  const pageSize = 100;
  const loadPage = async (page: number) => {
    const query = new URLSearchParams({
      status: "AVAILABLE",
      productCatalogItemId,
      excludeLinkedToNonCancelledSale: "true",
      page: String(page),
      pageSize: String(pageSize),
      sortBy: "assetCode",
      sortDirection: "asc",
    });
    const response = await fetch(
      apiBaseUrl + "/api/v1/refurbished-units?" + query.toString(),
      {
        headers: {
          Accept: "application/json",
          Authorization: "Bearer " + token,
        },
      },
    );
    if (!response.ok) throw await apiError(response);
    return (await response.json()) as {
      items: AvailableRefurbishedUnit[];
      totalPages: number;
    };
  };

  const firstPage = await loadPage(1);
  if (firstPage.totalPages <= 1) return firstPage.items;

  const remainingPages = await Promise.all(
    Array.from({ length: firstPage.totalPages - 1 }, (_, index) =>
      loadPage(index + 2),
    ),
  );
  return [firstPage, ...remainingPages].flatMap((page) => page.items);
}

export async function searchSaleCustomers(search: string) {
  const token = await requireToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/customers/queries`, {
    method: "POST",
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
    },
    body: JSON.stringify({
      search,
      includeInactive: false,
      page: 1,
      pageSize: 20,
    }),
  });

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as {
    items: {
      id: string;
      firstName: string;
      lastName: string;
      phone: string;
      phoneE164: string;
      isActive: boolean;
    }[];
  };
}

export async function searchSaleCatalogue(search: string) {
  const token = await requireToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/catalog-items/queries`, {
    method: "POST",
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
    },
    body: JSON.stringify({
      search,
      includeInactive: false,
      page: 1,
      pageSize: 50,
    }),
  });

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as {
    items: {
      id: string;
      kind: "PRODUCT" | "SERVICE";
      name: string;
      listPrice: number;
      inventoryTrackingMode: string | null;
      isActive: boolean;
    }[];
  };
}

export async function createSale(
  customerId: string,
  lines: SaleCreateLine[],
  credentials: SaleEmployeeCredentials,
  idempotencyKey: string,
): Promise<SaleCreated> {
  const token = await requireToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/sales`, {
    method: "POST",
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    },
    body: JSON.stringify({
      customerId,
      lines,
      employeeCode: credentials.employeeCode,
      employeePassword: credentials.password,
    }),
  });

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as SaleCreated;
}

export async function cancelSale(
  saleId: string,
  reason: string,
  credentials: SaleEmployeeCredentials,
  idempotencyKey: string,
): Promise<SaleCancellationReceipt> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/sales/${encodeURIComponent(saleId)}/cancellations`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        reason,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as SaleCancellationReceipt;
}

export async function deliverSale(
  saleId: string,
  credentials: SaleEmployeeCredentials,
  idempotencyKey: string,
): Promise<SaleDeliveryReceipt> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/sales/${encodeURIComponent(saleId)}/deliveries`,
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
    throw await apiError(response);
  }

  return (await response.json()) as SaleDeliveryReceipt;
}

export async function recordSalePayment(
  saleId: string,
  allocations: SalePaymentAllocation[],
  credentials: SaleEmployeeCredentials,
  idempotencyKey: string,
): Promise<SalePaymentReceipt> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/sales/${encodeURIComponent(saleId)}/payments`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        allocations,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as SalePaymentReceipt;
}

export async function getSaleDetails(saleId: string): Promise<SaleDetails> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/sales/${encodeURIComponent(saleId)}`,
    {
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
      },
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as SaleDetails;
}

export async function reserveSaleStock(
  saleId: string,
  saleItemId: string,
  requestedQuantity: number,
  credentials: SaleEmployeeCredentials,
  idempotencyKey: string,
): Promise<SaleStockReservationResult> {
  return changeSaleStockReservation(
    saleId,
    saleItemId,
    "reservations",
    { requestedQuantity },
    credentials,
    idempotencyKey,
  );
}

export async function releaseSaleStock(
  saleId: string,
  saleItemId: string,
  quantity: number,
  credentials: SaleEmployeeCredentials,
  idempotencyKey: string,
): Promise<SaleStockReservationResult> {
  return changeSaleStockReservation(
    saleId,
    saleItemId,
    "reservation-releases",
    { quantity },
    credentials,
    idempotencyKey,
  );
}

async function changeSaleStockReservation(
  saleId: string,
  saleItemId: string,
  action: "reservations" | "reservation-releases",
  quantity: { requestedQuantity: number } | { quantity: number },
  credentials: SaleEmployeeCredentials,
  idempotencyKey: string,
): Promise<SaleStockReservationResult> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/sales/${encodeURIComponent(saleId)}/items/${encodeURIComponent(saleItemId)}/${action}`,
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({
        ...quantity,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as SaleStockReservationResult;
}

async function requireToken(): Promise<string> {
  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }
  return token;
}

async function apiError(response: Response): Promise<SalesApiError> {
  let payload: { code?: unknown; message?: unknown } | null = null;

  try {
    payload = (await response.json()) as {
      code?: unknown;
      message?: unknown;
    };
  } catch {
    // Infrastructure errors may not include a JSON response.
  }

  return new SalesApiError(
    typeof payload?.message === "string"
      ? payload.message
      : `Sales request failed (HTTP ${response.status}).`,
    response.status,
    typeof payload?.code === "string" ? payload.code : null,
  );
}
