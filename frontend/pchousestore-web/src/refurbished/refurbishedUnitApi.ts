import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type RefurbishedUnitListItem = {
  id: string;
  assetCode: string;
  productCatalogItemId: number;
  productCategory: string;
  brand: string;
  model: string;
  manufacturerName: string | null;
  serialNumber: string | null;
  gradeCode: string;
  gradeName: string;
  status: string;
  functionalTestStatus: string;
  currentShopId: number | null;
  currentShopName: string | null;
  acquisitionDate: string;
  acquisitionCost: number;
  salePrice: number;
  createdAtUtc: string;
};

export type RefurbishedUnitListPage = {
  items: RefurbishedUnitListItem[];
  page: number;
  pageSize: number;
  totalItems: number;
  totalPages: number;
};

export type RefurbishedUnitListQuery = {
  search?: string;
  statuses?: readonly string[];
  gradeCode?: string;
  acquisitionDateFrom?: string;
  acquisitionDateTo?: string;
  page?: number;
  pageSize?: number;
  sortBy?:
    | "createdAt"
    | "assetCode"
    | "brand"
    | "model"
    | "status"
    | "acquisitionDate"
    | "acquisitionCost"
    | "salePrice";
  sortDirection?: "asc" | "desc";
  signal?: AbortSignal;
};

export type RefurbishedUnitAttribute = {
  definitionId: number;
  code: string;
  name: string;
  dataType: string;
  unitOfMeasure: string | null;
  textValue: string | null;
  numberValue: number | null;
  booleanValue: boolean | null;
  dateValue: string | null;
  optionValue: string | null;
};

export type RefurbishedUnitAccessory = {
  name: string;
  status: string;
  notes: string | null;
  displayOrder: number;
};

export type RefurbishedUnitAmountHistoryEntry = {
  id: number;
  previousAmount: number | null;
  newAmount: number;
  recordedAtUtc: string;
  employeeId: number;
  reason: string | null;
};

export type RefurbishedUnitDetails = {
  id: string;
  assetCode: string;
  productCatalogItemId: number;
  productName: string;
  productCategory: string;
  sku: string | null;
  brand: string;
  model: string;
  manufacturerName: string | null;
  serialNumber: string | null;
  gradeCode: string;
  gradeName: string;
  status: string;
  functionalTestStatus: string;
  currentShopId: number | null;
  currentShopName: string | null;
  acquisitionDate: string;
  acquisitionCost: number;
  salePrice: number;
  acquisitionSource: string | null;
  acquisitionReference: string | null;
  acquisitionNotes: string | null;
  description: string | null;
  knownCosmeticDefects: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
  attributes: RefurbishedUnitAttribute[];
  accessories: RefurbishedUnitAccessory[];
  events: {
    id: number;
    eventType: string;
    occurredAtUtc: string;
    employeeId: number;
    reason: string;
    beforeJson: string | null;
    afterJson: string | null;
  }[];
  acquisitionCostHistory: RefurbishedUnitAmountHistoryEntry[];
  salePriceHistory: RefurbishedUnitAmountHistoryEntry[];
  inspections: {
    id: number;
    shopId: number;
    employeeId: number;
    employeeName: string;
    shopName: string;
    gradeCode: string;
    functionalTestStatus: string;
    checklistVersion: string;
    requiredItemConfigurationSnapshotJson: string;
    checklistResultsJson: string;
    knownCosmeticDefects: string;
    missingAccessoriesJson: string;
    inspectedAtUtc: string;
    notes: string | null;
  }[];
  images: {
    id: number;
    contentType: string;
    lengthBytes: number;
    displayOrder: number;
    addedAtUtc: string;
  }[];
};

export class RefurbishedUnitApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "RefurbishedUnitApiError";
  }
}

async function readError(response: Response): Promise<RefurbishedUnitApiError> {
  let payload: { code?: unknown; message?: unknown; detail?: unknown } | null =
    null;
  try {
    payload = (await response.json()) as {
      code?: unknown;
      message?: unknown;
      detail?: unknown;
    };
  } catch {
    // The API gateway may return a non-JSON error response.
  }
  const message =
    typeof payload?.message === "string"
      ? payload.message
      : typeof payload?.detail === "string"
        ? payload.detail
        : `Refurbished inventory request failed (HTTP ${response.status}).`;
  return new RefurbishedUnitApiError(
    message,
    response.status,
    typeof payload?.code === "string" ? payload.code : null,
  );
}

export async function getRefurbishedUnitsPage(
  options: RefurbishedUnitListQuery = {},
): Promise<RefurbishedUnitListPage> {
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");

  const query = new URLSearchParams();
  if (options.search?.trim()) query.set("search", options.search.trim());
  if (options.statuses?.length) query.set("status", options.statuses.join(","));
  if (options.gradeCode) query.set("gradeCode", options.gradeCode);
  if (options.acquisitionDateFrom)
    query.set("acquisitionDateFrom", options.acquisitionDateFrom);
  if (options.acquisitionDateTo)
    query.set("acquisitionDateTo", options.acquisitionDateTo);
  query.set("page", String(options.page ?? 1));
  query.set("pageSize", String(options.pageSize ?? 25));
  query.set("sortBy", options.sortBy ?? "createdAt");
  query.set("sortDirection", options.sortDirection ?? "desc");

  const response = await fetch(
    `${apiBaseUrl}/api/v1/refurbished-units?${query.toString()}`,
    {
      headers: { Accept: "application/json", Authorization: `Bearer ${token}` },
      signal: options.signal,
    },
  );
  if (!response.ok) throw await readError(response);
  return (await response.json()) as RefurbishedUnitListPage;
}

export async function getRefurbishedUnitDetails(
  id: string,
  options: { signal?: AbortSignal } = {},
): Promise<RefurbishedUnitDetails> {
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");

  const response = await fetch(
    `${apiBaseUrl}/api/v1/refurbished-units/${encodeURIComponent(id)}`,
    {
      headers: { Accept: "application/json", Authorization: `Bearer ${token}` },
      signal: options.signal,
    },
  );
  if (!response.ok) throw await readError(response);
  return (await response.json()) as RefurbishedUnitDetails;
}

export async function getRefurbishedUnitImage(
  unitId: string,
  imageId: number,
  original: boolean,
  credentials: { employeeCode: string; password: string },
): Promise<Blob> {
  if (!unitId.trim() || !Number.isSafeInteger(imageId) || imageId <= 0) {
    throw new TypeError(
      "Valid refurbished unit and image identifiers are required.",
    );
  }
  if (!credentials.employeeCode.trim() || !credentials.password) {
    throw new TypeError("Fresh employee credentials are required.");
  }
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");
  const query = original
    ? "?representation=original"
    : "?representation=processed";
  const response = await fetch(
    `${apiBaseUrl}/api/v1/refurbished-units/${encodeURIComponent(unitId)}/images/${imageId}${query}`,
    {
      headers: {
        Accept: "image/jpeg, image/png, image/webp",
        Authorization: `Bearer ${token}`,
        "X-Employee-Code": credentials.employeeCode,
        "X-Employee-Password": credentials.password,
      },
    },
  );
  if (!response.ok) throw await readError(response);
  const blob = await response.blob();
  if (
    !blob.size ||
    !["image/jpeg", "image/png", "image/webp"].includes(blob.type)
  ) {
    throw new Error("The API returned an invalid image representation.");
  }
  return blob;
}
export async function uploadRefurbishedUnitImage(
  unitId: string,
  file: File,
  credentials: { employeeCode: string; password: string },
): Promise<void> {
  if (!unitId.trim())
    throw new TypeError("A refurbished unit identifier is required.");
  if (file.size <= 0 || file.size > 5 * 1024 * 1024) {
    throw new TypeError("The image must contain between 1 byte and 5 MB.");
  }
  if (
    file.type &&
    !["image/jpeg", "image/png", "image/webp"].includes(file.type)
  ) {
    throw new TypeError("Only JPEG, PNG and WebP images are supported.");
  }
  if (!credentials.employeeCode.trim() || !credentials.password) {
    throw new TypeError("Fresh employee credentials are required.");
  }
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");
  const form = new FormData();
  form.append("file", file, file.name);
  form.append("employeeCode", credentials.employeeCode);
  form.append("employeePassword", credentials.password);
  const response = await fetch(
    `${apiBaseUrl}/api/v1/refurbished-units/${encodeURIComponent(unitId)}/images`,
    {
      method: "POST",
      headers: { Accept: "application/json", Authorization: `Bearer ${token}` },
      body: form,
    },
  );
  if (!response.ok) throw await readError(response);
}
