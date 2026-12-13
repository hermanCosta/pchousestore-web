import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type PartsToBuyServiceOrderContribution = {
  serviceOrderId: string;
  displayNumber: number;
  createdAtUtc: string;
  customerName: string;
  deviceBrand: string;
  deviceModel: string;
  uncoveredQuantity: number;
};

export type PartsToBuyProductGroup = {
  productId: string;
  productName: string;
  totalUncoveredQuantity: number;
  availableStockQuantity: number;
  quantityToBuy: number;
  latestServiceOrderCreatedAtUtc: string;
  serviceOrders: PartsToBuyServiceOrderContribution[];
};

export type ManualPartsToBuyEntry = {
  id: string;
  productCatalogItemId: string | null;
  productName: string | null;
  description: string | null;
  quantity: number;
  referenceUrls: string[];
  createdAtUtc: string;
  updatedAtUtc: string;
};

export type PartsToBuyResponse = {
  serviceOrderDemand: PartsToBuyProductGroup[];
  manualEntries: ManualPartsToBuyEntry[];
};

export type CatalogProductOption = {
  id: string;
  kind: "PRODUCT" | "SERVICE";
  name: string;
  sku: string | null;
  isActive: boolean;
  referenceUrls: string[];
};

export type ManualPartsToBuyWritePayload = {
  productCatalogItemId: string | null;
  description: string | null;
  quantity: number;
  referenceUrls: string[];
};

export type EmployeeCredentials = {
  employeeCode: string;
  password: string;
};

export class PartsToBuyApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "PartsToBuyApiError";
  }
}

async function requireShopToken(): Promise<string> {
  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }
  return token;
}

async function responseError(response: Response): Promise<PartsToBuyApiError> {
  let payload: { code?: unknown; message?: unknown; detail?: unknown } | null =
    null;
  try {
    payload = (await response.json()) as {
      code?: unknown;
      message?: unknown;
      detail?: unknown;
    };
  } catch {
    // Some infrastructure responses do not include a JSON body.
  }
  const message =
    typeof payload?.message === "string"
      ? payload.message
      : typeof payload?.detail === "string"
        ? payload.detail
        : "The Parts to Buy request could not be completed.";
  return new PartsToBuyApiError(
    message,
    response.status,
    typeof payload?.code === "string" ? payload.code : null,
  );
}

export async function getPartsToBuy(
  search = "",
  signal?: AbortSignal,
): Promise<PartsToBuyResponse> {
  const token = await requireShopToken();
  const query = new URLSearchParams();
  if (search.trim()) query.set("search", search.trim());
  const suffix = query.size > 0 ? "?" + query.toString() : "";
  const response = await fetch(apiBaseUrl + "/api/v1/parts-to-buy" + suffix, {
    method: "GET",
    headers: {
      Accept: "application/json",
      Authorization: "Bearer " + token,
    },
    signal,
  });
  if (!response.ok) throw await responseError(response);
  return (await response.json()) as PartsToBuyResponse;
}

export async function getCatalogProductOptions(
  search = "",
  signal?: AbortSignal,
): Promise<CatalogProductOption[]> {
  const token = await requireShopToken();
  const response = await fetch(apiBaseUrl + "/api/v1/catalog-items/queries", {
    method: "POST",
    headers: {
      Accept: "application/json",
      Authorization: "Bearer " + token,
      "Content-Type": "application/json",
    },
    body: JSON.stringify({
      search: search.trim(),
      includeInactive: false,
      page: 1,
      pageSize: 100,
    }),
    signal,
  });
  if (!response.ok) throw await responseError(response);
  const result = (await response.json()) as {
    items: CatalogProductOption[];
  };
  return result.items.filter(
    (item) => item.kind === "PRODUCT" && item.isActive,
  );
}

async function saveManualEntry(
  path: string,
  method: "POST" | "PUT",
  payload: ManualPartsToBuyWritePayload,
  credentials: EmployeeCredentials,
): Promise<ManualPartsToBuyEntry> {
  const token = await requireShopToken();
  const response = await fetch(apiBaseUrl + path, {
    method,
    headers: {
      Accept: "application/json",
      Authorization: "Bearer " + token,
      "Content-Type": "application/json",
    },
    body: JSON.stringify({
      productCatalogItemId: payload.productCatalogItemId,
      description: payload.description,
      quantity: payload.quantity,
      referenceUrls: payload.referenceUrls,
      employeeCode: credentials.employeeCode,
      employeePassword: credentials.password,
    }),
  });
  if (!response.ok) throw await responseError(response);
  return (await response.json()) as ManualPartsToBuyEntry;
}

export function createManualPartsToBuyEntry(
  payload: ManualPartsToBuyWritePayload,
  credentials: EmployeeCredentials,
): Promise<ManualPartsToBuyEntry> {
  return saveManualEntry(
    "/api/v1/parts-to-buy/manual-entries",
    "POST",
    payload,
    credentials,
  );
}

export function updateManualPartsToBuyEntry(
  entryId: string,
  payload: ManualPartsToBuyWritePayload,
  credentials: EmployeeCredentials,
): Promise<ManualPartsToBuyEntry> {
  return saveManualEntry(
    "/api/v1/parts-to-buy/manual-entries/" + encodeURIComponent(entryId),
    "PUT",
    payload,
    credentials,
  );
}

export async function removeManualPartsToBuyEntry(
  entryId: string,
  credentials: EmployeeCredentials,
): Promise<void> {
  const token = await requireShopToken();
  const response = await fetch(
    apiBaseUrl +
      "/api/v1/parts-to-buy/manual-entries/" +
      encodeURIComponent(entryId) +
      "/removals",
    {
      method: "POST",
      headers: {
        Accept: "application/json",
        Authorization: "Bearer " + token,
        "Content-Type": "application/json",
      },
      body: JSON.stringify({
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
      }),
    },
  );
  if (!response.ok) throw await responseError(response);
}
