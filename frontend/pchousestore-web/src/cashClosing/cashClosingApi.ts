import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type EmployeeCredentials = {
  employeeCode: string;
  password: string;
};

export type CashCountDenomination = {
  denomination: number;
  quantity: number;
};

export type DailyClosingCorrection = {
  id: string;
  dailyClosingId: string;
  signedAmount: number;
  reason: string;
  createdAtUtc: string;
  employeeId: number;
};

export type ElectronicTenderSummary = {
  paymentMethodCode: string;
  displayName: string;
  family: string;
  amountReceived: number;
  amountRefunded: number;
  netAmount: number;
  receiptTransactionCount: number;
  refundTransactionCount: number;
};

export type DailyClosing = {
  id: string;
  businessDate: string;
  status: "OPEN" | "CLOSED";
  openingFloat: number;
  expectedCash: number | null;
  countedCash: number | null;
  cashVariance: number | null;
  varianceReason: string | null;
  openedAtUtc: string;
  openedByEmployeeId: number;
  closedAtUtc: string | null;
  closedByEmployeeId: number | null;
  cashCount: (CashCountDenomination & { subtotal: number })[];
  corrections: DailyClosingCorrection[];
  electronicTenderSummary: ElectronicTenderSummary[];
};

function credentialBody(credentials: EmployeeCredentials) {
  return {
    employeeCode: credentials.employeeCode,
    employeePassword: credentials.password,
  };
}

export type CashMovement = {
  id: string;
  dailyClosingId: string;
  movementType: "CASH_IN" | "CASH_OUT" | "SAFE_DROP";
  amount: number;
  reason: string;
  occurredAtUtc: string;
  employeeId: number;
  employeeNameSnapshot: string;
};

async function request<T>(
  path: string,
  method: "GET" | "POST",
  body?: unknown,
  idempotencyKey?: string,
): Promise<T> {
  const token = await getShopAccessToken();
  if (!token) throw new Error("Your Shop session has expired. Sign in again.");

  const response = await fetch(apiBaseUrl + path, {
    method,
    headers: {
      Authorization: "Bearer " + token,
      ...(body === undefined ? {} : { "Content-Type": "application/json" }),
      ...(idempotencyKey ? { "Idempotency-Key": idempotencyKey } : {}),
    },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  });

  if (!response.ok) {
    let message = "Request failed (HTTP " + response.status + ").";
    try {
      const problem = (await response.json()) as {
        message?: string;
        detail?: string;
        code?: string;
      };
      message = problem.message ?? problem.detail ?? problem.code ?? message;
    } catch {
      // Keep the HTTP fallback when the response is not JSON.
    }
    throw new Error(message);
  }

  if (response.status === 204) return null as T;
  return (await response.json()) as T;
}

export function getCurrentDailyClosing(): Promise<DailyClosing | null> {
  return request<DailyClosing | null>(
    "/api/v1/cash/daily-closing/current",
    "GET",
  );
}

export function openDailyClosing(
  openingFloat: number,
  credentials: EmployeeCredentials,
): Promise<DailyClosing> {
  return request(
    "/api/v1/cash/daily-closing/openings",
    "POST",
    { openingFloat, ...credentialBody(credentials) },
    window.crypto.randomUUID(),
  );
}

export function recordCashMovement(
  movementType: CashMovement["movementType"],
  amount: number,
  reason: string,
  credentials: EmployeeCredentials,
): Promise<CashMovement> {
  return request(
    "/api/v1/cash/daily-closing/movements",
    "POST",
    { movementType, amount, reason, ...credentialBody(credentials) },
    window.crypto.randomUUID(),
  );
}

export function closeDailyClosing(
  denominations: CashCountDenomination[],
  varianceReason: string,
  credentials: EmployeeCredentials,
): Promise<DailyClosing> {
  return request(
    "/api/v1/cash/daily-closing/close",
    "POST",
    { denominations, varianceReason, ...credentialBody(credentials) },
    window.crypto.randomUUID(),
  );
}

export function createDailyClosingCorrection(
  dailyClosingId: string,
  signedAmount: number,
  reason: string,
  credentials: EmployeeCredentials,
): Promise<DailyClosingCorrection> {
  return request(
    "/api/v1/cash/daily-closing/" +
      encodeURIComponent(dailyClosingId) +
      "/corrections",
    "POST",
    { signedAmount, reason, ...credentialBody(credentials) },
    window.crypto.randomUUID(),
  );
}
