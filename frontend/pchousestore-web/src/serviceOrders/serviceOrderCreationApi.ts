import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type CustomerOption = {
  id: string;
  firstName: string;
  lastName: string;
  phone: string;
  phoneE164: string;
  email: string | null;
  isActive: boolean;
};

export type DeviceOption = {
  id: string;
  brand: string;
  model: string;
  serialNumber: string;
  isActive: boolean;
};

export type CatalogueOption = {
  id: string;
  kind: "PRODUCT" | "SERVICE";
  name: string;
  sku: string | null;
  listPrice: number;
  description: string | null;
  requiresBadSectorCount: boolean;
  isActive: boolean;
};

export type FaultOption = {
  id: string;
  code: string;
  description: string;
  isActive: boolean;
};

export type ServiceOrderCreated = {
  id: string;
  displayNumber: number;
  status: string;
  technicalOutcome: string | null;
  createdAtUtc: string;
  customer: { id: string; name: string; phone: string };
  device: { id: string; brand: string; model: string; serialNumber: string };
  lines: Array<{
    id: string;
    itemType: string;
    catalogueItemId: string;
    name: string;
    description: string | null;
    quantity: number;
    unitPrice: number;
    lineTotal: number;
  }>;
  faults: Array<{ id: string; name: string }>;
  badSector: number | null;
  totalAmount: number;
  balanceDue: number;
  history: Array<{
    id: string;
    content: string;
    employeeName: string;
    createdAtUtc: string;
    entryType: string;
  }>;
};

type DirectoryPage<T> = {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
};

export class ServiceOrderCreationApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "ServiceOrderCreationApiError";
  }
}

async function shopToken(): Promise<string> {
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");
  return token;
}

type ApiErrorPayload = {
  message?: unknown;
  detail?: unknown;
  code?: unknown;
};

async function readError(
  response: Response,
): Promise<ServiceOrderCreationApiError> {
  let payload: ApiErrorPayload | null = null;
  try {
    payload = (await response.json()) as ApiErrorPayload;
  } catch {
    // A gateway or infrastructure error may not include a JSON response.
  }
  const message =
    typeof payload?.message === "string"
      ? payload.message
      : typeof payload?.detail === "string"
        ? payload.detail
        : `The request failed (HTTP ${response.status}).`;
  return new ServiceOrderCreationApiError(
    message,
    response.status,
    typeof payload?.code === "string" ? payload.code : null,
  );
}

async function searchDirectory<T>(
  endpoint: string,
  search: string,
  signal?: AbortSignal,
): Promise<T[]> {
  const token = await shopToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/${endpoint}/queries`, {
    method: "POST",
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
    },
    body: JSON.stringify({ search, page: 1, pageSize: 100 }),
    signal,
  });
  if (!response.ok) throw await readError(response);
  const page = (await response.json()) as DirectoryPage<T>;
  return page.items;
}

export const searchCustomers = (search: string, signal?: AbortSignal) =>
  searchDirectory<CustomerOption>("customers", search, signal);

export const searchDevices = (search: string, signal?: AbortSignal) =>
  searchDirectory<DeviceOption>("devices", search, signal);

export const searchCatalogueItems = (search: string, signal?: AbortSignal) =>
  searchDirectory<CatalogueOption>("catalog-items", search, signal);

export const searchFaults = (search: string, signal?: AbortSignal) =>
  searchDirectory<FaultOption>("faults", search, signal);

export async function createCustomer(input: {
  firstName: string;
  lastName: string;
  phone: string;
  isInternational: boolean;
  email: string | null;
}): Promise<CustomerOption> {
  const token = await shopToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/customers`, {
    method: "POST",
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
    },
    body: JSON.stringify(input),
  });
  if (!response.ok) throw await readError(response);
  return (await response.json()) as CustomerOption;
}

export async function createServiceOrder(
  input: {
    customerId: string;
    deviceId?: string;
    newDevice?: { brand: string; model: string; serialNumber: string };
    faultIds: string[];
    lines: Array<{
      catalogueItemId: string;
      quantity: number;
      discount: number;
    }>;
    badSector: number | null;
    initialNote: string | null;
    employeeCode: string;
    employeePassword: string;
  },
  idempotencyKey: string,
): Promise<ServiceOrderCreated> {
  const token = await shopToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/service-orders`, {
    method: "POST",
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
      "Idempotency-Key": idempotencyKey,
    },
    body: JSON.stringify({
      customerId: input.customerId,
      ...(input.deviceId
        ? { deviceId: input.deviceId }
        : { newDevice: input.newDevice }),
      faultIds: input.faultIds,
      lines: input.lines,
      badSector: input.badSector,
      initialNote: input.initialNote,
      employeeCode: input.employeeCode,
      employeePassword: input.employeePassword,
    }),
  });
  if (!response.ok) throw await readError(response);
  return (await response.json()) as ServiceOrderCreated;
}
