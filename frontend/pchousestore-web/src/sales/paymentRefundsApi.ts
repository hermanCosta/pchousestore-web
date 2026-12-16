import { apiBaseUrl, getShopAccessToken } from "../auth/oidc";

export type PaymentRefundTargetKind =
  "SALE" | "SERVICE_ORDER" | "SERVICE_DEPOSIT";

export type PaymentRefundEmployeeCredentials = {
  employeeCode: string;
  password: string;
};

export type CreatePaymentRefundAllocation = {
  originalPaymentAllocationId: string;
  amountApplied: number;
};

export type SettlePaymentRefundAllocation = {
  refundAllocationId: string;
  cashPaidOut?: number | null;
  cardRefundedAmount?: number | null;
  providerReference?: string | null;
};

export type PaymentRefundAllocation = {
  id: string;
  originalPaymentAllocationId: string;
  paymentMethodCode: "CASH" | "CARD";
  amountApplied: number;
  cashPaidOut: number | null;
  cardRefundedAmount: number | null;
  providerReference: string | null;
};

export type PaymentRefund = {
  transactionId: string;
  targetKind: PaymentRefundTargetKind;
  targetId: string;
  originalTransactionId: string;
  kind: "REFUND" | "DEPOSIT_REFUND";
  status: "PENDING" | "SETTLED" | "VOIDED";
  amountApplied: number;
  currencyCode: "EUR";
  reason: string;
  createdAtUtc: string;
  settledAtUtc: string | null;
  allocations: PaymentRefundAllocation[];
};

function toNumericId(value: string, field: string): number {
  const numeric = Number(value);
  if (!Number.isSafeInteger(numeric) || numeric <= 0) {
    throw new PaymentRefundApiError(
      `${field} must be a positive safe integer.`,
      400,
      "invalid_request",
    );
  }
  return numeric;
}

export class PaymentRefundApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code: string | null = null,
  ) {
    super(message);
    this.name = "PaymentRefundApiError";
  }
}

export async function createPaymentRefund(
  targetKind: PaymentRefundTargetKind,
  targetId: string,
  originalPaymentTransactionId: string,
  allocations: CreatePaymentRefundAllocation[],
  reason: string,
  credentials: PaymentRefundEmployeeCredentials,
  idempotencyKey: string,
): Promise<PaymentRefund> {
  const token = await requireToken();
  const response = await fetch(`${apiBaseUrl}/api/v1/finance/refunds/`, {
    method: "POST",
    headers: requestHeaders(token, idempotencyKey),
    body: JSON.stringify({
      targetKind,
      targetId: toNumericId(targetId, "TargetId"),
      originalPaymentTransactionId: toNumericId(
        originalPaymentTransactionId,
        "OriginalPaymentTransactionId",
      ),
      allocations: allocations.map((allocation) => ({
        ...allocation,
        originalPaymentAllocationId: toNumericId(
          allocation.originalPaymentAllocationId,
          "OriginalPaymentAllocationId",
        ),
      })),
      reason,
      employeeCode: credentials.employeeCode,
      employeePassword: credentials.password,
    }),
  });

  if (!response.ok) {
    throw await apiError(response);
  }

  return (await response.json()) as PaymentRefund;
}

export async function settlePaymentRefund(
  refundTransactionId: string,
  allocations: SettlePaymentRefundAllocation[],
  credentials: PaymentRefundEmployeeCredentials,
  idempotencyKey: string,
): Promise<PaymentRefund> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/finance/refunds/${encodeURIComponent(refundTransactionId)}/settlement`,
    {
      method: "POST",
      headers: requestHeaders(token, idempotencyKey),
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

  return (await response.json()) as PaymentRefund;
}

export async function voidPaymentRefund(
  refundTransactionId: string,
  reason: string,
  credentials: PaymentRefundEmployeeCredentials,
  idempotencyKey: string,
): Promise<PaymentRefund> {
  const token = await requireToken();
  const response = await fetch(
    `${apiBaseUrl}/api/v1/finance/refunds/${encodeURIComponent(refundTransactionId)}/void`,
    {
      method: "POST",
      headers: requestHeaders(token, idempotencyKey),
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

  return (await response.json()) as PaymentRefund;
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

async function apiError(response: Response): Promise<PaymentRefundApiError> {
  let payload: { code?: unknown; message?: unknown } | null = null;

  try {
    payload = (await response.json()) as {
      code?: unknown;
      message?: unknown;
    };
  } catch {
    // Infrastructure errors may not include a JSON response.
  }

  return new PaymentRefundApiError(
    typeof payload?.message === "string"
      ? payload.message
      : `Payment refund request failed (HTTP ${response.status}).`,
    response.status,
    typeof payload?.code === "string" ? payload.code : null,
  );
}
