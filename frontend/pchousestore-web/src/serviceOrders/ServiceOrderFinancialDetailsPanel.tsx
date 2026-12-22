import { useEffect, useState } from "react";
import {
  getServiceOrderFinancialDetails,
  type ServiceOrderFinancialDetails,
} from "./serviceOrderListApi";

type Props = {
  serviceOrderId: string;
  initialDetails?: ServiceOrderFinancialDetails;
};

export default function ServiceOrderFinancialDetailsPanel({
  serviceOrderId,
  initialDetails,
}: Props) {
  const [details, setDetails] = useState<ServiceOrderFinancialDetails | null>(
    initialDetails ?? null,
  );
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [retryVersion, setRetryVersion] = useState(0);

  useEffect(() => {
    if (initialDetails) {
      setDetails(initialDetails);
      setLoading(false);
      setError(null);
      return;
    }

    const controller = new AbortController();
    setLoading(true);
    setError(null);

    void getServiceOrderFinancialDetails(serviceOrderId, {
      signal: controller.signal,
    })
      .then(setDetails)
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Financial details could not be retrieved.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });

    return () => controller.abort();
  }, [serviceOrderId, retryVersion, initialDetails]);

  if (loading) {
    return (
      <section className="service-order-financial" aria-busy="true">
        <p>Loading financial details…</p>
      </section>
    );
  }

  if (error || !details) {
    return (
      <section className="service-order-financial">
        <p className="service-order-list-error" role="alert">
          {error ?? "Financial details are unavailable."}
        </p>
        <button
          className="secondary"
          type="button"
          onClick={() => setRetryVersion((value) => value + 1)}
        >
          Retry
        </button>
      </section>
    );
  }

  const money = (amount: number) =>
    new Intl.NumberFormat("en-IE", {
      style: "currency",
      currency: details.currencyCode,
    }).format(amount);

  return (
    <section className="service-order-financial" aria-label="Financial details">
      <div className="service-order-financial-totals">
        <div>
          <span>Order total</span>
          <strong>{money(details.total)}</strong>
        </div>
        <div>
          <span>Settled payments</span>
          <strong>{money(details.settledPaymentsTotal)}</strong>
        </div>
        <div>
          <span>Applied deposits</span>
          <strong>{money(details.appliedDepositsTotal)}</strong>
        </div>
        <div>
          <span>Settled refunds</span>
          <strong>{money(details.settledRefundsTotal)}</strong>
        </div>
        <div>
          <span>Balance due</span>
          <strong>{money(details.balanceDue)}</strong>
        </div>
      </div>

      <section aria-labelledby={`financial-transactions-${serviceOrderId}`}>
        <h4 id={`financial-transactions-${serviceOrderId}`}>Transactions</h4>
        {details.transactions.length === 0 ? (
          <p>No financial transactions recorded.</p>
        ) : (
          <ul className="service-order-financial-list">
            {details.transactions.map((transaction) => (
              <li key={transaction.id}>
                <div className="service-order-financial-entry-heading">
                  <strong>
                    {formatLabel(transaction.kind)} ·{" "}
                    {formatLabel(transaction.status)}
                  </strong>
                  <strong>{money(transaction.amountApplied)}</strong>
                </div>
                <p>
                  {formatLabel(transaction.targetKind)} ·{" "}
                  {formatDate(transaction.createdAtUtc)}
                  {transaction.settledAtUtc
                    ? ` · Settled ${formatDate(transaction.settledAtUtc)}`
                    : ""}
                </p>
                {transaction.reason && <p>Reason: {transaction.reason}</p>}
                {transaction.allocations.length > 0 && (
                  <ul className="service-order-financial-allocation-list">
                    {transaction.allocations.map((allocation) => (
                      <li key={allocation.id}>
                        <strong>
                          {formatLabel(allocation.paymentMethodCode)}
                        </strong>
                        <span>Applied: {money(allocation.amountApplied)}</span>
                        {allocation.amountTendered !== null && (
                          <span>
                            Tendered: {money(allocation.amountTendered)}
                          </span>
                        )}
                        {allocation.changeAmount !== null && (
                          <span>Change: {money(allocation.changeAmount)}</span>
                        )}
                        {allocation.cashPaidOut !== null && (
                          <span>
                            Cash paid out: {money(allocation.cashPaidOut)}
                          </span>
                        )}
                        {allocation.cardRefundedAmount !== null && (
                          <span>
                            Card refunded:{" "}
                            {money(allocation.cardRefundedAmount)}
                          </span>
                        )}
                        {allocation.providerReference && (
                          <span>Reference: {allocation.providerReference}</span>
                        )}
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            ))}
          </ul>
        )}
      </section>

      <section aria-labelledby={`financial-deposits-${serviceOrderId}`}>
        <h4 id={`financial-deposits-${serviceOrderId}`}>Deposits</h4>
        {details.deposits.length === 0 ? (
          <p>No deposits recorded.</p>
        ) : (
          <ul className="service-order-financial-list">
            {details.deposits.map((deposit) => (
              <li key={deposit.id}>
                <div className="service-order-financial-entry-heading">
                  <strong>
                    {formatLabel(deposit.purpose)} ·{" "}
                    {formatLabel(deposit.status)}
                  </strong>
                  <strong>{money(deposit.targetAmount)}</strong>
                </div>
                <dl className="service-order-financial-deposit-values">
                  <div>
                    <dt>Available held</dt>
                    <dd>{money(deposit.availableHeld)}</dd>
                  </div>
                  <div>
                    <dt>Receipts settled</dt>
                    <dd>{money(deposit.receiptsSettled)}</dd>
                  </div>
                  <div>
                    <dt>Applications</dt>
                    <dd>{money(deposit.applicationsTotal)}</dd>
                  </div>
                  <div>
                    <dt>Refunds settled</dt>
                    <dd>{money(deposit.refundsSettled)}</dd>
                  </div>
                  <div>
                    <dt>Forfeitures</dt>
                    <dd>{money(deposit.forfeituresTotal)}</dd>
                  </div>
                </dl>
              </li>
            ))}
          </ul>
        )}
      </section>
      <p className="service-order-financial-source">
        Totals and balances are supplied by the FIN-01 financial projection.
      </p>
    </section>
  );
}

function formatLabel(value: string): string {
  return value
    .toLocaleLowerCase("en-IE")
    .split("_")
    .map((part) => part.charAt(0).toLocaleUpperCase("en-IE") + part.slice(1))
    .join(" ");
}

function formatDate(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return new Intl.DateTimeFormat("en-IE", {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(date);
}
