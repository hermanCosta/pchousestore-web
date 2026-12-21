import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";
import type { ServiceOrderFinancialDetails } from "./serviceOrderListApi";
import type { ServiceOrderHistoryPage } from "./serviceOrderHistoryApi";

export type ServiceOrderDetail = {
  id: string;
  displayNumber: number;
  status: string;
  technicalOutcome: string | null;
  createdAtUtc: string;
  pickedAtUtc: string | null;
  currencyCode: string;
  badSector: number | null;
  customer: {
    id: string;
    displayName: string;
    phone: string;
    email: string | null;
  };
  device: {
    id: string;
    brand: string;
    model: string;
    serialNumber: string;
  };
  items: {
    id: string;
    catalogItemId: string;
    itemType: string;
    nameSnapshot: string;
    descriptionSnapshot: string | null;
    quantity: number;
    unitPrice: number;
    discount: number;
    taxableAmount: number;
    taxCodeSnapshot: string | null;
    taxRateSnapshot: number | null;
    taxAmount: number;
    lineTotal: number;
  }[];
  faults: {
    id: string;
    faultId: string;
    descriptionSnapshot: string;
  }[];
  lineEditsLocked: boolean;
  financial: ServiceOrderFinancialDetails;
  parts: {
    serviceOrderId: string;
    requirements: {
      requirementId: string;
      serviceOrderItemId: string;
      productCatalogItemId: string;
      productName: string;
      requiredQuantity: number;
      blocksWork: boolean;
      status: string;
      reservedQuantity: number;
      coveredQuantity: number;
      uncoveredQuantity: number;
      activeReservedQuantity: number;
      consumedQuantity: number;
      reversedQuantity: number;
      releasedQuantity: number;
    }[];
  };
  history: ServiceOrderHistoryPage;
};

export class ServiceOrderDetailApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderDetailApiError";
  }
}

export async function getServiceOrderDetail(
  serviceOrderId: string,
  options: { historyCursor?: string | null; signal?: AbortSignal } = {},
): Promise<ServiceOrderDetail> {
  if (!serviceOrderId.trim()) {
    throw new TypeError("A ServiceOrder identifier is required.");
  }

  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }

  const query = new URLSearchParams();
  if (options.historyCursor) query.set("historyCursor", options.historyCursor);
  const queryString = query.toString();
  const url =
    `${apiBaseUrl}/api/v1/service-orders/${encodeURIComponent(serviceOrderId)}` +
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
      // Some infrastructure errors do not include a JSON response.
    }

    throw new ServiceOrderDetailApiError(
      typeof payload?.message === "string"
        ? payload.message
        : typeof payload?.detail === "string"
          ? payload.detail
          : `Service order details could not be retrieved (HTTP ${response.status}).`,
      response.status,
      typeof payload?.code === "string" ? payload.code : null,
    );
  }

  return (await response.json()) as ServiceOrderDetail;
}
