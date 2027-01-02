import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type FormEvent,
} from "react";
import {
  createPaymentRefund,
  settlePaymentRefund,
  type PaymentRefund,
} from "./paymentRefundsApi";
import {
  createStockReturn,
  inspectStockReturnLine,
  listStockReturnsForSale,
  type StockReturnDetails,
  type StockReturnDisposition,
} from "./stockReturnsApi";
import {
  cancelSale,
  createSale,
  deliverSale,
  getSaleDetails,
  listSales,
  recordSalePayment,
  releaseSaleStock,
  reserveSaleStock,
  searchSaleCatalogue,
  searchAvailableRefurbishedUnits,
  searchSaleCustomers,
  type SaleCreated,
  type SaleDetails,
  type AvailableRefurbishedUnit,
  type SaleListItem,
  type SalePaymentAllocation,
} from "./salesApi";

type Customer = {
  id: string;
  firstName: string;
  lastName: string;
  phone: string;
  phoneE164: string;
  isActive: boolean;
};

type CatalogueItem = {
  id: string;
  kind: "PRODUCT" | "SERVICE";
  name: string;
  listPrice: number;
  inventoryTrackingMode: string | null;
  isActive: boolean;
};

type DraftLine = {
  key: string;
  catalogueItem: CatalogueItem;
  quantity: number;
  refurbishedUnit: AvailableRefurbishedUnit | null;
};

const currency = new Intl.NumberFormat("en-IE", {
  style: "currency",
  currency: "EUR",
});

function refurbishedGradeDescription(gradeCode: string): string {
  switch (gradeCode.toUpperCase()) {
    case "A":
      return "Excellent cosmetic condition; minimal signs of use.";
    case "B":
      return "Good cosmetic condition; visible signs of use without functional impairment.";
    case "C":
      return "Fair cosmetic condition; pronounced wear, scratches or visible marks.";
    default:
      return "See the disclosed condition details for this unit.";
  }
}

export default function Sales() {
  const [sales, setSales] = useState<SaleListItem[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [totalPages, setTotalPages] = useState(0);
  const [page, setPage] = useState(1);
  const [refreshVersion, setRefreshVersion] = useState(0);
  const [search, setSearch] = useState("");
  const [appliedSearch, setAppliedSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [selectedSaleId, setSelectedSaleId] = useState<string | null>(null);
  const [saleDetails, setSaleDetails] = useState<SaleDetails | null>(null);
  const [detailsLoading, setDetailsLoading] = useState(false);
  const [stockBusy, setStockBusy] = useState(false);
  const [stockQuantities, setStockQuantities] = useState<
    Record<string, number>
  >({});
  const [stockEmployeeCode, setStockEmployeeCode] = useState("");
  const [stockEmployeePassword, setStockEmployeePassword] = useState("");
  const [paymentMethod, setPaymentMethod] = useState<"CASH" | "CARD">("CASH");
  const [paymentAmountApplied, setPaymentAmountApplied] = useState("");
  const [cashTendered, setCashTendered] = useState("");
  const [cashChange, setCashChange] = useState("0");
  const [cardProviderReference, setCardProviderReference] = useState("");
  const [paymentEmployeeCode, setPaymentEmployeeCode] = useState("");
  const [paymentEmployeePassword, setPaymentEmployeePassword] = useState("");
  const [paymentBusy, setPaymentBusy] = useState(false);
  const [refundAllocationId, setRefundAllocationId] = useState("");
  const [refundAmountApplied, setRefundAmountApplied] = useState("");
  const [refundReason, setRefundReason] = useState("");
  const [refundEmployeeCode, setRefundEmployeeCode] = useState("");
  const [refundEmployeePassword, setRefundEmployeePassword] = useState("");
  const [refundBusy, setRefundBusy] = useState(false);
  const [returnQuantities, setReturnQuantities] = useState<
    Record<string, number>
  >({});
  const [returnRefundTransactionId, setReturnRefundTransactionId] =
    useState("");
  const [returnNotes, setReturnNotes] = useState("");
  const [returnEmployeeCode, setReturnEmployeeCode] = useState("");
  const [returnEmployeePassword, setReturnEmployeePassword] = useState("");
  const [returnBusy, setReturnBusy] = useState(false);
  const [activeStockReturn, setActiveStockReturn] =
    useState<StockReturnDetails | null>(null);
  const [inspectionDispositions, setInspectionDispositions] = useState<
    Record<string, StockReturnDisposition>
  >({});
  const [inspectionRestockQuantities, setInspectionRestockQuantities] =
    useState<Record<string, number>>({});
  const [inspectionEmployeeCode, setInspectionEmployeeCode] = useState("");
  const [inspectionEmployeePassword, setInspectionEmployeePassword] =
    useState("");
  const [inspectionBusyLineId, setInspectionBusyLineId] = useState<
    string | null
  >(null);
  const inspectionIdempotencyKeys = useRef<
    Record<string, { identity: string; key: string }>
  >({});
  const returnIdempotencyKey = useRef<{ identity: string; key: string } | null>(
    null,
  );
  const [createdRefund, setCreatedRefund] = useState<PaymentRefund | null>(
    null,
  );
  const refundIdempotencyKey = useRef<{ identity: string; key: string } | null>(
    null,
  );
  const [settlementConfirmed, setSettlementConfirmed] = useState(false);
  const [settlementProviderReference, setSettlementProviderReference] =
    useState("");
  const [settlementEmployeeCode, setSettlementEmployeeCode] = useState("");
  const [settlementEmployeePassword, setSettlementEmployeePassword] =
    useState("");
  const [settlementBusy, setSettlementBusy] = useState(false);
  const settlementIdempotencyKey = useRef<{
    identity: string;
    key: string;
  } | null>(null);
  const paymentIdempotencyKey = useRef<{
    identity: string;
    key: string;
  } | null>(null);
  const [deliveryConfirmationOpen, setDeliveryConfirmationOpen] =
    useState(false);
  const [deliveryEmployeeCode, setDeliveryEmployeeCode] = useState("");
  const [deliveryEmployeePassword, setDeliveryEmployeePassword] = useState("");
  const [deliveryBusy, setDeliveryBusy] = useState(false);
  const deliveryIdempotencyKey = useRef<{ saleId: string; key: string } | null>(
    null,
  );
  const [cancellationConfirmationOpen, setCancellationConfirmationOpen] =
    useState(false);
  const [cancellationReason, setCancellationReason] = useState("");
  const [cancellationEmployeeCode, setCancellationEmployeeCode] = useState("");
  const [cancellationEmployeePassword, setCancellationEmployeePassword] =
    useState("");
  const [cancellationBusy, setCancellationBusy] = useState(false);
  const cancellationIdempotencyKey = useRef<{
    identity: string;
    key: string;
  } | null>(null);
  const stockIdempotencyKey = useRef<{ identity: string; key: string } | null>(
    null,
  );

  const [customerSearch, setCustomerSearch] = useState("");
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [selectedCustomer, setSelectedCustomer] = useState<Customer | null>(
    null,
  );
  const [catalogueSearch, setCatalogueSearch] = useState("");
  const [catalogueItems, setCatalogueItems] = useState<CatalogueItem[]>([]);
  const [lines, setLines] = useState<DraftLine[]>([]);
  const [availableUnits, setAvailableUnits] = useState<Record<string, AvailableRefurbishedUnit[]>>({});
  const [loadingUnitsFor, setLoadingUnitsFor] = useState<string | null>(null);
  const [employeeCode, setEmployeeCode] = useState("");
  const [employeePassword, setEmployeePassword] = useState("");
  const idempotencyKey = useRef<string | null>(null);

  const invalidateIdempotency = () => {
    idempotencyKey.current = null;
  };

  const loadSales = useCallback(async () => {
    setLoading(true);
    setError(null);

    try {
      const result = await listSales({
        search: appliedSearch,
        status: statusFilter,
        page,
        pageSize: 20,
      });
      setSales(result.items);
      setTotalCount(result.totalCount);
      setTotalPages(result.totalPages);
    } catch (cause) {
      setError(
        cause instanceof Error ? cause.message : "Sales could not be loaded.",
      );
    } finally {
      setLoading(false);
    }
  }, [page, appliedSearch, statusFilter]);

  useEffect(() => {
    void loadSales();
  }, [loadSales, refreshVersion]);

  async function toggleSaleDetails(saleId: string) {
    if (selectedSaleId === saleId) {
      setSelectedSaleId(null);
      setSaleDetails(null);
      setActiveStockReturn(null);
      setCreatedRefund(null);
      setSettlementConfirmed(false);
      setSettlementProviderReference("");
      setSettlementEmployeePassword("");
      settlementIdempotencyKey.current = null;
      setRefundAllocationId("");
      setDeliveryConfirmationOpen(false);
      setDeliveryEmployeePassword("");
      setCancellationConfirmationOpen(false);
      setCancellationEmployeePassword("");
      setCancellationReason("");
      return;
    }

    setSelectedSaleId(saleId);
    setSaleDetails(null);
    setActiveStockReturn(null);
    setCreatedRefund(null);
    setSettlementConfirmed(false);
    setSettlementProviderReference("");
    setSettlementEmployeePassword("");
    settlementIdempotencyKey.current = null;
    setRefundAllocationId("");
    setDeliveryConfirmationOpen(false);
    setDeliveryEmployeePassword("");
    setCancellationConfirmationOpen(false);
    setCancellationEmployeePassword("");
    setCancellationReason("");
    setDetailsLoading(true);
    setError(null);

    try {
      const [result, stockReturns] = await Promise.all([
        getSaleDetails(saleId),
        listStockReturnsForSale(saleId),
      ]);
      setSaleDetails(result);
      const activeReturn =
        stockReturns.find((stockReturn) =>
          stockReturn.lines.some(
            (line) => line.inspectionStatus === "PENDING_INSPECTION",
          ),
        ) ??
        stockReturns[0] ??
        null;
      setActiveStockReturn(activeReturn);
      if (activeReturn) {
        setInspectionRestockQuantities(
          Object.fromEntries(
            activeReturn.lines.map((line) => [line.id, line.quantityReceived]),
          ),
        );
      }
      setCreatedRefund(
        result.refunds.find((refund) => refund.status === "PENDING") ?? null,
      );
      setStockQuantities((current) => ({
        ...Object.fromEntries(
          result.lines.map((line) => [line.id, current[line.id] ?? 1]),
        ),
        ...current,
      }));
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Sale details could not be loaded.",
      );
    } finally {
      setDetailsLoading(false);
    }
  }

  async function changeStockReservation(
    action: "reserve" | "release",
    saleId: string,
    saleItemId: string,
    quantity: number,
  ) {
    if (stockBusy) return;

    if (!Number.isInteger(quantity) || quantity <= 0) {
      setError("Stock quantity must be a positive whole number.");
      return;
    }

    if (!stockEmployeeCode.trim() || !stockEmployeePassword) {
      setError(
        "Enter your employee code and password to authorize this stock operation.",
      );
      return;
    }

    const identity = [action, saleId, saleItemId, quantity].join(":");
    if (stockIdempotencyKey.current?.identity !== identity) {
      stockIdempotencyKey.current = {
        identity,
        key: crypto.randomUUID(),
      };
    }

    setStockBusy(true);
    setError(null);
    setNotice(null);

    try {
      const credentials = {
        employeeCode: stockEmployeeCode.trim(),
        password: stockEmployeePassword,
      };
      const key = stockIdempotencyKey.current.key;
      if (action === "reserve") {
        await reserveSaleStock(saleId, saleItemId, quantity, credentials, key);
      } else {
        await releaseSaleStock(saleId, saleItemId, quantity, credentials, key);
      }

      stockIdempotencyKey.current = null;
      setNotice(
        action === "reserve"
          ? "Stock reservation updated successfully."
          : "Stock reservation released successfully.",
      );
      const refreshed = await getSaleDetails(saleId);
      setSaleDetails(refreshed);
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The stock reservation could not be updated.",
      );
    } finally {
      setStockEmployeePassword("");
      setStockBusy(false);
    }
  }

  const invalidatePaymentIdempotency = () => {
    paymentIdempotencyKey.current = null;
  };

  async function submitSalePayment(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (paymentBusy || !saleDetails) return;

    if (saleDetails.status !== "OPEN" || saleDetails.balanceDue <= 0) {
      setError("This Sale has no outstanding balance to receive.");
      return;
    }

    const amountApplied = Number(paymentAmountApplied);
    if (
      !Number.isFinite(amountApplied) ||
      amountApplied <= 0 ||
      Number(amountApplied.toFixed(2)) !== amountApplied ||
      amountApplied > saleDetails.balanceDue
    ) {
      setError(
        "Enter a positive payment amount with at most two decimals, not exceeding the balance due.",
      );
      return;
    }

    let allocation: SalePaymentAllocation;
    if (paymentMethod === "CASH") {
      const amountTendered = Number(cashTendered);
      const changeAmount = Number(cashChange);
      if (
        !Number.isFinite(amountTendered) ||
        !Number.isFinite(changeAmount) ||
        amountTendered < amountApplied ||
        changeAmount < 0 ||
        Number((amountTendered - changeAmount).toFixed(2)) !== amountApplied ||
        Number(amountTendered.toFixed(2)) !== amountTendered ||
        Number(changeAmount.toFixed(2)) !== changeAmount
      ) {
        setError("Cash received minus change must equal the amount applied.");
        return;
      }
      allocation = {
        paymentMethodCode: "CASH",
        amountApplied,
        amountTendered,
        changeAmount,
      };
    } else {
      if (!cardProviderReference.trim()) {
        setError(
          "Enter the terminal approval reference after the card terminal approves the payment.",
        );
        return;
      }
      allocation = {
        paymentMethodCode: "CARD",
        amountApplied,
        providerReference: cardProviderReference.trim(),
      };
    }

    if (!paymentEmployeeCode.trim() || !paymentEmployeePassword) {
      setError(
        "Enter your employee code and password to authorize this payment.",
      );
      return;
    }

    const identity = JSON.stringify([saleDetails.id, allocation]);
    if (paymentIdempotencyKey.current?.identity !== identity) {
      paymentIdempotencyKey.current = {
        identity,
        key: crypto.randomUUID(),
      };
    }

    setPaymentBusy(true);
    setError(null);
    setNotice(null);
    try {
      const receipt = await recordSalePayment(
        saleDetails.id,
        [allocation],
        {
          employeeCode: paymentEmployeeCode.trim(),
          password: paymentEmployeePassword,
        },
        paymentIdempotencyKey.current.key,
      );
      const refreshed = await getSaleDetails(saleDetails.id);
      setSaleDetails(refreshed);
      setCreatedRefund(
        refreshed.refunds.find((refund) => refund.status === "PENDING") ?? null,
      );
      paymentIdempotencyKey.current = null;
      setPaymentAmountApplied("");
      setCashTendered("");
      setCashChange("0");
      setCardProviderReference("");
      setNotice(
        receipt.balanceDue === 0
          ? `Payment recorded. Sale #${saleDetails.id} is fully settled and awaiting delivery.`
          : `Payment recorded. Remaining balance: ${currency.format(receipt.balanceDue)}.`,
      );
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The Sale payment could not be recorded.",
      );
    } finally {
      setPaymentEmployeePassword("");
      setPaymentBusy(false);
    }
  }

  const settledSaleRefunds = useMemo(
    () =>
      saleDetails?.refunds.filter(
        (refund) =>
          refund.targetKind === "SALE" &&
          refund.targetId === saleDetails.id &&
          refund.status === "SETTLED",
      ) ?? [],
    [saleDetails],
  );

  async function submitPhysicalSaleReturn(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (returnBusy || !saleDetails) return;

    const selectedLines = saleDetails.lines
      .filter((line) => line.itemKind === "PRODUCT" && line.refurbishedUnitId === null)
      .map((line) => ({
        sourceItemId: line.id,
        quantity: returnQuantities[line.id] ?? 0,
      }))
      .filter((line) => line.quantity > 0);

    if (
      selectedLines.length === 0 ||
      selectedLines.some(
        (line) => !Number.isInteger(line.quantity) || line.quantity <= 0,
      )
    ) {
      setError(
        "Select at least one Product line with a positive whole return quantity.",
      );
      return;
    }

    const selectedRefund =
      settledSaleRefunds.find(
        (refund) => refund.transactionId === returnRefundTransactionId,
      ) ?? settledSaleRefunds[0];
    if (saleDetails.status !== "CANCELLED" && !selectedRefund) {
      setError(
        "A settled refund is required before registering this physical return.",
      );
      return;
    }

    if (!returnEmployeeCode.trim() || !returnEmployeePassword) {
      setError(
        "Enter your employee code and password to authorize the physical return.",
      );
      return;
    }

    const identity = JSON.stringify([
      saleDetails.id,
      selectedRefund?.transactionId ?? null,
      selectedLines,
      returnNotes.trim(),
    ]);
    if (returnIdempotencyKey.current?.identity !== identity) {
      returnIdempotencyKey.current = {
        identity,
        key: crypto.randomUUID(),
      };
    }

    setReturnBusy(true);
    setError(null);
    setNotice(null);
    try {
      const result = await createStockReturn(
        {
          saleId: saleDetails.id,
          refundPaymentTransactionId: selectedRefund?.transactionId ?? null,
          lines: selectedLines,
          notes: returnNotes.trim() || null,
        },
        {
          employeeCode: returnEmployeeCode.trim(),
          password: returnEmployeePassword,
        },
        returnIdempotencyKey.current.key,
      );
      returnIdempotencyKey.current = null;
      const createdDetails: StockReturnDetails = {
        ...result,
        notes: returnNotes.trim() || null,
        lines: result.lines.map((line) => ({
          ...line,
          disposition: null,
          inspectedByEmployeeId: null,
          inspectedAtUtc: null,
          notes: null,
        })),
      };
      setActiveStockReturn(createdDetails);
      setInspectionDispositions({});
      setInspectionRestockQuantities(
        Object.fromEntries(
          createdDetails.lines.map((line) => [line.id, line.quantityReceived]),
        ),
      );
      inspectionIdempotencyKeys.current = {};
      try {
        const stockReturns = await listStockReturnsForSale(saleDetails.id);
        const latestReturn =
          stockReturns.find((stockReturn) =>
            stockReturn.lines.some(
              (line) => line.inspectionStatus === "PENDING_INSPECTION",
            ),
          ) ?? stockReturns.find((stockReturn) => stockReturn.id === result.id);
        if (latestReturn) {
          setActiveStockReturn(latestReturn);
          setInspectionRestockQuantities(
            Object.fromEntries(
              latestReturn.lines.map((line) => [
                line.id,
                line.quantityReceived,
              ]),
            ),
          );
        }
      } catch {
        // Keep the creation response visible if the follow-up read is temporarily unavailable.
      }
      setReturnNotes("");
      setReturnEmployeePassword("");
      setReturnQuantities({});
      setNotice(
        `Physical return #${result.id} received. Returned items are pending inspection and have not increased sellable stock.`,
      );
      const refreshed = await getSaleDetails(saleDetails.id);
      setSaleDetails(refreshed);
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The physical Sale return could not be registered.",
      );
    } finally {
      setReturnEmployeePassword("");
      setReturnBusy(false);
    }
  }

  async function inspectReceivedStockReturnLine(
    lineId: string,
    quantityReceived: number,
  ) {
    if (!activeStockReturn || inspectionBusyLineId) return;
    const disposition = inspectionDispositions[lineId] ?? "RESTOCK";
    const restockQuantity =
      inspectionRestockQuantities[lineId] ?? quantityReceived;
    if (
      disposition === "RESTOCK" &&
      (!Number.isInteger(restockQuantity) ||
        restockQuantity <= 0 ||
        restockQuantity > quantityReceived)
    ) {
      setError(
        "Restock quantity must be a positive whole number not exceeding the received quantity.",
      );
      return;
    }
    if (!inspectionEmployeeCode.trim() || !inspectionEmployeePassword) {
      setError(
        "Enter your employee code and password to authorize this inspection.",
      );
      return;
    }
    const identity = JSON.stringify([
      activeStockReturn.id,
      lineId,
      disposition,
      disposition === "RESTOCK" ? restockQuantity : null,
    ]);
    if (inspectionIdempotencyKeys.current[lineId]?.identity !== identity) {
      inspectionIdempotencyKeys.current[lineId] = {
        identity,
        key: crypto.randomUUID(),
      };
    }
    setInspectionBusyLineId(lineId);
    setError(null);
    setNotice(null);
    try {
      const result = await inspectStockReturnLine(
        activeStockReturn.id,
        lineId,
        disposition,
        {
          employeeCode: inspectionEmployeeCode.trim(),
          password: inspectionEmployeePassword,
        },
        inspectionIdempotencyKeys.current[lineId]!.key,
        disposition === "RESTOCK" ? restockQuantity : undefined,
      );
      try {
        const refreshedReturns = await listStockReturnsForSale(
          activeStockReturn.saleId!,
        );
        const refreshedReturn =
          refreshedReturns.find((stockReturn) =>
            stockReturn.lines.some(
              (line) => line.inspectionStatus === "PENDING_INSPECTION",
            ),
          ) ??
          refreshedReturns.find(
            (stockReturn) => stockReturn.id === activeStockReturn.id,
          ) ??
          null;
        setActiveStockReturn(refreshedReturn);
        if (refreshedReturn) {
          setInspectionRestockQuantities((current) => ({
            ...current,
            ...Object.fromEntries(
              refreshedReturn.lines.map((line) => [
                line.id,
                current[line.id] ?? line.quantityReceived,
              ]),
            ),
          }));
        }
      } catch {
        setActiveStockReturn((current) => {
          if (!current) return current;
          const inspectedLines = current.lines.map((line) =>
            line.id === lineId
              ? {
                  ...line,
                  inspectionStatus: result.inspectionStatus,
                  disposition,
                }
              : line,
          );
          if (
            result.pendingRemainderLineId &&
            disposition === "RESTOCK" &&
            restockQuantity < quantityReceived
          ) {
            const sourceLine = current.lines.find((line) => line.id === lineId);
            inspectedLines.push({
              id: result.pendingRemainderLineId,
              sourceItemId: sourceLine?.sourceItemId ?? "",
              productCatalogItemId: sourceLine?.productCatalogItemId ?? "",
              quantityReceived: quantityReceived - restockQuantity,
              inspectionStatus: "PENDING_INSPECTION",
              disposition: null,
              inspectedByEmployeeId: null,
              inspectedAtUtc: null,
              notes: null,
            });
          }
          return { ...current, lines: inspectedLines };
        });
        if (
          result.pendingRemainderLineId &&
          disposition === "RESTOCK" &&
          restockQuantity < quantityReceived
        ) {
          setInspectionRestockQuantities((current) => ({
            ...current,
            [result.pendingRemainderLineId!]:
              quantityReceived - restockQuantity,
          }));
        }
      }
      setNotice(
        disposition === "RESTOCK"
          ? `Return line inspected. ${restockQuantity} unit(s) restocked; any remainder remains pending inspection.`
          : `Return line inspected and marked ${disposition.toLowerCase()}.`,
      );
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The returned stock line could not be inspected.",
      );
    } finally {
      setInspectionEmployeePassword("");
      setInspectionBusyLineId(null);
    }
  }

  async function submitSaleRefund(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (refundBusy || !saleDetails) return;

    const selected =
      refundableAllocations.find(
        (item) => item.allocation.id === refundAllocationId,
      ) ?? refundableAllocations[0];
    if (!selected) {
      setError("There are no refundable payment allocations for this Sale.");
      return;
    }

    const amountApplied = Number(refundAmountApplied);
    if (
      !Number.isFinite(amountApplied) ||
      amountApplied <= 0 ||
      Number(amountApplied.toFixed(2)) !== amountApplied ||
      amountApplied > selected.allocation.refundableAmountRemaining
    ) {
      setError(
        "Enter a positive refund amount with at most two decimals, not exceeding the refundable allocation balance.",
      );
      return;
    }

    const reason = refundReason.trim();
    if (reason.length < 3 || reason.length > 2000) {
      setError("Enter a refund reason between 3 and 2,000 characters.");
      return;
    }
    if (!refundEmployeeCode.trim() || !refundEmployeePassword) {
      setError(
        "Enter fresh manager or administrator credentials to authorize this refund.",
      );
      return;
    }

    const identity = JSON.stringify([
      saleDetails.id,
      selected.paymentId,
      selected.allocation.id,
      amountApplied,
      reason,
    ]);
    if (refundIdempotencyKey.current?.identity !== identity) {
      refundIdempotencyKey.current = {
        identity,
        key: crypto.randomUUID(),
      };
    }

    setRefundBusy(true);
    setError(null);
    setNotice(null);
    try {
      const refund = await createPaymentRefund(
        "SALE",
        saleDetails.id,
        selected.paymentId,
        [
          {
            originalPaymentAllocationId: selected.allocation.id,
            amountApplied,
          },
        ],
        reason,
        {
          employeeCode: refundEmployeeCode.trim(),
          password: refundEmployeePassword,
        },
        refundIdempotencyKey.current.key,
      );
      setCreatedRefund(refund);
      refundIdempotencyKey.current = null;
      setRefundAmountApplied("");
      setRefundReason("");
      setNotice(
        `Refund request #${refund.transactionId} created and awaiting settlement.`,
      );
      try {
        const refreshed = await getSaleDetails(saleDetails.id);
        setSaleDetails(refreshed);
        setCreatedRefund(
          refreshed.refunds.find(
            (item) => item.transactionId === refund.transactionId,
          ) ?? refund,
        );
      } catch {
        setError(
          "The refund request was created, but Sale details could not be refreshed.",
        );
      }
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The Sale refund request could not be created.",
      );
    } finally {
      setRefundEmployeePassword("");
      setRefundBusy(false);
    }
  }

  async function submitSaleRefundSettlement(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const refundBeingSettled = createdRefund;
    if (
      settlementBusy ||
      !refundBeingSettled ||
      refundBeingSettled.status !== "PENDING"
    )
      return;
    if (!refundBeingSettled.allocations.length) {
      setError(
        "Refund settlement allocations are unavailable. Refresh the Sale details before retrying.",
      );
      return;
    }
    if (!settlementConfirmed) {
      setError(
        "Confirm that the external cash payout or card-terminal refund has been completed.",
      );
      return;
    }
    const hasCardAllocation = refundBeingSettled.allocations.some(
      (allocation) => allocation.paymentMethodCode === "CARD",
    );
    const providerReference = settlementProviderReference.trim();
    if (hasCardAllocation && !providerReference) {
      setError("Enter the card terminal refund approval reference.");
      return;
    }
    if (!settlementEmployeeCode.trim() || !settlementEmployeePassword) {
      setError(
        "Enter fresh manager or administrator credentials to settle this refund.",
      );
      return;
    }
    const allocations = refundBeingSettled.allocations.map((allocation) => ({
      refundAllocationId: allocation.id,
      cashPaidOut:
        allocation.paymentMethodCode === "CASH"
          ? allocation.amountApplied
          : null,
      cardRefundedAmount:
        allocation.paymentMethodCode === "CARD"
          ? allocation.amountApplied
          : null,
      providerReference:
        allocation.paymentMethodCode === "CARD" ? providerReference : null,
    }));
    const identity = JSON.stringify([
      refundBeingSettled.transactionId,
      allocations,
    ]);
    if (settlementIdempotencyKey.current?.identity !== identity) {
      settlementIdempotencyKey.current = { identity, key: crypto.randomUUID() };
    }
    setSettlementBusy(true);
    setError(null);
    setNotice(null);
    try {
      const settled = await settlePaymentRefund(
        refundBeingSettled.transactionId,
        allocations,
        {
          employeeCode: settlementEmployeeCode.trim(),
          password: settlementEmployeePassword,
        },
        settlementIdempotencyKey.current.key,
      );
      settlementIdempotencyKey.current = null;
      setSettlementConfirmed(false);
      setSettlementProviderReference("");
      setNotice(`Refund #${settled.transactionId} settled successfully.`);
      try {
        const refreshed = await getSaleDetails(refundBeingSettled.targetId);
        setSaleDetails(refreshed);
        setCreatedRefund(settled);
      } catch {
        setError(
          "The refund was settled, but Sale details could not be refreshed.",
        );
      }
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The refund could not be settled.",
      );
    } finally {
      setSettlementEmployeePassword("");
      setSettlementBusy(false);
    }
  }

  async function submitSaleCancellation(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (cancellationBusy || !saleDetails) return;

    if (saleDetails.status !== "OPEN" || saleDetails.amountPaid > 0) {
      setError("Only an unpaid OPEN Sale can be cancelled.");
      return;
    }
    const reason = cancellationReason.trim();
    if (reason.length < 3 || reason.length > 500) {
      setError("Enter a cancellation reason between 3 and 500 characters.");
      return;
    }
    if (!cancellationEmployeeCode.trim() || !cancellationEmployeePassword) {
      setError(
        "Enter your employee code and password to confirm cancellation.",
      );
      return;
    }

    const identity = JSON.stringify([saleDetails.id, reason]);
    if (cancellationIdempotencyKey.current?.identity !== identity) {
      cancellationIdempotencyKey.current = {
        identity,
        key: crypto.randomUUID(),
      };
    }

    setCancellationBusy(true);
    setError(null);
    setNotice(null);
    try {
      const receipt = await cancelSale(
        saleDetails.id,
        reason,
        {
          employeeCode: cancellationEmployeeCode.trim(),
          password: cancellationEmployeePassword,
        },
        cancellationIdempotencyKey.current.key,
      );
      setRefreshVersion((current) => current + 1);
      const refreshed = await getSaleDetails(saleDetails.id);
      setSaleDetails(refreshed);
      cancellationIdempotencyKey.current = null;
      setCancellationConfirmationOpen(false);
      setNotice(
        `Sale #${receipt.saleId} cancelled by ${receipt.employeeNameSnapshot} at ${new Intl.DateTimeFormat(
          "en-IE",
          { dateStyle: "medium", timeStyle: "short" },
        ).format(new Date(receipt.cancelledAtUtc))}.`,
      );
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The Sale could not be cancelled.",
      );
    } finally {
      setCancellationEmployeePassword("");
      setCancellationBusy(false);
    }
  }

  async function submitSaleDelivery(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (deliveryBusy || !saleDetails) return;

    const hasProductItems = saleDetails.lines.some(
      (line) => line.itemKind === "PRODUCT",
    );
    if (
      saleDetails.status !== "OPEN" ||
      saleDetails.balanceDue !== 0 ||
      (saleDetails.amountPaid === 0 && hasProductItems)
    ) {
      setError(
        "Only a fully settled OPEN Sale with consumed Product stock can be delivered.",
      );
      return;
    }
    if (!deliveryEmployeeCode.trim() || !deliveryEmployeePassword) {
      setError("Enter your employee code and password to confirm delivery.");
      return;
    }

    if (deliveryIdempotencyKey.current?.saleId !== saleDetails.id) {
      deliveryIdempotencyKey.current = {
        saleId: saleDetails.id,
        key: crypto.randomUUID(),
      };
    }

    setDeliveryBusy(true);
    setError(null);
    setNotice(null);
    try {
      const receipt = await deliverSale(
        saleDetails.id,
        {
          employeeCode: deliveryEmployeeCode.trim(),
          password: deliveryEmployeePassword,
        },
        deliveryIdempotencyKey.current.key,
      );
      setRefreshVersion((current) => current + 1);
      const refreshed = await getSaleDetails(saleDetails.id);
      setSaleDetails(refreshed);
      deliveryIdempotencyKey.current = null;
      setDeliveryConfirmationOpen(false);
      setNotice(
        `Sale #${receipt.saleId} delivered by ${receipt.employeeNameSnapshot} at ${new Intl.DateTimeFormat(
          "en-IE",
          { dateStyle: "medium", timeStyle: "short" },
        ).format(new Date(receipt.deliveredAtUtc))}.`,
      );
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The Sale could not be marked as delivered.",
      );
    } finally {
      setDeliveryEmployeePassword("");
      setDeliveryBusy(false);
    }
  }

  async function loadCustomers(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    try {
      const result = await searchSaleCustomers(customerSearch.trim());
      setCustomers(result.items.filter((customer) => customer.isActive));
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Customers could not be searched.",
      );
    }
  }

  async function loadCatalogue(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    try {
      const result = await searchSaleCatalogue(catalogueSearch.trim());
      setCatalogueItems(result.items.filter((item) => item.isActive));
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "Catalogue could not be searched.",
      );
    }
  }

  function addLine(item: CatalogueItem) {
    invalidateIdempotency();
    setLines((current) => {
      const isSerializedProduct =
        item.kind === "PRODUCT" && item.inventoryTrackingMode === "SERIALIZED_UNIT";
      if (isSerializedProduct) {
        return [
          ...current,
          {
            key: crypto.randomUUID(),
            catalogueItem: item,
            quantity: 1,
            refurbishedUnit: null,
          },
        ];
      }

      const existing = current.find((line) => line.catalogueItem.id === item.id);
      if (existing) {
        return current.map((line) =>
          line.catalogueItem.id === item.id
            ? { ...line, quantity: line.quantity + 1 }
            : line,
        );
      }

      return [
        ...current,
        {
          key: crypto.randomUUID(),
          catalogueItem: item,
          quantity: 1,
          refurbishedUnit: null,
        },
      ];
    });
  }

  async function loadAvailableUnits(item: CatalogueItem) {
    setLoadingUnitsFor(item.id);
    setError(null);
    try {
      const result = await searchAvailableRefurbishedUnits(item.id);
      setAvailableUnits((current) => ({ ...current, [item.id]: result }));
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Available refurbished units could not be loaded.");
    } finally {
      setLoadingUnitsFor(null);
    }
  }

  function selectRefurbishedUnit(lineKey: string, itemId: string, unitId: string) {
    const unit =
      (availableUnits[itemId] ?? []).find((candidate) => candidate.id === unitId) ??
      null;
    if (
      unit &&
      lines.some(
        (line) => line.key !== lineKey && line.refurbishedUnit?.id === unit.id,
      )
    ) {
      setError("That physical unit is already selected on another Sale line.");
      return;
    }

    invalidateIdempotency();
    setLines((current) =>
      current.map((line) =>
        line.key === lineKey
          ? { ...line, quantity: 1, refurbishedUnit: unit }
          : line,
      ),
    );
  }

  function updateQuantity(lineKey: string, quantity: number) {
    invalidateIdempotency();
    setLines((current) =>
      current.map((line) =>
        line.key === lineKey ? { ...line, quantity } : line,
      ),
    );
  }

  function removeLine(lineKey: string) {
    invalidateIdempotency();
    setLines((current) =>
      current.filter((line) => line.key !== lineKey),
    );
  }

  const total = useMemo(
    () =>
      lines.reduce(
        (sum, line) => sum + (line.refurbishedUnit?.salePrice ?? line.catalogueItem.listPrice) * line.quantity,
        0,
      ),
    [lines],
  );

  const refundableAllocations = useMemo(
    () =>
      saleDetails?.payments.flatMap((payment) =>
        payment.allocations
          .filter((allocation) => allocation.refundableAmountRemaining > 0)
          .map((allocation) => ({ paymentId: payment.id, allocation })),
      ) ?? [],
    [saleDetails],
  );

  async function submitSale(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    if (busy) return;

    if (!selectedCustomer) {
      setError("Select a customer before creating the Sale.");
      return;
    }

    if (
      lines.length === 0 ||
      lines.some(
        (line) => !Number.isInteger(line.quantity) || line.quantity <= 0,
      )
    ) {
      setError("Add at least one line with a positive whole-number quantity.");
      return;
    }

    const serializedLines = lines.filter(
      (line) =>
        line.catalogueItem.kind === "PRODUCT" &&
        line.catalogueItem.inventoryTrackingMode === "SERIALIZED_UNIT",
    );
    if (
      serializedLines.some(
        (line) => line.quantity !== 1 || line.refurbishedUnit === null,
      )
    ) {
      setError(
        "Select one exact available physical unit for every serialized Product line.",
      );
      return;
    }
    const selectedUnitIds = serializedLines.map(
      (line) => line.refurbishedUnit!.id,
    );
    if (new Set(selectedUnitIds).size !== selectedUnitIds.length) {
      setError("Each physical refurbished unit can only be selected once per Sale.");
      return;
    }

    if (!employeeCode.trim() || !employeePassword) {
      setError(
        "Enter your employee code and password to authorize this operation.",
      );
      return;
    }

    idempotencyKey.current ??= crypto.randomUUID();
    setBusy(true);
    setError(null);
    setNotice(null);

    try {
      const result: SaleCreated = await createSale(
        selectedCustomer.id,
        lines.map((line) => ({
          catalogueItemId: line.catalogueItem.id,
          quantity: line.quantity,
          refurbishedUnitId: line.refurbishedUnit?.id ?? null,
        })),
        {
          employeeCode: employeeCode.trim(),
          password: employeePassword,
        },
        idempotencyKey.current,
      );

      setNotice(
        [
          `Sale #${result.id} created successfully.`,
          `Total: ${currency.format(result.total)}.`,
        ].join(" "),
      );
      void toggleSaleDetails(result.id);
      idempotencyKey.current = null;
      setSelectedCustomer(null);
      setCustomerSearch("");
      setCustomers([]);
      setCatalogueSearch("");
      setCatalogueItems([]);
      setLines([]);
      setEmployeeCode("");
      setEmployeePassword("");
      setPage(1);
      setAppliedSearch("");
      setSearch("");
      setRefreshVersion((value) => value + 1);
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The Sale could not be created.",
      );
    } finally {
      setEmployeePassword("");
      setBusy(false);
    }
  }

  return (
    <section className="sales-workspace" aria-label="Sales workspace">
      <section className="sales-panel">
        <div className="sales-panel-heading">
          <div>
            <h2>Sales</h2>
            <p>Review common sales recorded for the active Shop.</p>
          </div>
          <span className="sales-count">{totalCount} records</span>
        </div>

        <form
          className="sales-toolbar"
          onSubmit={(event) => {
            event.preventDefault();
            setPage(1);
            setAppliedSearch(search.trim());
          }}
        >
          <label className="auth-field">
            Search
            <input
              value={search}
              onChange={(event) => setSearch(event.target.value)}
              placeholder="Sale number, customer or phone"
            />
          </label>
          <label className="auth-field">
            Status
            <select
              value={statusFilter}
              onChange={(event) => {
                setStatusFilter(event.target.value);
                setPage(1);
              }}
            >
              <option value="">All statuses</option>
              <option value="OPEN">Open</option>
              <option value="DELIVERED">Delivered</option>
              <option value="CANCELLED">Cancelled</option>
            </select>
          </label>
          <button type="submit" disabled={loading}>
            Search sales
          </button>
        </form>

        {loading ? (
          <p className="form-help" role="status">
            Loading sales…
          </p>
        ) : sales.length === 0 ? (
          <p className="form-help">No sales found for this Shop.</p>
        ) : (
          <div className="sales-table-wrap">
            <table className="sales-table">
              <thead>
                <tr>
                  <th>Sale</th>
                  <th>Customer</th>
                  <th>Created</th>
                  <th>Lines</th>
                  <th>Status</th>
                  <th>Total</th>
                  <th>Details</th>
                </tr>
              </thead>
              <tbody>
                {sales.map((sale) => {
                  const statusClassName = [
                    "sales-status",
                    `sales-status-${sale.status.toLowerCase()}`,
                  ].join(" ");

                  return (
                    <tr key={sale.id}>
                      <td>#{sale.id}</td>
                      <td>
                        <strong>{sale.customerName}</strong>
                        <span>{sale.customerPhone}</span>
                      </td>
                      <td>
                        {new Date(sale.createdAtUtc).toLocaleString("en-IE")}
                      </td>
                      <td>{sale.lineCount}</td>
                      <td>
                        <span className={statusClassName}>{sale.status}</span>
                      </td>
                      <td>{currency.format(sale.total)}</td>
                      <td>
                        <button
                          type="button"
                          className="secondary"
                          onClick={() => void toggleSaleDetails(sale.id)}
                        >
                          {selectedSaleId === sale.id
                            ? "Hide details"
                            : "View details"}
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}

        {selectedSaleId && (
          <section
            className="sales-detail"
            aria-label={`Sale ${selectedSaleId} details`}
          >
            <div className="sales-panel-heading">
              <div>
                <h3>Sale #{selectedSaleId}</h3>
                <p>
                  {saleDetails
                    ? `${saleDetails.customerName} · ${saleDetails.status} · ${currency.format(saleDetails.total)}`
                    : "Loading Sale details…"}
                </p>
              </div>
            </div>

            {detailsLoading ? (
              <p className="form-help" role="status">
                Loading Sale details…
              </p>
            ) : saleDetails ? (
              <>
                <div
                  className="sales-financial-summary"
                  aria-label="Sale balance"
                >
                  <div>
                    <span>Total</span>
                    <strong>{currency.format(saleDetails.total)}</strong>
                  </div>
                  <div>
                    <span>Paid</span>
                    <strong>{currency.format(saleDetails.amountPaid)}</strong>
                  </div>
                  <div>
                    <span>Balance due</span>
                    <strong>{currency.format(saleDetails.balanceDue)}</strong>
                  </div>
                </div>

                {saleDetails.payments.length > 0 && (
                  <section
                    className="sales-payment-history"
                    aria-label="Payment history"
                  >
                    <h4>Payment history</h4>
                    {saleDetails.payments.map((payment) => (
                      <article
                        className="sales-payment-record"
                        key={payment.id}
                      >
                        <div>
                          <strong>Payment #{payment.id}</strong>
                          <span>
                            {new Intl.DateTimeFormat("en-IE", {
                              dateStyle: "medium",
                              timeStyle: "short",
                            }).format(new Date(payment.settledAtUtc))}
                          </span>
                        </div>
                        <strong>
                          {currency.format(payment.amountApplied)}
                        </strong>
                        <ul>
                          {payment.allocations.map((allocation) => (
                            <li key={allocation.id}>
                              {allocation.paymentMethodCode} ·{" "}
                              {currency.format(allocation.amountApplied)} ·{" "}
                              Refundable:{" "}
                              {currency.format(
                                allocation.refundableAmountRemaining,
                              )}
                              {allocation.providerReference
                                ? " · Ref: " + allocation.providerReference
                                : ""}
                            </li>
                          ))}
                        </ul>
                      </article>
                    ))}
                  </section>
                )}

                {saleDetails.refunds.length > 0 && (
                  <section
                    className="sales-payment-history"
                    aria-label="Refund history"
                  >
                    <h4>Refund history</h4>
                    {saleDetails.refunds.map((refund) => (
                      <article
                        className="sales-payment-record"
                        key={refund.transactionId}
                      >
                        <div>
                          <strong>Refund #{refund.transactionId}</strong>
                          <span>
                            {refund.status} ·{" "}
                            {new Date(refund.createdAtUtc).toLocaleString(
                              "en-IE",
                            )}
                          </span>
                        </div>
                        <strong>{currency.format(refund.amountApplied)}</strong>
                        <p>{refund.reason}</p>
                        <ul>
                          {refund.allocations.map((allocation) => (
                            <li key={allocation.id}>
                              {allocation.paymentMethodCode} ·{" "}
                              {currency.format(allocation.amountApplied)}
                              {allocation.cashPaidOut !== null
                                ? ` · Paid out: ${currency.format(allocation.cashPaidOut)}`
                                : ""}
                              {allocation.cardRefundedAmount !== null
                                ? ` · Card refunded: ${currency.format(allocation.cardRefundedAmount)}`
                                : ""}
                              {allocation.providerReference
                                ? ` · Ref: ${allocation.providerReference}`
                                : ""}
                            </li>
                          ))}
                        </ul>
                        {refund.status === "PENDING" && (
                          <button
                            type="button"
                            className="secondary"
                            onClick={() => {
                              setCreatedRefund(refund);
                              setSettlementConfirmed(false);
                              setSettlementProviderReference("");
                              setSettlementEmployeePassword("");
                              settlementIdempotencyKey.current = null;
                            }}
                          >
                            Settle refund #{refund.transactionId}
                          </button>
                        )}
                      </article>
                    ))}
                  </section>
                )}

                {createdRefund?.status === "PENDING" && (
                  <section
                    className="sales-payment-history"
                    aria-label="Settle pending refund"
                  >
                    <h4>Settle refund #{createdRefund.transactionId}</h4>
                    <p className="form-help">
                      Complete the cash payout or card-terminal refund first.
                      Settlement records the completed external refund; it does
                      not initiate a payment.
                    </p>
                    <form onSubmit={submitSaleRefundSettlement}>
                      {createdRefund.allocations.some(
                        (allocation) => allocation.paymentMethodCode === "CARD",
                      ) && (
                        <label className="auth-field">
                          Card terminal refund approval reference
                          <input
                            value={settlementProviderReference}
                            onChange={(event) => {
                              settlementIdempotencyKey.current = null;
                              setSettlementProviderReference(
                                event.target.value,
                              );
                            }}
                            required
                          />
                        </label>
                      )}
                      <div className="sales-employee-challenge">
                        <label className="auth-field">
                          Manager or administrator code for settlement
                          <input
                            autoComplete="username"
                            value={settlementEmployeeCode}
                            onChange={(event) =>
                              setSettlementEmployeeCode(event.target.value)
                            }
                            required
                          />
                        </label>
                        <label className="auth-field">
                          Manager or administrator password for settlement
                          <input
                            type="password"
                            autoComplete="current-password"
                            value={settlementEmployeePassword}
                            onChange={(event) =>
                              setSettlementEmployeePassword(event.target.value)
                            }
                            required
                          />
                        </label>
                      </div>
                      <label className="auth-field">
                        <input
                          type="checkbox"
                          checked={settlementConfirmed}
                          onChange={(event) =>
                            setSettlementConfirmed(event.target.checked)
                          }
                          required
                        />
                        {createdRefund.allocations.some(
                          (allocation) =>
                            allocation.paymentMethodCode === "CARD",
                        )
                          ? "I confirm the card terminal refund has been approved and completed."
                          : "I confirm the cash refund has been paid out to the customer."}
                      </label>
                      <button
                        type="submit"
                        disabled={settlementBusy || !settlementConfirmed}
                      >
                        {settlementBusy
                          ? "Settling refund…"
                          : "Confirm refund settlement"}
                      </button>
                    </form>
                  </section>
                )}
                {createdRefund?.status === "SETTLED" && (
                  <p className="auth-notice" role="status">
                    Refund #{createdRefund.transactionId} is settled.
                  </p>
                )}

                {refundableAllocations.length > 0 && (
                  <section
                    className="sales-payment-history"
                    aria-label="Request a refund"
                  >
                    <h4>Request a refund</h4>
                    <form onSubmit={submitSaleRefund}>
                      <div className="sales-form-grid">
                        <label className="auth-field">
                          Original payment allocation
                          <select
                            value={
                              refundableAllocations.some(
                                (item) =>
                                  item.allocation.id === refundAllocationId,
                              )
                                ? refundAllocationId
                                : refundableAllocations[0]!.allocation.id
                            }
                            onChange={(event) => {
                              refundIdempotencyKey.current = null;
                              setRefundAllocationId(event.target.value);
                            }}
                            required
                          >
                            {refundableAllocations.map((item) => (
                              <option
                                key={item.allocation.id}
                                value={item.allocation.id}
                              >
                                Payment #{item.paymentId} ·{" "}
                                {item.allocation.paymentMethodCode} · Refundable{" "}
                                {currency.format(
                                  item.allocation.refundableAmountRemaining,
                                )}
                              </option>
                            ))}
                          </select>
                        </label>
                        <label className="auth-field">
                          Refund amount (€)
                          <input
                            type="number"
                            min="0.01"
                            step="0.01"
                            max={
                              (
                                refundableAllocations.find(
                                  (item) =>
                                    item.allocation.id === refundAllocationId,
                                ) ?? refundableAllocations[0]
                              )?.allocation.refundableAmountRemaining
                            }
                            value={refundAmountApplied}
                            onChange={(event) => {
                              refundIdempotencyKey.current = null;
                              setRefundAmountApplied(event.target.value);
                            }}
                            required
                          />
                        </label>
                        <label className="auth-field">
                          Refund reason
                          <input
                            value={refundReason}
                            onChange={(event) => {
                              refundIdempotencyKey.current = null;
                              setRefundReason(event.target.value);
                            }}
                            minLength={3}
                            maxLength={2000}
                            required
                          />
                        </label>
                      </div>
                      <p className="form-help">
                        This creates a pending refund request. The cash payout
                        or card-terminal refund must be confirmed separately.
                        Fresh MANAGER or ADMIN credentials are required.
                      </p>
                      <div className="sales-employee-challenge">
                        <label className="auth-field">
                          Manager or administrator code
                          <input
                            autoComplete="username"
                            value={refundEmployeeCode}
                            onChange={(event) =>
                              setRefundEmployeeCode(event.target.value)
                            }
                            required
                          />
                        </label>
                        <label className="auth-field">
                          Manager or administrator password
                          <input
                            type="password"
                            autoComplete="current-password"
                            value={refundEmployeePassword}
                            onChange={(event) =>
                              setRefundEmployeePassword(event.target.value)
                            }
                            required
                          />
                        </label>
                      </div>
                      <button type="submit" disabled={refundBusy}>
                        {refundBusy
                          ? "Creating refund request…"
                          : "Create refund request"}
                      </button>
                    </form>
                  </section>
                )}

                {(saleDetails.status === "CANCELLED" ||
                  settledSaleRefunds.length > 0) &&
                  saleDetails.lines.some(
                    (line) => line.itemKind === "PRODUCT",
                  ) && (
                    <section
                      className="sales-payment-history"
                      aria-label="Register physical return"
                    >
                      <h4>Register physical return</h4>
                      <p className="form-help">
                        Physical receipt is separate from the financial refund.
                        Received items remain pending inspection and do not
                        increase sellable stock until an authorized RESTOCK
                        inspection.
                      </p>
                      {settledSaleRefunds.length > 0 ? (
                        <label className="auth-field">
                          Settled refund linked to this return
                          <select
                            value={
                              returnRefundTransactionId ||
                              settledSaleRefunds[0]!.transactionId
                            }
                            onChange={(event) => {
                              returnIdempotencyKey.current = null;
                              setReturnRefundTransactionId(event.target.value);
                            }}
                          >
                            {settledSaleRefunds.map((refund) => (
                              <option
                                key={refund.transactionId}
                                value={refund.transactionId}
                              >
                                Refund #{refund.transactionId} ·{" "}
                                {currency.format(refund.amountApplied)}
                              </option>
                            ))}
                          </select>
                        </label>
                      ) : (
                        <p className="form-help">
                          No settled refund is linked. The backend will validate
                          that the cancelled Sale has consumed quantities
                          eligible for return.
                        </p>
                      )}
                      <form onSubmit={submitPhysicalSaleReturn}>
                        {saleDetails.lines
                          .filter((line) => line.itemKind === "PRODUCT" && line.refurbishedUnitId === null)
                          .map((line) => (
                            <label className="auth-field" key={line.id}>
                              Return quantity for {line.description} (sold:{" "}
                              {line.quantity})
                              <input
                                type="number"
                                min="0"
                                max={line.quantity}
                                step="1"
                                value={returnQuantities[line.id] ?? 0}
                                onChange={(event) => {
                                  returnIdempotencyKey.current = null;
                                  setReturnQuantities((current) => ({
                                    ...current,
                                    [line.id]: Number(event.target.value),
                                  }));
                                }}
                              />
                            </label>
                          ))}
                        <label className="auth-field">
                          Return notes
                          <textarea
                            value={returnNotes}
                            onChange={(event) => {
                              returnIdempotencyKey.current = null;
                              setReturnNotes(event.target.value);
                            }}
                            maxLength={2000}
                            rows={2}
                          />
                        </label>
                        <div className="sales-employee-challenge">
                          <label className="auth-field">
                            Employee code for physical return
                            <input
                              autoComplete="username"
                              value={returnEmployeeCode}
                              onChange={(event) =>
                                setReturnEmployeeCode(event.target.value)
                              }
                              required
                            />
                          </label>
                          <label className="auth-field">
                            Employee password for physical return
                            <input
                              type="password"
                              autoComplete="current-password"
                              value={returnEmployeePassword}
                              onChange={(event) =>
                                setReturnEmployeePassword(event.target.value)
                              }
                              required
                            />
                          </label>
                        </div>
                        <button type="submit" disabled={returnBusy}>
                          {returnBusy
                            ? "Registering return…"
                            : "Receive physical return"}
                        </button>
                      </form>
                      {activeStockReturn &&
                        activeStockReturn.saleId === saleDetails.id && (
                          <div
                            className="sales-payment-history"
                            role="region"
                            aria-label="Physical return inspection"
                          >
                            <h4>Return #{activeStockReturn.id} inspection</h4>
                            <p className="form-help">
                              RESTOCK increases sellable stock only for the
                              accepted quantity. QUARANTINE and DISPOSE do not
                              create inbound stock movements.
                            </p>
                            {activeStockReturn.lines.map((line) => (
                              <div className="sales-line" key={line.id}>
                                <div>
                                  <strong>Return line #{line.id}</strong>
                                  <span>
                                    Qty {line.quantityReceived} ·{" "}
                                    {line.inspectionStatus}
                                  </span>
                                </div>
                                {line.inspectionStatus ===
                                "PENDING_INSPECTION" ? (
                                  <>
                                    <label className="auth-field">
                                      Disposition
                                      <select
                                        value={
                                          inspectionDispositions[line.id] ??
                                          "RESTOCK"
                                        }
                                        onChange={(event) => {
                                          setInspectionDispositions(
                                            (current) => ({
                                              ...current,
                                              [line.id]: event.target
                                                .value as StockReturnDisposition,
                                            }),
                                          );
                                          delete inspectionIdempotencyKeys
                                            .current[line.id];
                                        }}
                                      >
                                        <option value="RESTOCK">Restock</option>
                                        <option value="QUARANTINE">
                                          Quarantine
                                        </option>
                                        <option value="DISPOSE">Dispose</option>
                                      </select>
                                    </label>
                                    {(inspectionDispositions[line.id] ??
                                      "RESTOCK") === "RESTOCK" && (
                                      <label className="sales-quantity">
                                        Restock quantity
                                        <input
                                          type="number"
                                          min="1"
                                          max={line.quantityReceived}
                                          step="1"
                                          value={
                                            inspectionRestockQuantities[
                                              line.id
                                            ] ?? line.quantityReceived
                                          }
                                          onChange={(event) => {
                                            setInspectionRestockQuantities(
                                              (current) => ({
                                                ...current,
                                                [line.id]: Number(
                                                  event.target.value,
                                                ),
                                              }),
                                            );
                                            delete inspectionIdempotencyKeys
                                              .current[line.id];
                                          }}
                                        />
                                      </label>
                                    )}
                                    <button
                                      type="button"
                                      disabled={inspectionBusyLineId !== null}
                                      onClick={() =>
                                        void inspectReceivedStockReturnLine(
                                          line.id,
                                          line.quantityReceived,
                                        )
                                      }
                                    >
                                      {inspectionBusyLineId === line.id
                                        ? "Inspecting…"
                                        : "Confirm inspection"}
                                    </button>
                                  </>
                                ) : (
                                  <span className="form-help">
                                    Inspection completed.
                                  </span>
                                )}
                              </div>
                            ))}
                            {activeStockReturn.lines.every(
                              (line) =>
                                line.inspectionStatus !== "PENDING_INSPECTION",
                            ) && (
                              <p className="auth-notice" role="status">
                                All received quantities in this return have been
                                inspected.
                              </p>
                            )}
                            <div className="sales-employee-challenge">
                              <label className="auth-field">
                                Employee code for inspection
                                <input
                                  autoComplete="username"
                                  value={inspectionEmployeeCode}
                                  onChange={(event) =>
                                    setInspectionEmployeeCode(
                                      event.target.value,
                                    )
                                  }
                                  required
                                />
                              </label>
                              <label className="auth-field">
                                Employee password for inspection
                                <input
                                  type="password"
                                  autoComplete="current-password"
                                  value={inspectionEmployeePassword}
                                  onChange={(event) =>
                                    setInspectionEmployeePassword(
                                      event.target.value,
                                    )
                                  }
                                  required
                                />
                              </label>
                            </div>
                          </div>
                        )}
                    </section>
                  )}

                <div className="sales-lines">
                  {saleDetails.lines.map((line) => {
                    const quantity = stockQuantities[line.id] ?? 1;
                    const remainingSaleQuantity = Math.max(
                      line.quantity - line.activeReservedQuantity,
                      0,
                    );

                    return (
                      <div className="sales-line" key={line.id}>
                        <div>
                          <strong>{line.description}</strong>
                          <span>
                            {line.itemKind} · Qty {line.quantity} · Unit{" "}
                            {currency.format(line.unitPrice)} · Line total{" "}
                            {currency.format(line.lineTotal)}
                          </span>
                          {line.refurbishedUnitId && (
                            <span>
                              Refurbished unit #{line.refurbishedUnitId}
                            </span>
                          )}
                          {line.refurbishedUnitSnapshot && (
                            <>
                              <span>
                                Asset {line.refurbishedUnitSnapshot.assetCode} ·{" "}
                                {line.refurbishedUnitSnapshot.brand}{" "}
                                {line.refurbishedUnitSnapshot.model} · Grade{" "}
                                {line.refurbishedUnitSnapshot.conditionGradeCode}
                              </span>
                              <span>
                                Cosmetic grade:{" "}
                                {refurbishedGradeDescription(
                                  line.refurbishedUnitSnapshot.conditionGradeCode,
                                )}
                              </span>
                              {line.refurbishedUnitSnapshot.manufacturerSerial && (
                                <span>
                                  Manufacturer S/N:{" "}
                                  {line.refurbishedUnitSnapshot.manufacturerSerial}
                                </span>
                              )}
                              {line.refurbishedUnitSnapshot.knownCosmeticDefects && (
                                <span>
                                  Disclosed defects:{" "}
                                  {line.refurbishedUnitSnapshot.knownCosmeticDefects}
                                </span>
                              )}
                              {line.refurbishedUnitSnapshot.accessories.length > 0 && (
                                <span>
                                  {line.refurbishedUnitSnapshot.accessories.some(
                                    (accessory) => accessory.status === "MISSING",
                                  )
                                    ? "Included / missing accessories: "
                                    : "Included accessories: "}
                                  {line.refurbishedUnitSnapshot.accessories
                                    .map((accessory) =>
                                      accessory.notes
                                        ? `${accessory.name} — ${accessory.status === "MISSING" ? "MISSING" : "INCLUDED"} — ${accessory.notes}`
                                        : `${accessory.name} — ${accessory.status === "MISSING" ? "MISSING" : "INCLUDED"}`,
                                    )
                                    .join(", ")}
                                </span>
                              )}
                            </>
                          )}
                          {line.canReserveStock && (
                            <>
                              <span>
                                Reserved {line.activeReservedQuantity} · Available{" "}
                                {line.availableStock ?? 0}
                              </span>
                              {line.refurbishedUnitId && (
                                <span className="form-help">
                                  {line.activeReservedQuantity > 0
                                    ? "Exact refurbished unit reserved. Complete the handover record after confirming physical collection."
                                    : "Reserve this exact refurbished unit before recording customer handover."}
                                </span>
                              )}
                            </>
                          )}
                        </div>

                        {line.canReserveStock ? (
                          <>
                            <label className="sales-quantity">
                              Qty
                              <input
                                type="number"
                                min="1"
                                max={Math.max(
                                  remainingSaleQuantity,
                                  line.activeReservedQuantity,
                                  1,
                                )}
                                step="1"
                                value={quantity}
                                onChange={(event) =>
                                  setStockQuantities((current) => ({
                                    ...current,
                                    [line.id]: Number(event.target.value),
                                  }))
                                }
                              />
                            </label>
                            <button
                              type="button"
                              disabled={
                                stockBusy ||
                                saleDetails.status !== "OPEN" ||
                                remainingSaleQuantity <= 0 ||
                                (line.availableStock ?? 0) <= 0 ||
                                quantity > remainingSaleQuantity
                              }
                              onClick={() =>
                                void changeStockReservation(
                                  "reserve",
                                  saleDetails.id,
                                  line.id,
                                  quantity,
                                )
                              }
                            >
                              Reserve
                            </button>
                            <button
                              type="button"
                              className="secondary"
                              disabled={
                                stockBusy ||
                                saleDetails.status !== "OPEN" ||
                                line.activeReservedQuantity <= 0 ||
                                quantity > line.activeReservedQuantity
                              }
                              onClick={() =>
                                void changeStockReservation(
                                  "release",
                                  saleDetails.id,
                                  line.id,
                                  quantity,
                                )
                              }
                            >
                              Release
                            </button>
                          </>
                        ) : (
                          <span className="form-help">
                            Stock reservation not applicable.
                          </span>
                        )}
                      </div>
                    );
                  })}
                </div>

                {saleDetails.status === "CANCELLED" &&
                  saleDetails.cancelledAtUtc && (
                    <section className="sales-cancellation-receipt">
                      <h4>Sale cancelled</h4>
                      <p>
                        Cancelled by{" "}
                        {saleDetails.cancelledByEmployeeNameSnapshot ??
                          "an employee"}{" "}
                        at{" "}
                        {new Intl.DateTimeFormat("en-IE", {
                          dateStyle: "medium",
                          timeStyle: "short",
                        }).format(new Date(saleDetails.cancelledAtUtc))}
                        .
                      </p>
                      <p>
                        Reason:{" "}
                        {saleDetails.cancellationReason ?? "Not recorded"}
                      </p>
                      <p>
                        Stock reservation quantity released:{" "}
                        {saleDetails.releasedReservationQuantity ?? 0}
                      </p>
                    </section>
                  )}

                {saleDetails.status === "OPEN" &&
                  saleDetails.amountPaid > 0 &&
                  saleDetails.balanceDue > 0 && (
                    <p className="sales-cancellation-blocked">
                      Cancellation is unavailable because this Sale has settled
                      payments. A separate refund workflow is required;
                      cancellation does not reverse payments.
                    </p>
                  )}

                {saleDetails.status === "OPEN" &&
                saleDetails.amountPaid === 0 ? (
                  cancellationConfirmationOpen ? (
                    <form
                      className="sales-cancellation-panel"
                      onSubmit={submitSaleCancellation}
                    >
                      <h4>Confirm Sale cancellation</h4>
                      <p className="form-help">
                        This releases active stock reservations without changing
                        on-hand stock. Sales with settled payments cannot be
                        cancelled; this flow does not create refunds.
                      </p>
                      <label className="auth-field">
                        Cancellation reason
                        <textarea
                          value={cancellationReason}
                          onChange={(event) =>
                            setCancellationReason(event.target.value)
                          }
                          maxLength={500}
                          minLength={3}
                          required
                          rows={3}
                        />
                      </label>
                      <div className="sales-employee-challenge">
                        <label className="auth-field">
                          Employee code for cancellation
                          <input
                            autoComplete="username"
                            value={cancellationEmployeeCode}
                            onChange={(event) =>
                              setCancellationEmployeeCode(event.target.value)
                            }
                            required
                          />
                        </label>
                        <label className="auth-field">
                          Employee password for cancellation
                          <input
                            type="password"
                            autoComplete="current-password"
                            value={cancellationEmployeePassword}
                            onChange={(event) =>
                              setCancellationEmployeePassword(
                                event.target.value,
                              )
                            }
                            required
                          />
                        </label>
                      </div>
                      <div className="sales-delivery-actions">
                        <button type="submit" disabled={cancellationBusy}>
                          {cancellationBusy
                            ? "Cancelling Sale…"
                            : "Confirm cancellation"}
                        </button>
                        <button
                          type="button"
                          className="sales-delivery-cancel"
                          disabled={cancellationBusy}
                          onClick={() => {
                            setCancellationConfirmationOpen(false);
                            setCancellationEmployeePassword("");
                          }}
                        >
                          Keep Sale
                        </button>
                      </div>
                    </form>
                  ) : (
                    <section className="sales-cancellation-panel">
                      <h4>Unpaid Sale</h4>
                      <p className="form-help">
                        An unpaid Sale can be cancelled. Any active stock
                        reservations will be released without changing on-hand
                        quantities.
                      </p>
                      <button
                        type="button"
                        className="sales-cancellation-button"
                        onClick={() => setCancellationConfirmationOpen(true)}
                      >
                        Cancel unpaid Sale
                      </button>
                    </section>
                  )
                ) : null}

                {saleDetails.status === "DELIVERED" &&
                  saleDetails.deliveredAtUtc && (
                    <p className="sales-delivery-receipt" role="status">
                      Delivered by{" "}
                      {saleDetails.deliveredByEmployeeNameSnapshot ??
                        "an employee"}{" "}
                      at{" "}
                      {new Intl.DateTimeFormat("en-IE", {
                        dateStyle: "medium",
                        timeStyle: "short",
                      }).format(new Date(saleDetails.deliveredAtUtc))}
                      .
                    </p>
                  )}

                {saleDetails.status === "OPEN" &&
                saleDetails.balanceDue === 0 &&
                (saleDetails.amountPaid > 0 ||
                  !saleDetails.lines.some(
                    (line) => line.itemKind === "PRODUCT",
                  )) ? (
                  deliveryConfirmationOpen ? (
                    <form
                      className="sales-delivery-panel"
                      onSubmit={submitSaleDelivery}
                    >
                      <h4>Confirm delivery</h4>
                      <p className="form-help">
                        Confirm that all Sale items have been handed to the
                        customer. This action cannot be undone.
                      </p>
                      <div className="sales-employee-challenge">
                        <label className="auth-field">
                          Employee code for delivery
                          <input
                            autoComplete="username"
                            value={deliveryEmployeeCode}
                            onChange={(event) =>
                              setDeliveryEmployeeCode(event.target.value)
                            }
                            required
                          />
                        </label>
                        <label className="auth-field">
                          Employee password for delivery
                          <input
                            type="password"
                            autoComplete="current-password"
                            value={deliveryEmployeePassword}
                            onChange={(event) =>
                              setDeliveryEmployeePassword(event.target.value)
                            }
                            required
                          />
                        </label>
                      </div>
                      <div className="sales-delivery-actions">
                        <button type="submit" disabled={deliveryBusy}>
                          {deliveryBusy
                            ? "Confirming delivery…"
                            : "Confirm delivery"}
                        </button>
                        <button
                          type="button"
                          className="sales-delivery-cancel"
                          disabled={deliveryBusy}
                          onClick={() => {
                            setDeliveryConfirmationOpen(false);
                            setDeliveryEmployeePassword("");
                          }}
                        >
                          Cancel
                        </button>
                      </div>
                    </form>
                  ) : (
                    <section className="sales-delivery-panel">
                      <h4>Ready for delivery</h4>
                      <p className="form-help">
                        The Sale is fully settled. The system will verify stock
                        consumption before confirming delivery. Confirm only
                        after handing over all items to the customer.
                      </p>
                      <button
                        type="button"
                        onClick={() => setDeliveryConfirmationOpen(true)}
                      >
                        Mark as delivered
                      </button>
                    </section>
                  )
                ) : null}

                {saleDetails.status === "OPEN" && saleDetails.balanceDue > 0 ? (
                  <form
                    className="sales-payment-panel"
                    onSubmit={submitSalePayment}
                  >
                    <h4>Receive payment</h4>
                    <p className="form-help">
                      Partial payments do not consume stock. Stock is consumed
                      when the Sale is fully settled.
                    </p>
                    <div className="sales-payment-fields">
                      <label className="auth-field">
                        Payment method
                        <select
                          value={paymentMethod}
                          onChange={(event) => {
                            invalidatePaymentIdempotency();
                            setPaymentMethod(
                              event.target.value as "CASH" | "CARD",
                            );
                          }}
                        >
                          <option value="CASH">Cash</option>
                          <option value="CARD">Card</option>
                        </select>
                      </label>
                      <label className="auth-field">
                        Amount applied (€)
                        <input
                          type="number"
                          min="0.01"
                          step="0.01"
                          max={saleDetails.balanceDue}
                          value={paymentAmountApplied}
                          onChange={(event) => {
                            invalidatePaymentIdempotency();
                            setPaymentAmountApplied(event.target.value);
                          }}
                          required
                        />
                      </label>
                      {paymentMethod === "CASH" ? (
                        <>
                          <label className="auth-field">
                            Cash received (€)
                            <input
                              type="number"
                              min="0"
                              step="0.01"
                              value={cashTendered}
                              onChange={(event) => {
                                invalidatePaymentIdempotency();
                                setCashTendered(event.target.value);
                              }}
                              required
                            />
                          </label>
                          <label className="auth-field">
                            Change (€)
                            <input
                              type="number"
                              min="0"
                              step="0.01"
                              value={cashChange}
                              onChange={(event) => {
                                invalidatePaymentIdempotency();
                                setCashChange(event.target.value);
                              }}
                              required
                            />
                          </label>
                        </>
                      ) : (
                        <label className="auth-field">
                          Terminal approval reference
                          <input
                            value={cardProviderReference}
                            onChange={(event) => {
                              invalidatePaymentIdempotency();
                              setCardProviderReference(event.target.value);
                            }}
                            maxLength={200}
                            required
                          />
                        </label>
                      )}
                    </div>
                    {paymentMethod === "CARD" && (
                      <p className="form-help">
                        Take payment on the external card terminal first. Record
                        it here only after approval.
                      </p>
                    )}
                    <div className="sales-employee-challenge">
                      <label className="auth-field">
                        Employee code for payment
                        <input
                          autoComplete="username"
                          value={paymentEmployeeCode}
                          onChange={(event) =>
                            setPaymentEmployeeCode(event.target.value)
                          }
                          required
                        />
                      </label>
                      <label className="auth-field">
                        Employee password for payment
                        <input
                          type="password"
                          autoComplete="current-password"
                          value={paymentEmployeePassword}
                          onChange={(event) =>
                            setPaymentEmployeePassword(event.target.value)
                          }
                          required
                        />
                      </label>
                    </div>
                    <button type="submit" disabled={paymentBusy}>
                      {paymentBusy ? "Recording payment…" : "Record payment"}
                    </button>
                  </form>
                ) : saleDetails.status === "OPEN" &&
                  saleDetails.balanceDue === 0 ? (
                  <p className="auth-notice" role="status">
                    Fully settled. This Sale is awaiting customer delivery.
                  </p>
                ) : null}

                {saleDetails.lines.some((line) => line.canReserveStock) && (
                  <div className="sales-employee-challenge">
                    <label className="auth-field">
                      Employee code for stock operation
                      <input
                        autoComplete="username"
                        value={stockEmployeeCode}
                        onChange={(event) =>
                          setStockEmployeeCode(event.target.value)
                        }
                        required
                      />
                    </label>
                    <label className="auth-field">
                      Employee password for stock operation
                      <input
                        type="password"
                        autoComplete="current-password"
                        value={stockEmployeePassword}
                        onChange={(event) =>
                          setStockEmployeePassword(event.target.value)
                        }
                        required
                      />
                    </label>
                  </div>
                )}
              </>
            ) : (
              <p className="form-help">Sale details are unavailable.</p>
            )}
          </section>
        )}

        <div className="sales-pagination">
          <button
            type="button"
            className="secondary"
            disabled={page <= 1 || loading}
            onClick={() => setPage((value) => Math.max(1, value - 1))}
          >
            Previous
          </button>
          <span>Page {page}</span>
          <button
            type="button"
            className="secondary"
            disabled={page >= totalPages || loading}
            onClick={() => setPage((value) => value + 1)}
          >
            Next
          </button>
        </div>
      </section>

      <section className="sales-panel">
        <div className="sales-panel-heading">
          <div>
            <h2>Create a Sale</h2>
            <p>Add a customer and one or more Products or Services.</p>
          </div>
        </div>

        <form className="sales-search-form" onSubmit={loadCustomers}>
          <label className="auth-field">
            Find customer by name or phone
            <input
              value={customerSearch}
              onChange={(event) => setCustomerSearch(event.target.value)}
              placeholder="Customer name or phone"
            />
          </label>
          <button type="submit">Find customer</button>
        </form>

        {customers.length > 0 && (
          <div className="sales-picker" aria-label="Customer results">
            {customers.map((customer) => (
              <button
                type="button"
                key={customer.id}
                className="sales-picker-item"
                onClick={() => {
                  invalidateIdempotency();
                  setSelectedCustomer(customer);
                  setCustomers([]);
                }}
              >
                <strong>
                  {customer.firstName} {customer.lastName}
                </strong>
                <span>{customer.phone || customer.phoneE164}</span>
              </button>
            ))}
          </div>
        )}

        {selectedCustomer && (
          <div className="sales-selected-customer">
            <div>
              <strong>
                {selectedCustomer.firstName} {selectedCustomer.lastName}
              </strong>
              <span>
                {selectedCustomer.phone || selectedCustomer.phoneE164}
              </span>
            </div>
            <button
              type="button"
              className="secondary"
              onClick={() => {
                invalidateIdempotency();
                setSelectedCustomer(null);
              }}
            >
              Change
            </button>
          </div>
        )}

        <form className="sales-search-form" onSubmit={loadCatalogue}>
          <label className="auth-field">
            Find Product or Service
            <input
              value={catalogueSearch}
              onChange={(event) => setCatalogueSearch(event.target.value)}
              placeholder="Name or SKU"
            />
          </label>
          <button type="submit">Find items</button>
        </form>

        {catalogueItems.length > 0 && (
          <div className="sales-picker" aria-label="Catalogue results">
            {catalogueItems.map((item) => (
              <button
                type="button"
                key={item.id}
                className="sales-picker-item"
                onClick={() => addLine(item)}
              >
                <strong>{item.name}</strong>
                <span>
                  {item.kind} · {currency.format(item.listPrice)}
                </span>
              </button>
            ))}
          </div>
        )}

        <form className="sales-create-form" onSubmit={submitSale}>
          <h3>Sale items</h3>
          {lines.length === 0 ? (
            <p className="form-help">No items added yet.</p>
          ) : (
            <div className="sales-lines">
              {lines.map((line) => (
                <div className="sales-line" key={line.key}>
                  <div>
                    <strong>{line.catalogueItem.name}</strong>
                    <span>
                      {currency.format(line.refurbishedUnit?.salePrice ?? line.catalogueItem.listPrice)} each
                    </span>
                  </div>
                  {line.catalogueItem.kind === "PRODUCT" && line.catalogueItem.inventoryTrackingMode === "SERIALIZED_UNIT" ? (
                    <label className="auth-field">
                      Physical unit
                      <select
                        value={line.refurbishedUnit?.id ?? ""}
                        onFocus={() => {
                          if (loadingUnitsFor !== line.catalogueItem.id) {
                            void loadAvailableUnits(line.catalogueItem);
                          }
                        }}
                        onChange={(event) => selectRefurbishedUnit(line.key, line.catalogueItem.id, event.target.value)}
                        required
                      >
                        <option value="">
                          {loadingUnitsFor === line.catalogueItem.id
                            ? "Loading available units…"
                            : availableUnits[line.catalogueItem.id]?.length === 0
                              ? "No available units at this Shop"
                              : "Select available unit"}
                        </option>
                        {(availableUnits[line.catalogueItem.id] ?? [])
                          .filter((unit) =>
                            !lines.some(
                              (selectedLine) =>
                                selectedLine.key !== line.key &&
                                selectedLine.refurbishedUnit?.id === unit.id,
                            ),
                          )
                          .map((unit) => (
                            <option key={unit.id} value={unit.id}>
                              {unit.assetCode} · {unit.brand} {unit.model} · {unit.serialNumber ?? "No S/N"} · {currency.format(unit.salePrice)}
                            </option>
                          ))}
                      </select>
                    </label>
                  ) : (
                    <label className="sales-quantity">
                      Qty
                      <input type="number" min="1" step="1" value={line.quantity}
                        onChange={(event) => updateQuantity(line.key, Number(event.target.value))} />
                    </label>
                  )}
                  <strong>
                    {currency.format(
                      (line.refurbishedUnit?.salePrice ?? line.catalogueItem.listPrice) * line.quantity,
                    )}
                  </strong>
                  <button
                    type="button"
                    className="secondary"
                    onClick={() => removeLine(line.key)}
                  >
                    Remove
                  </button>
                </div>
              ))}
            </div>
          )}

          <div className="sales-total">
            <span>Total</span>
            <strong>{currency.format(total)}</strong>
          </div>
          <p className="form-help">
            Payment, balance, stock reservation and delivery are separate
            workflows and are not performed when a Sale is created.
          </p>

          <div className="sales-employee-challenge">
            <label className="auth-field">
              Your employee code
              <input
                autoComplete="username"
                value={employeeCode}
                onChange={(event) => setEmployeeCode(event.target.value)}
                required
              />
            </label>
            <label className="auth-field">
              Your employee password
              <input
                type="password"
                autoComplete="current-password"
                value={employeePassword}
                onChange={(event) => setEmployeePassword(event.target.value)}
                required
              />
            </label>
          </div>
          <button
            type="submit"
            disabled={busy || lines.length === 0 || !selectedCustomer}
          >
            {busy ? "Creating Sale…" : "Create Sale"}
          </button>
        </form>
      </section>

      {error && (
        <p className="auth-error" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="auth-notice" role="status">
          {notice}
        </p>
      )}
    </section>
  );
}
