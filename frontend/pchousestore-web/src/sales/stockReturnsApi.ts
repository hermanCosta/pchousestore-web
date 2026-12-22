import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type StockReturnDisposition = "RESTOCK" | "QUARANTINE" | "DISPOSE";

export type StockReturnEmployeeCredentials = {
  employeeCode: string;
  password: string;
};

export type StockReturnLineSelection = {
  sourceItemId: string;
  quantity: number;
};

export type CreateStockReturnRequest = {
  saleId?: string | null;
  serviceOrderId?: string | null;
  refundPaymentTransactionId?: string | null;
  lines: StockReturnLineSelection[];
  notes?: string | null;
};

export type StockReturnCreatedLine = {
  id: string;
  sourceItemId: string;
  productCatalogItemId: string;
  quantityReceived: number;
  inspectionStatus: "PENDING_INSPECTION" | string;
};

export type StockReturnCreated = {
  id: string;
  saleId: string | null;
  serviceOrderId: string | null;
  refundPaymentTransactionId: string | null;
  status: string;
  returnedAtUtc: string;
  returnedByEmployeeId: number;
  employeeNameSnapshot: string;
  lines: StockReturnCreatedLine[];
};

export type StockReturnDetailsLine = {
  id: string;
  sourceItemId: string;
  productCatalogItemId: string;
  quantityReceived: number;
  inspectionStatus: string;
  disposition: StockReturnDisposition | null;
  inspectedByEmployeeId: number | null;
  inspectedAtUtc: string | null;
  notes: string | null;
};

export type StockReturnDetails = {
  id: string;
  saleId: string | null;
  serviceOrderId: string | null;
  refundPaymentTransactionId: string | null;
  status: string;
  returnedAtUtc: string;
  returnedByEmployeeId: number;
  notes: string | null;
  lines: StockReturnDetailsLine[];
};

export type StockReturnLineInspection = {
  stockReturnId: string;
  stockReturnLineId: string;
  inspectionStatus: string;
  disposition: StockReturnDisposition;
  inspectedAtUtc: string;
  inspectedByEmployeeId: number;
  employeeNameSnapshot: string;
  pendingRemainderLineId: string | null;
};

export class StockReturnApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "StockReturnApiError";
  }
}

export async function listStockReturnsForSale(
  saleId: string,
): Promise<StockReturnDetails[]> {
  const token = await requireToken();
  const query = new URLSearchParams({ saleId });
  const response = await fetch(
    `${apiBaseUrl}/api/v1/stock-returns?${query.toString()}`,
    {
      method: "GET",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
      },
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as StockReturnDetails[];
}

export async function listStockReturnsForServiceOrder(
  serviceOrderId: string,
): Promise<StockReturnDetails[]> {
  const token = await requireToken();
  const query = new URLSearchParams({ serviceOrderId });
  const response = await fetch(
    `${apiBaseUrl}/api/v1/stock-returns?${query.toString()}`,
    {
      method: "GET",
      headers: {
        Accept: "application/json",
        Authorization: `Bearer ${token}`,
      },
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as StockReturnDetails[];
}

export async function createStockReturn(
  request: CreateStockReturnRequest,
  credentials: StockReturnEmployeeCredentials,
  idempotencyKey: string,
): Promise<StockReturnCreated> {
  const token = await requireToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/stock-returns`, {
    method: "POST",
    headers: requestHeaders(token, idempotencyKey),
    body: JSON.stringify({
      saleId: request.saleId ?? null,
      serviceOrderId: request.serviceOrderId ?? null,
      refundPaymentTransactionId: request.refundPaymentTransactionId ?? null,
      lines: request.lines,
      notes: request.notes ?? null,
      employeeCode: credentials.employeeCode,
      employeePassword: credentials.password,
    }),
  });

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as StockReturnCreated;
}

export async function inspectStockReturnLine(
  stockReturnId: string,
  lineId: string,
  disposition: StockReturnDisposition,
  credentials: StockReturnEmployeeCredentials,
  idempotencyKey: string,
  restockQuantity?: number,
): Promise<StockReturnLineInspection> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/stock-returns/${encodeURIComponent(stockReturnId)}/lines/${encodeURIComponent(lineId)}/inspection`,
    {
      method: "POST",
      headers: requestHeaders(token, idempotencyKey),
      body: JSON.stringify({
        disposition,
        employeeCode: credentials.employeeCode,
        employeePassword: credentials.password,
        ...(restockQuantity === undefined ? {} : { restockQuantity }),
      }),
    },
  );

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as StockReturnLineInspection;
}

async function requireToken(): Promise<string> {
  const token = await getShopAccessToken();
  if (!token) {
    throw new Error("Your Shop session has expired. Sign in again.");
  }
  return token;
}

function requestHeaders(token: string, idempotencyKey: string) {
  return {
    Accept: "application/json",
    Authorization: `Bearer ${token}`,
    "Content-Type": "application/json",
    "Idempotency-Key": idempotencyKey,
  };
}

async function apiError(response: Response): Promise<StockReturnApiError> {
  let payload: { code?: unknown; message?: unknown } | null = null;

  try {
    payload = (await response.json()) as {
      code?: unknown;
      message?: unknown;
    };
  } catch {
    // Infrastructure errors may not include a JSON response.
  }

  return new StockReturnApiError(
    typeof payload?.message === "string"
      ? payload.message
      : `Stock return request failed (HTTP ${response.status}).`,
    response.status,
    typeof payload?.code === "string" ? payload.code : null,
  );
}
