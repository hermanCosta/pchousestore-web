import { useEffect, useState } from "react";
import ManagerCredentialsDialog, {
  type ManagerCredentials,
} from "../app/ManagerCredentialsDialog";
import ServiceOrderFinancialDetailsPanel from "./ServiceOrderFinancialDetailsPanel";
import EditServiceOrderPanel from "./EditServiceOrderPanel";
import ServiceOrderHistoryTimeline from "./ServiceOrderHistoryTimeline";
import ServiceOrderPhysicalReturnsPanel from "./ServiceOrderPhysicalReturnsPanel";
import {
  getServiceOrderDetail,
  type ServiceOrderDetail,
} from "./serviceOrderDetailApi";
import { recordServiceOrderDiagnosis } from "./serviceOrderDiagnosisApi";
import { markServiceOrderFixed } from "./serviceOrderMarkFixedApi";
import { markServiceOrderNotFixed } from "./serviceOrderMarkNotFixedApi";
import { cancelServiceOrder } from "./serviceOrderCancellationApi";
import { startServiceOrderWork } from "./serviceOrderStartWorkApi";
import {
  getServiceOrderPickupPreview,
  pickUpServiceOrder,
  type ServiceOrderPickupPreview,
} from "./serviceOrderPickupApi";
import { addServiceOrderHistoryNote } from "./serviceOrderHistoryNoteApi";
import {
  moveServiceOrderToAwaitingParts,
  resumeServiceOrderAfterParts,
} from "./serviceOrderPartsLifecycleApi";
import {
  createServiceOrderPartRequirement,
  reserveServiceOrderPartRequirement,
  releaseServiceOrderPartReservation,
  updateServiceOrderPartRequirement,
} from "./serviceOrderPartRequirementApi";

type Props = {
  serviceOrderId: string;
};

const dateFormatter = new Intl.DateTimeFormat("en-IE", {
  dateStyle: "medium",
  timeStyle: "short",
});

export default function ServiceOrderDetailPanel({ serviceOrderId }: Props) {
  const [detail, setDetail] = useState<ServiceOrderDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [retryVersion, setRetryVersion] = useState(0);
  const [editOpen, setEditOpen] = useState(false);
  const [diagnosisDescription, setDiagnosisDescription] = useState("");
  const [diagnosisDialogOpen, setDiagnosisDialogOpen] = useState(false);
  const [diagnosisSaving, setDiagnosisSaving] = useState(false);
  const [diagnosisError, setDiagnosisError] = useState<string | null>(null);
  const [diagnosisNotice, setDiagnosisNotice] = useState<string | null>(null);
  const [diagnosisIdempotencyKey, setDiagnosisIdempotencyKey] = useState<
    string | null
  >(null);
  const [historyNoteDescription, setHistoryNoteDescription] = useState("");
  const [historyNoteDialogOpen, setHistoryNoteDialogOpen] = useState(false);
  const [historyNoteSaving, setHistoryNoteSaving] = useState(false);
  const [historyNoteError, setHistoryNoteError] = useState<string | null>(null);
  const [historyNoteNotice, setHistoryNoteNotice] = useState<string | null>(
    null,
  );
  const [partRequirementItemId, setPartRequirementItemId] = useState("");
  const [partRequirementQuantity, setPartRequirementQuantity] = useState("1");
  const [partRequirementBlocksWork, setPartRequirementBlocksWork] =
    useState(true);
  const [partRequirementDialogOpen, setPartRequirementDialogOpen] =
    useState(false);
  const [partRequirementSaving, setPartRequirementSaving] = useState(false);
  const [partRequirementError, setPartRequirementError] = useState<
    string | null
  >(null);
  const [partRequirementNotice, setPartRequirementNotice] = useState<
    string | null
  >(null);
  const [partRequirementIdempotencyKey, setPartRequirementIdempotencyKey] =
    useState<string | null>(null);
  const [reservationQuantities, setReservationQuantities] = useState<
    Record<string, string>
  >({});
  const [reservationDialogOpen, setReservationDialogOpen] = useState(false);
  const [reservationSaving, setReservationSaving] = useState(false);
  const [reservationError, setReservationError] = useState<string | null>(null);
  const [reservationNotice, setReservationNotice] = useState<string | null>(
    null,
  );
  const [reservationRequirementId, setReservationRequirementId] = useState<
    string | null
  >(null);
  const [reservationIdempotencyKey, setReservationIdempotencyKey] = useState<
    string | null
  >(null);
  const [releaseQuantities, setReleaseQuantities] = useState<
    Record<string, string>
  >({});
  const [releaseDialogOpen, setReleaseDialogOpen] = useState(false);
  const [releaseSaving, setReleaseSaving] = useState(false);
  const [releaseError, setReleaseError] = useState<string | null>(null);
  const [releaseNotice, setReleaseNotice] = useState<string | null>(null);
  const [releaseRequirementId, setReleaseRequirementId] = useState<
    string | null
  >(null);
  const [releaseIdempotencyKey, setReleaseIdempotencyKey] = useState<
    string | null
  >(null);
  const [editingRequirementId, setEditingRequirementId] = useState<
    string | null
  >(null);
  const [editRequirementQuantity, setEditRequirementQuantity] = useState("1");
  const [editRequirementBlocksWork, setEditRequirementBlocksWork] =
    useState(true);
  const [editRequirementDialogOpen, setEditRequirementDialogOpen] =
    useState(false);
  const [editRequirementSaving, setEditRequirementSaving] = useState(false);
  const [editRequirementError, setEditRequirementError] = useState<
    string | null
  >(null);
  const [editRequirementNotice, setEditRequirementNotice] = useState<
    string | null
  >(null);
  const [editRequirementIdempotencyKey, setEditRequirementIdempotencyKey] =
    useState<string | null>(null);
  const [partsLifecycleTarget, setPartsLifecycleTarget] = useState<
    "AWAITING_PARTS" | "IN_PROGRESS" | null
  >(null);
  const [partsLifecycleDialogOpen, setPartsLifecycleDialogOpen] =
    useState(false);
  const [partsLifecycleSaving, setPartsLifecycleSaving] = useState(false);
  const [partsLifecycleError, setPartsLifecycleError] = useState<string | null>(
    null,
  );
  const [partsLifecycleNotice, setPartsLifecycleNotice] = useState<
    string | null
  >(null);
  const [partsLifecycleIdempotencyKey, setPartsLifecycleIdempotencyKey] =
    useState<string | null>(null);
  const [startWorkDialogOpen, setStartWorkDialogOpen] = useState(false);
  const [startWorkSaving, setStartWorkSaving] = useState(false);
  const [startWorkError, setStartWorkError] = useState<string | null>(null);
  const [startWorkIdempotencyKey, setStartWorkIdempotencyKey] = useState<
    string | null
  >(null);
  const [pickupPreview, setPickupPreview] =
    useState<ServiceOrderPickupPreview | null>(null);
  const [pickupPreviewLoading, setPickupPreviewLoading] = useState(false);
  const [pickupPreviewError, setPickupPreviewError] = useState<string | null>(
    null,
  );
  const [pickupPartUsage, setPickupPartUsage] = useState<
    Record<string, string>
  >({});
  const [pickupCredentialsDialogOpen, setPickupCredentialsDialogOpen] =
    useState(false);
  const [pickupSaving, setPickupSaving] = useState(false);
  const [pickupError, setPickupError] = useState<string | null>(null);
  const [pickupIdempotencyKey, setPickupIdempotencyKey] = useState<
    string | null
  >(null);
  const [markNotFixedDialogOpen, setMarkNotFixedDialogOpen] = useState(false);
  const [markNotFixedSaving, setMarkNotFixedSaving] = useState(false);
  const [markNotFixedError, setMarkNotFixedError] = useState<string | null>(
    null,
  );
  const [markNotFixedIdempotencyKey, setMarkNotFixedIdempotencyKey] = useState<
    string | null
  >(null);
  const [markFixedDialogOpen, setMarkFixedDialogOpen] = useState(false);
  const [markFixedSaving, setMarkFixedSaving] = useState(false);
  const [markFixedError, setMarkFixedError] = useState<string | null>(null);
  const [markFixedIdempotencyKey, setMarkFixedIdempotencyKey] = useState<
    string | null
  >(null);
  const [cancelDialogOpen, setCancelDialogOpen] = useState(false);
  const [cancelSaving, setCancelSaving] = useState(false);
  const [cancelError, setCancelError] = useState<string | null>(null);
  const [cancelIdempotencyKey, setCancelIdempotencyKey] = useState<
    string | null
  >(null);

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);

    void getServiceOrderDetail(serviceOrderId, { signal: controller.signal })
      .then(setDetail)
      .catch((cause: unknown) => {
        if (cause instanceof Error && cause.name === "AbortError") return;
        setError(
          cause instanceof Error
            ? cause.message
            : "Service order details could not be retrieved.",
        );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });

    return () => controller.abort();
  }, [serviceOrderId, retryVersion]);

  async function loadMoreHistory() {
    if (!detail?.history.nextCursor || loadingMore) return;
    setLoadingMore(true);
    setError(null);
    try {
      const next = await getServiceOrderDetail(serviceOrderId, {
        historyCursor: detail.history.nextCursor,
      });
      setDetail((current) =>
        current
          ? {
              ...next,
              history: {
                items: [...current.history.items, ...next.history.items],
                nextCursor: next.history.nextCursor,
              },
            }
          : next,
      );
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The next History page could not be retrieved.",
      );
    } finally {
      setLoadingMore(false);
    }
  }

  function requestDiagnosis() {
    if (detail?.status !== "IN_PROGRESS" || diagnosisSaving) return;
    if (!diagnosisDescription.trim()) {
      setDiagnosisError("Enter a diagnosis observation before submitting.");
      return;
    }
    setDiagnosisError(null);
    setDiagnosisNotice(null);
    setDiagnosisIdempotencyKey((current) => current ?? crypto.randomUUID());
    setDiagnosisDialogOpen(true);
  }

  async function confirmDiagnosis(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      detail.status !== "IN_PROGRESS" ||
      diagnosisSaving ||
      !diagnosisIdempotencyKey
    ) {
      return false;
    }

    setDiagnosisSaving(true);
    setDiagnosisError(null);
    try {
      const response = await recordServiceOrderDiagnosis(
        serviceOrderId,
        diagnosisDescription.trim(),
        credentials,
        diagnosisIdempotencyKey,
      );
      setDiagnosisNotice(`Diagnosis recorded by ${response.createdBy.name}.`);
      setDiagnosisDescription("");
      setDiagnosisIdempotencyKey(null);
      setDiagnosisDialogOpen(false);
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setDiagnosisError(
        cause instanceof Error
          ? cause.message
          : "The diagnosis could not be recorded.",
      );
      return false;
    } finally {
      setDiagnosisSaving(false);
    }
  }

  function cancelDiagnosis() {
    if (diagnosisSaving) return;
    setDiagnosisDialogOpen(false);
    setDiagnosisError(null);
  }

  function requestHistoryNote() {
    if (historyNoteSaving) return;
    if (!historyNoteDescription.trim()) {
      setHistoryNoteError("Enter a note before submitting.");
      return;
    }
    setHistoryNoteError(null);
    setHistoryNoteNotice(null);
    setHistoryNoteDialogOpen(true);
  }

  async function confirmHistoryNote(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (!detail || historyNoteSaving || !historyNoteDescription.trim()) {
      return false;
    }

    setHistoryNoteSaving(true);
    setHistoryNoteError(null);
    try {
      await addServiceOrderHistoryNote(
        serviceOrderId,
        historyNoteDescription.trim(),
        credentials,
      );
      setHistoryNoteDescription("");
      setHistoryNoteDialogOpen(false);
      setHistoryNoteNotice("History note added.");
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setHistoryNoteError(
        cause instanceof Error
          ? cause.message
          : "The History note could not be added.",
      );
      return false;
    } finally {
      setHistoryNoteSaving(false);
    }
  }

  function cancelHistoryNote() {
    if (historyNoteSaving) return;
    setHistoryNoteDialogOpen(false);
    setHistoryNoteError(null);
  }

  function requestPartRequirement() {
    if (partRequirementSaving) return;
    const quantity = Number(partRequirementQuantity);
    const selectedItem = detail?.items.find(
      (item) =>
        item.id === partRequirementItemId && item.itemType === "PRODUCT",
    );
    if (!selectedItem) {
      setPartRequirementError("Select an active Product line.");
      return;
    }
    if (!Number.isSafeInteger(quantity) || quantity <= 0) {
      setPartRequirementError(
        "Required quantity must be a positive whole number.",
      );
      return;
    }
    if (quantity > selectedItem.quantity) {
      setPartRequirementError(
        "Required quantity cannot exceed the selected Product line quantity.",
      );
      return;
    }
    setPartRequirementError(null);
    setPartRequirementNotice(null);
    setPartRequirementIdempotencyKey(
      (current) => current ?? crypto.randomUUID(),
    );
    setPartRequirementDialogOpen(true);
  }

  async function confirmPartRequirement(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      !["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(detail.status) ||
      partRequirementSaving ||
      !partRequirementIdempotencyKey
    ) {
      return false;
    }

    const quantity = Number(partRequirementQuantity);
    if (
      !partRequirementItemId ||
      !Number.isSafeInteger(quantity) ||
      quantity <= 0 ||
      quantity >
        (detail.items.find(
          (item) =>
            item.id === partRequirementItemId && item.itemType === "PRODUCT",
        )?.quantity ?? 0)
    ) {
      return false;
    }

    setPartRequirementSaving(true);
    setPartRequirementError(null);
    try {
      await createServiceOrderPartRequirement(
        serviceOrderId,
        partRequirementItemId,
        quantity,
        partRequirementBlocksWork,
        credentials,
        partRequirementIdempotencyKey,
      );
      setPartRequirementItemId("");
      setPartRequirementQuantity("1");
      setPartRequirementBlocksWork(true);
      setPartRequirementIdempotencyKey(null);
      setPartRequirementDialogOpen(false);
      setPartRequirementNotice(
        "Part requirement recorded. Stock has not been reserved.",
      );
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setPartRequirementError(
        cause instanceof Error
          ? cause.message
          : "The part requirement could not be recorded.",
      );
      return false;
    } finally {
      setPartRequirementSaving(false);
    }
  }

  function cancelPartRequirement() {
    if (partRequirementSaving) return;
    setPartRequirementDialogOpen(false);
    setPartRequirementError(null);
  }

  function requestPartReservation(
    requirementId: string,
    uncoveredQuantity: number,
  ) {
    if (reservationSaving || uncoveredQuantity <= 0) return;
    const requestedQuantity = Number(
      reservationQuantities[requirementId] ?? uncoveredQuantity,
    );
    setReservationRequirementId(requirementId);
    if (
      !Number.isSafeInteger(requestedQuantity) ||
      requestedQuantity <= 0 ||
      requestedQuantity > uncoveredQuantity
    ) {
      setReservationError(
        "Requested quantity must be a positive whole number no greater than the uncovered requirement.",
      );
      return;
    }
    setReservationError(null);
    setReservationNotice(null);
    setReservationIdempotencyKey(crypto.randomUUID());
    setReservationDialogOpen(true);
  }

  async function confirmPartReservation(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      !reservationRequirementId ||
      !reservationIdempotencyKey ||
      reservationSaving ||
      !["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(detail.status)
    ) {
      return false;
    }

    const requirement = detail.parts.requirements.find(
      (part) => part.requirementId === reservationRequirementId,
    );
    const requestedQuantity = Number(
      reservationQuantities[reservationRequirementId] ??
        requirement?.uncoveredQuantity,
    );
    if (
      !requirement ||
      !Number.isSafeInteger(requestedQuantity) ||
      requestedQuantity <= 0 ||
      requestedQuantity > requirement.uncoveredQuantity
    ) {
      setReservationError(
        "Requested quantity must be a positive whole number no greater than the uncovered requirement.",
      );
      return false;
    }

    setReservationSaving(true);
    setReservationError(null);
    try {
      const result = await reserveServiceOrderPartRequirement(
        serviceOrderId,
        reservationRequirementId,
        requestedQuantity,
        credentials,
        reservationIdempotencyKey,
      );
      setReservationNotice(
        `Reserved ${result.reservedQuantity ?? 0} unit(s); ${result.uncoveredQuantity} remain uncovered.`,
      );
      setReservationDialogOpen(false);
      setReservationRequirementId(null);
      setReservationIdempotencyKey(null);
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setReservationError(
        cause instanceof Error
          ? cause.message
          : "The stock reservation could not be created.",
      );
      return false;
    } finally {
      setReservationSaving(false);
    }
  }

  function cancelPartReservation() {
    if (reservationSaving) return;
    setReservationDialogOpen(false);
    setReservationRequirementId(null);
    setReservationIdempotencyKey(null);
    setReservationError(null);
  }

  function requestReservationRelease(
    requirementId: string,
    activeReservedQuantity: number,
  ) {
    if (releaseSaving || activeReservedQuantity <= 0) return;
    const quantity = Number(
      releaseQuantities[requirementId] ?? activeReservedQuantity,
    );
    setReleaseRequirementId(requirementId);
    if (
      !Number.isSafeInteger(quantity) ||
      quantity <= 0 ||
      quantity > activeReservedQuantity
    ) {
      setReleaseError(
        "Release quantity must be a positive whole number no greater than the active reserved quantity.",
      );
      return;
    }
    setReleaseError(null);
    setReleaseNotice(null);
    setReleaseIdempotencyKey(crypto.randomUUID());
    setReleaseDialogOpen(true);
  }

  async function confirmReservationRelease(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      !releaseRequirementId ||
      !releaseIdempotencyKey ||
      releaseSaving ||
      !["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(detail.status)
    ) {
      return false;
    }

    const requirement = detail.parts.requirements.find(
      (part) => part.requirementId === releaseRequirementId,
    );
    const quantity = Number(
      releaseQuantities[releaseRequirementId] ??
        requirement?.activeReservedQuantity,
    );
    if (
      !requirement ||
      !Number.isSafeInteger(quantity) ||
      quantity <= 0 ||
      quantity > requirement.activeReservedQuantity
    ) {
      setReleaseError(
        "Release quantity must be a positive whole number no greater than the active reserved quantity.",
      );
      return false;
    }

    setReleaseSaving(true);
    setReleaseError(null);
    try {
      const result = await releaseServiceOrderPartReservation(
        serviceOrderId,
        releaseRequirementId,
        quantity,
        credentials,
        releaseIdempotencyKey,
      );
      setReleaseNotice(
        `Released ${result.releasedQuantity ?? quantity} reserved unit(s). On-hand stock was not changed.`,
      );
      setReleaseDialogOpen(false);
      setReleaseRequirementId(null);
      setReleaseIdempotencyKey(null);
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setReleaseError(
        cause instanceof Error
          ? cause.message
          : "The reservation could not be released.",
      );
      return false;
    } finally {
      setReleaseSaving(false);
    }
  }

  function cancelReservationRelease() {
    if (releaseSaving) return;
    setReleaseDialogOpen(false);
    setReleaseRequirementId(null);
    setReleaseIdempotencyKey(null);
    setReleaseError(null);
  }

  function requestStartWork() {
    if (!detail || detail.status !== "CREATED" || startWorkSaving) return;
    setStartWorkError(null);
    setStartWorkIdempotencyKey((current) => current ?? crypto.randomUUID());
    setStartWorkDialogOpen(true);
  }

  async function confirmStartWork(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      detail.status !== "CREATED" ||
      startWorkSaving ||
      !startWorkIdempotencyKey
    ) {
      return false;
    }

    setStartWorkSaving(true);
    setStartWorkError(null);
    try {
      const result = await startServiceOrderWork(
        serviceOrderId,
        credentials,
        startWorkIdempotencyKey,
      );
      setStartWorkDialogOpen(false);
      setStartWorkIdempotencyKey(null);
      setPartsLifecycleNotice("Work started by " + result.updatedBy.name + ".");
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setStartWorkError(
        cause instanceof Error
          ? cause.message
          : "Service order work could not be started.",
      );
      return false;
    } finally {
      setStartWorkSaving(false);
    }
  }

  function cancelStartWork() {
    if (startWorkSaving) return;
    setStartWorkDialogOpen(false);
    setStartWorkIdempotencyKey(null);
    setStartWorkError(null);
  }

  async function requestPickup() {
    if (
      !detail ||
      !["FIXED", "NOT_FIXED"].includes(detail.status) ||
      pickupPreviewLoading ||
      pickupSaving
    )
      return;
    setPickupPreviewLoading(true);
    setPickupPreviewError(null);
    setPickupError(null);
    setPickupIdempotencyKey(crypto.randomUUID());
    try {
      const preview = await getServiceOrderPickupPreview(serviceOrderId);
      setPickupPreview(preview);
      setPickupPartUsage(
        Object.fromEntries(
          preview.activeReservations.map((line) => [
            line.reservationLineId,
            "0",
          ]),
        ),
      );
    } catch (cause) {
      setPickupPreviewError(
        cause instanceof Error
          ? cause.message
          : "Pickup preview could not be loaded.",
      );
      setPickupIdempotencyKey(null);
    } finally {
      setPickupPreviewLoading(false);
    }
  }

  function continuePickup() {
    if (!pickupPreview || pickupSaving) return;
    if (pickupPreview.status === "NOT_FIXED") {
      for (const line of pickupPreview.activeReservations) {
        const used = Number(pickupPartUsage[line.reservationLineId] ?? "0");
        if (
          !Number.isSafeInteger(used) ||
          used < 0 ||
          used > line.remainingActiveReservedQuantity
        ) {
          setPickupPreviewError(
            "Each used quantity must be a whole number between zero and the remaining reserved quantity.",
          );
          return;
        }
      }
    }
    setPickupPreviewError(null);
    setPickupCredentialsDialogOpen(true);
  }

  async function confirmPickup(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (!pickupPreview || !pickupIdempotencyKey || pickupSaving) return false;
    const partUsage =
      pickupPreview.status === "NOT_FIXED"
        ? pickupPreview.activeReservations.map((line) => ({
            reservationLineId: line.reservationLineId,
            usedQuantity: Number(
              pickupPartUsage[line.reservationLineId] ?? "0",
            ),
          }))
        : [];
    setPickupSaving(true);
    setPickupError(null);
    try {
      const result = await pickUpServiceOrder(
        serviceOrderId,
        partUsage,
        credentials,
        pickupIdempotencyKey,
      );
      setPickupCredentialsDialogOpen(false);
      setPickupPreview(null);
      setPickupIdempotencyKey(null);
      setPartsLifecycleNotice(
        "Service order picked up by " + result.employeeName + ".",
      );
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setPickupError(
        cause instanceof Error
          ? cause.message
          : "The ServiceOrder could not be picked up.",
      );
      return false;
    } finally {
      setPickupSaving(false);
    }
  }

  function cancelPickup() {
    if (pickupSaving) return;
    setPickupCredentialsDialogOpen(false);
    setPickupPreview(null);
    setPickupIdempotencyKey(null);
    setPickupPreviewError(null);
    setPickupError(null);
  }

  function requestMarkNotFixed() {
    if (!detail || detail.status !== "IN_PROGRESS" || markNotFixedSaving)
      return;
    setMarkNotFixedError(null);
    setMarkNotFixedIdempotencyKey((current) => current ?? crypto.randomUUID());
    setMarkNotFixedDialogOpen(true);
  }

  async function confirmMarkNotFixed(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      detail.status !== "IN_PROGRESS" ||
      markNotFixedSaving ||
      !markNotFixedIdempotencyKey
    ) {
      return false;
    }

    setMarkNotFixedSaving(true);
    setMarkNotFixedError(null);
    try {
      const result = await markServiceOrderNotFixed(
        serviceOrderId,
        credentials,
        markNotFixedIdempotencyKey,
      );
      setMarkNotFixedDialogOpen(false);
      setMarkNotFixedIdempotencyKey(null);
      setPartsLifecycleNotice(
        "Service order marked not fixed by " + result.employeeName + ".",
      );
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setMarkNotFixedError(
        cause instanceof Error
          ? cause.message
          : "The ServiceOrder could not be marked not fixed.",
      );
      return false;
    } finally {
      setMarkNotFixedSaving(false);
    }
  }

  function cancelMarkNotFixed() {
    if (markNotFixedSaving) return;
    setMarkNotFixedDialogOpen(false);
    setMarkNotFixedIdempotencyKey(null);
    setMarkNotFixedError(null);
  }

  function requestMarkFixed() {
    if (!detail || detail.status !== "IN_PROGRESS" || markFixedSaving) return;
    setMarkFixedError(null);
    setMarkFixedIdempotencyKey((current) => current ?? crypto.randomUUID());
    setMarkFixedDialogOpen(true);
  }

  async function confirmMarkFixed(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      detail.status !== "IN_PROGRESS" ||
      markFixedSaving ||
      !markFixedIdempotencyKey
    ) {
      return false;
    }

    setMarkFixedSaving(true);
    setMarkFixedError(null);
    try {
      const result = await markServiceOrderFixed(
        serviceOrderId,
        credentials,
        markFixedIdempotencyKey,
      );
      setMarkFixedDialogOpen(false);
      setMarkFixedIdempotencyKey(null);
      setPartsLifecycleNotice(
        `Service order marked fixed by ${result.employeeName}.`,
      );
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setMarkFixedError(
        cause instanceof Error
          ? cause.message
          : "The ServiceOrder could not be marked fixed.",
      );
      return false;
    } finally {
      setMarkFixedSaving(false);
    }
  }

  function cancelMarkFixed() {
    if (markFixedSaving) return;
    setMarkFixedDialogOpen(false);
    setMarkFixedIdempotencyKey(null);
    setMarkFixedError(null);
  }

  function requestCancellation() {
    if (
      !detail ||
      !["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(detail.status) ||
      cancelSaving
    )
      return;
    setCancelError(null);
    setCancelIdempotencyKey((current) => current ?? crypto.randomUUID());
    setCancelDialogOpen(true);
  }

  async function confirmCancellation(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      !["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(detail.status) ||
      cancelSaving ||
      !cancelIdempotencyKey
    )
      return false;

    setCancelSaving(true);
    setCancelError(null);
    try {
      const result = await cancelServiceOrder(
        serviceOrderId,
        credentials,
        cancelIdempotencyKey,
      );
      setCancelDialogOpen(false);
      setCancelIdempotencyKey(null);
      setPartsLifecycleNotice(
        `Service order cancelled by ${result.employeeName}. ${result.releasedReservationQuantity} reserved unit(s) released.`,
      );
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setCancelError(
        cause instanceof Error
          ? cause.message
          : "The ServiceOrder could not be cancelled.",
      );
      return false;
    } finally {
      setCancelSaving(false);
    }
  }

  function dismissCancellation() {
    if (cancelSaving) return;
    setCancelDialogOpen(false);
    setCancelIdempotencyKey(null);
    setCancelError(null);
  }

  function requestPartsLifecycle(
    targetStatus: "AWAITING_PARTS" | "IN_PROGRESS",
  ) {
    if (partsLifecycleSaving) return;
    setPartsLifecycleTarget(targetStatus);
    setPartsLifecycleError(null);
    setPartsLifecycleNotice(null);
    setPartsLifecycleIdempotencyKey(crypto.randomUUID());
    setPartsLifecycleDialogOpen(true);
  }

  async function confirmPartsLifecycle(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !partsLifecycleTarget ||
      !partsLifecycleIdempotencyKey ||
      partsLifecycleSaving
    ) {
      return false;
    }

    setPartsLifecycleSaving(true);
    setPartsLifecycleError(null);
    try {
      if (partsLifecycleTarget === "AWAITING_PARTS") {
        await moveServiceOrderToAwaitingParts(
          serviceOrderId,
          credentials,
          partsLifecycleIdempotencyKey,
        );
        setPartsLifecycleNotice("Service order moved to Awaiting Parts.");
      } else {
        await resumeServiceOrderAfterParts(
          serviceOrderId,
          credentials,
          partsLifecycleIdempotencyKey,
        );
        setPartsLifecycleNotice("Service order resumed. Work is In Progress.");
      }
      setPartsLifecycleDialogOpen(false);
      setPartsLifecycleTarget(null);
      setPartsLifecycleIdempotencyKey(null);
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setPartsLifecycleError(
        cause instanceof Error
          ? cause.message
          : "The ServiceOrder status could not be changed.",
      );
      return false;
    } finally {
      setPartsLifecycleSaving(false);
    }
  }

  function cancelPartsLifecycle() {
    if (partsLifecycleSaving) return;
    setPartsLifecycleDialogOpen(false);
    setPartsLifecycleTarget(null);
    setPartsLifecycleIdempotencyKey(null);
    setPartsLifecycleError(null);
  }

  function requestRequirementEdit(
    requirementId: string,
    requiredQuantity: number,
    blocksWork: boolean,
  ) {
    if (editRequirementSaving) return;
    setEditingRequirementId(requirementId);
    setEditRequirementQuantity(String(requiredQuantity));
    setEditRequirementBlocksWork(blocksWork);
    setEditRequirementError(null);
    setEditRequirementNotice(null);
    setEditRequirementIdempotencyKey(crypto.randomUUID());
    setEditRequirementDialogOpen(true);
  }

  async function confirmRequirementEdit(
    credentials: ManagerCredentials,
  ): Promise<boolean> {
    if (
      !detail ||
      !editingRequirementId ||
      !editRequirementIdempotencyKey ||
      editRequirementSaving ||
      !["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(detail.status)
    ) {
      return false;
    }

    const requirement = detail.parts.requirements.find(
      (part) => part.requirementId === editingRequirementId,
    );
    const quantity = Number(editRequirementQuantity);
    if (
      !requirement ||
      !Number.isSafeInteger(quantity) ||
      quantity <= 0 ||
      quantity > 2147483647
    ) {
      setEditRequirementError(
        "Required quantity must be a positive whole number.",
      );
      return false;
    }
    if (quantity < requirement.coveredQuantity) {
      setEditRequirementError(
        `Required quantity cannot be lower than the ${requirement.coveredQuantity} unit(s) already covered. Release excess reservations explicitly before reducing it.`,
      );
      return false;
    }

    setEditRequirementSaving(true);
    setEditRequirementError(null);
    try {
      await updateServiceOrderPartRequirement(
        serviceOrderId,
        editingRequirementId,
        quantity,
        editRequirementBlocksWork,
        credentials,
        editRequirementIdempotencyKey,
      );
      setEditRequirementDialogOpen(false);
      setEditingRequirementId(null);
      setEditRequirementIdempotencyKey(null);
      setEditRequirementNotice(
        "Part requirement updated. Stock was not reserved or released.",
      );
      setRetryVersion((value) => value + 1);
      return true;
    } catch (cause) {
      setEditRequirementError(
        cause instanceof Error
          ? cause.message
          : "The part requirement could not be updated.",
      );
      return false;
    } finally {
      setEditRequirementSaving(false);
    }
  }

  function cancelRequirementEdit() {
    if (editRequirementSaving) return;
    setEditRequirementDialogOpen(false);
    setEditingRequirementId(null);
    setEditRequirementIdempotencyKey(null);
    setEditRequirementError(null);
  }

  if (loading) {
    return (
      <section className="service-order-detail" aria-busy="true">
        <p>Loading service order details…</p>
      </section>
    );
  }

  if (error && !detail) {
    return (
      <section className="service-order-detail">
        <p className="service-order-list-error" role="alert">
          {error}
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

  if (!detail) return null;

  const money = (amount: number) =>
    new Intl.NumberFormat("en-IE", {
      style: "currency",
      currency: detail.currencyCode,
    }).format(amount);
  const productItems = detail.items.filter(
    (item) => item.itemType === "PRODUCT",
  );
  const selectedProductItem = productItems.find(
    (item) => item.id === partRequirementItemId,
  );

  return (
    <section
      className="service-order-detail"
      aria-label={`Service order #${detail.displayNumber} details`}
    >
      <header className="service-order-detail-heading">
        <div>
          <h3>Service order #{detail.displayNumber}</h3>
          <p>
            {formatLabel(detail.status)} · Created{" "}
            {formatDate(detail.createdAtUtc)}
          </p>
        </div>
        <div className="dialog-actions">
          {["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(
            detail.status,
          ) && (
            <button
              type="button"
              className="secondary"
              onClick={() => setEditOpen(true)}
            >
              Edit Service Order
            </button>
          )}
          {["FIXED", "NOT_FIXED"].includes(detail.status) && (
            <button
              type="button"
              className="secondary"
              onClick={() => void requestPickup()}
              disabled={pickupPreviewLoading || pickupSaving}
            >
              {pickupPreviewLoading ? "Loading Pickup…" : "Record Pickup"}
            </button>
          )}
          {detail.status === "CREATED" && (
            <button
              type="button"
              onClick={requestStartWork}
              disabled={startWorkSaving}
            >
              Start Work
            </button>
          )}
          {detail.pickedAtUtc && (
            <span>Picked up {formatDate(detail.pickedAtUtc)}</span>
          )}
          {(detail.status === "CREATED" || detail.status === "IN_PROGRESS") &&
            detail.parts.requirements.some(
              (part) => part.blocksWork && part.uncoveredQuantity > 0,
            ) && (
              <button
                type="button"
                className="secondary"
                onClick={() => requestPartsLifecycle("AWAITING_PARTS")}
                disabled={partsLifecycleSaving}
              >
                Move to Awaiting Parts
              </button>
            )}
          {detail.status === "AWAITING_PARTS" &&
            detail.parts.requirements
              .filter((part) => part.blocksWork)
              .every((part) => part.uncoveredQuantity === 0) && (
              <button
                type="button"
                onClick={() => requestPartsLifecycle("IN_PROGRESS")}
                disabled={partsLifecycleSaving}
              >
                Resume Work
              </button>
            )}
          {["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(
            detail.status,
          ) && (
            <button
              type="button"
              className="danger"
              onClick={requestCancellation}
              disabled={cancelSaving}
            >
              Cancel Service Order
            </button>
          )}
          {detail.status === "IN_PROGRESS" && (
            <>
              <button
                type="button"
                onClick={requestMarkFixed}
                disabled={markFixedSaving}
              >
                Mark as Fixed
              </button>
              <button
                type="button"
                className="secondary"
                onClick={requestMarkNotFixed}
                disabled={markNotFixedSaving}
              >
                Mark Not Fixed
              </button>
            </>
          )}
        </div>
      </header>

      {editOpen && (
        <EditServiceOrderPanel
          detail={detail}
          onCancel={() => setEditOpen(false)}
          onSaved={() => {
            setEditOpen(false);
            setRetryVersion((value) => value + 1);
            setEditRequirementNotice("Service Order updated successfully.");
          }}
        />
      )}
      {error && (
        <p className="service-order-list-error" role="alert">
          {error}
        </p>
      )}
      {diagnosisNotice && (
        <p className="service-order-list-notice" role="status">
          {diagnosisNotice}
        </p>
      )}
      {historyNoteNotice && (
        <p className="service-order-list-notice" role="status">
          {historyNoteNotice}
        </p>
      )}
      {partRequirementNotice && (
        <p className="service-order-list-notice" role="status">
          {partRequirementNotice}
        </p>
      )}
      {reservationNotice && (
        <p className="service-order-list-notice" role="status">
          {reservationNotice}
        </p>
      )}
      {releaseNotice && (
        <p className="service-order-list-notice" role="status">
          {releaseNotice}
        </p>
      )}
      {editRequirementNotice && (
        <p className="service-order-list-notice" role="status">
          {editRequirementNotice}
        </p>
      )}
      {partsLifecycleNotice && (
        <p className="service-order-list-notice" role="status">
          {partsLifecycleNotice}
        </p>
      )}
      {partsLifecycleError && (
        <p className="service-order-list-error" role="alert">
          {partsLifecycleError}
        </p>
      )}

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-customer-${detail.id}`}
      >
        <h4 id={`service-order-customer-${detail.id}`}>Customer and device</h4>
        <div className="service-order-detail-grid">
          <div>
            <strong>{detail.customer.displayName}</strong>
            <span>{detail.customer.phone}</span>
            {detail.customer.email && <span>{detail.customer.email}</span>}
          </div>
          <div>
            <strong>
              {detail.device.brand} {detail.device.model}
            </strong>
            <span>Serial number: {detail.device.serialNumber}</span>
            {detail.badSector !== null && (
              <span>Bad sector: {detail.badSector}</span>
            )}
          </div>
        </div>
      </section>

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-items-${detail.id}`}
      >
        <h4 id={`service-order-items-${detail.id}`}>Items and faults</h4>
        {detail.items.length === 0 ? (
          <p>No active items.</p>
        ) : (
          <ul className="service-order-detail-list">
            {detail.items.map((item) => (
              <li key={item.id}>
                <div>
                  <strong>{item.nameSnapshot}</strong>
                  {item.descriptionSnapshot && (
                    <span>{item.descriptionSnapshot}</span>
                  )}
                  <small>
                    {item.quantity} × {money(item.unitPrice)} ·{" "}
                    {formatLabel(item.itemType)}
                  </small>
                </div>
                <strong>{money(item.lineTotal)}</strong>
              </li>
            ))}
          </ul>
        )}
        {detail.faults.length > 0 && (
          <ul className="service-order-detail-faults">
            {detail.faults.map((fault) => (
              <li key={fault.id}>{fault.descriptionSnapshot}</li>
            ))}
          </ul>
        )}
        {detail.technicalOutcome && (
          <p>Technical outcome: {formatLabel(detail.technicalOutcome)}</p>
        )}
      </section>

      {detail.status === "IN_PROGRESS" && (
        <section
          className="service-order-detail-section"
          aria-labelledby={`service-order-diagnosis-${detail.id}`}
        >
          <h4 id={`service-order-diagnosis-${detail.id}`}>
            Technical diagnosis
          </h4>
          <form
            className="auth-form"
            onSubmit={(event) => {
              event.preventDefault();
              requestDiagnosis();
            }}
          >
            <label className="auth-field">
              Diagnosis observation
              <textarea
                rows={4}
                maxLength={5000}
                value={diagnosisDescription}
                onChange={(event) => {
                  setDiagnosisDescription(event.currentTarget.value);
                  setDiagnosisIdempotencyKey(null);
                  setDiagnosisError(null);
                }}
                placeholder="Record the technical findings..."
                required
              />
            </label>
            <p className="form-help">
              Diagnosis entries are append-only. Add a new observation to
              clarify or correct an earlier entry.
            </p>
            {diagnosisError && (
              <p className="auth-error" role="alert">
                {diagnosisError}
              </p>
            )}
            <div className="dialog-actions">
              <button
                type="submit"
                disabled={diagnosisSaving || !diagnosisDescription.trim()}
              >
                Record diagnosis
              </button>
            </div>
          </form>
        </section>
      )}

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-parts-${detail.id}`}
      >
        <h4 id={`service-order-parts-${detail.id}`}>Parts and stock</h4>
        {detail.parts.requirements.length === 0 ? (
          <p>No part requirements recorded.</p>
        ) : (
          <ul className="service-order-detail-list">
            {detail.parts.requirements.map((part) => (
              <li key={part.requirementId}>
                <div>
                  <strong>{part.productName}</strong>
                  <span>
                    Status: {formatLabel(part.status)}
                    {part.blocksWork ? " · Blocks work" : ""}
                  </span>
                  <small>
                    Required {part.requiredQuantity} · Covered{" "}
                    {part.coveredQuantity} · Uncovered {part.uncoveredQuantity}
                  </small>
                  <small>
                    Reserved {part.activeReservedQuantity} · Consumed{" "}
                    {part.consumedQuantity} · Reversed {part.reversedQuantity} ·
                    Released {part.releasedQuantity}
                  </small>
                  {["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(
                    detail.status,
                  ) && (
                    <div className="dialog-actions">
                      <button
                        className="secondary"
                        type="button"
                        onClick={() =>
                          requestRequirementEdit(
                            part.requirementId,
                            part.requiredQuantity,
                            part.blocksWork,
                          )
                        }
                        disabled={editRequirementSaving}
                      >
                        Edit requirement
                      </button>
                    </div>
                  )}
                  {["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(
                    detail.status,
                  ) &&
                    part.uncoveredQuantity > 0 && (
                      <form
                        className="auth-form"
                        onSubmit={(event) => {
                          event.preventDefault();
                          requestPartReservation(
                            part.requirementId,
                            part.uncoveredQuantity,
                          );
                        }}
                      >
                        <label className="auth-field">
                          Quantity to reserve
                          <input
                            type="number"
                            min={1}
                            max={part.uncoveredQuantity}
                            step={1}
                            value={
                              reservationQuantities[part.requirementId] ??
                              String(part.uncoveredQuantity)
                            }
                            onChange={(event) => {
                              setReservationQuantities((current) => ({
                                ...current,
                                [part.requirementId]: event.currentTarget.value,
                              }));
                              setReservationError(null);
                            }}
                            required
                          />
                        </label>
                        <p className="form-help">
                          Allocation may be partial when less unreserved stock
                          is available than requested.
                        </p>
                        {reservationRequirementId === part.requirementId &&
                          reservationError && (
                            <p className="auth-error" role="alert">
                              {reservationError}
                            </p>
                          )}
                        <div className="dialog-actions">
                          <button type="submit" disabled={reservationSaving}>
                            Reserve stock
                          </button>
                        </div>
                      </form>
                    )}
                  {["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(
                    detail.status,
                  ) &&
                    part.activeReservedQuantity > 0 && (
                      <form
                        className="auth-form"
                        onSubmit={(event) => {
                          event.preventDefault();
                          requestReservationRelease(
                            part.requirementId,
                            part.activeReservedQuantity,
                          );
                        }}
                      >
                        <label className="auth-field">
                          Quantity to release
                          <input
                            type="number"
                            min={1}
                            max={part.activeReservedQuantity}
                            step={1}
                            value={
                              releaseQuantities[part.requirementId] ??
                              String(part.activeReservedQuantity)
                            }
                            onChange={(event) => {
                              setReleaseQuantities((current) => ({
                                ...current,
                                [part.requirementId]: event.currentTarget.value,
                              }));
                              setReleaseError(null);
                            }}
                            required
                          />
                        </label>
                        {releaseRequirementId === part.requirementId &&
                          releaseError && (
                            <p className="auth-error" role="alert">
                              {releaseError}
                            </p>
                          )}
                        <p className="form-help">
                          Releasing a reservation makes the units available
                          again without changing on-hand stock.
                        </p>
                        <div className="dialog-actions">
                          <button type="submit" disabled={releaseSaving}>
                            Release reservation
                          </button>
                        </div>
                      </form>
                    )}
                </div>
              </li>
            ))}
          </ul>
        )}
        {["CREATED", "IN_PROGRESS", "AWAITING_PARTS"].includes(
          detail.status,
        ) && (
          <>
            {productItems.length > 0 ? (
              <form
                className="auth-form"
                onSubmit={(event) => {
                  event.preventDefault();
                  requestPartRequirement();
                }}
              >
                <label className="auth-field">
                  Product line
                  <select
                    value={partRequirementItemId}
                    onChange={(event) => {
                      setPartRequirementItemId(event.currentTarget.value);
                      setPartRequirementIdempotencyKey(null);
                      setPartRequirementError(null);
                    }}
                    required
                  >
                    <option value="">Select a Product line</option>
                    {productItems.map((item) => (
                      <option key={item.id} value={item.id}>
                        {item.nameSnapshot}
                      </option>
                    ))}
                  </select>
                </label>
                <label className="auth-field">
                  Required quantity
                  <input
                    type="number"
                    min={1}
                    max={selectedProductItem?.quantity}
                    step={1}
                    value={partRequirementQuantity}
                    onChange={(event) => {
                      setPartRequirementQuantity(event.currentTarget.value);
                      setPartRequirementIdempotencyKey(null);
                      setPartRequirementError(null);
                    }}
                    required
                  />
                </label>
                <label className="auth-field">
                  <input
                    type="checkbox"
                    checked={partRequirementBlocksWork}
                    onChange={(event) => {
                      setPartRequirementBlocksWork(event.currentTarget.checked);
                      setPartRequirementIdempotencyKey(null);
                    }}
                  />
                  Blocks work
                </label>
                <p className="form-help">
                  Recording a requirement adds demand only. Stock must be
                  reserved separately.
                </p>
                {partRequirementError && (
                  <p className="auth-error" role="alert">
                    {partRequirementError}
                  </p>
                )}
                <div className="dialog-actions">
                  <button type="submit" disabled={partRequirementSaving}>
                    Add part requirement
                  </button>
                </div>
              </form>
            ) : (
              <p>
                Add a Product line to this service order before recording a part
                requirement.
              </p>
            )}
          </>
        )}
      </section>

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-financial-${detail.id}`}
      >
        <h4 id={`service-order-financial-${detail.id}`}>Financial details</h4>
        <ServiceOrderFinancialDetailsPanel
          serviceOrderId={detail.id}
          initialDetails={detail.financial}
        />
      </section>

      <ServiceOrderPhysicalReturnsPanel
        detail={detail}
        onChanged={() => setRetryVersion((value) => value + 1)}
      />

      <section
        className="service-order-detail-section"
        aria-labelledby={`service-order-history-${detail.id}`}
      >
        <h4 id={`service-order-history-${detail.id}`}>History</h4>
        <form
          className="auth-form"
          onSubmit={(event) => {
            event.preventDefault();
            requestHistoryNote();
          }}
        >
          <label className="auth-field">
            Add a History note
            <textarea
              rows={3}
              maxLength={1000}
              value={historyNoteDescription}
              onChange={(event) => {
                setHistoryNoteDescription(event.currentTarget.value);
                setHistoryNoteError(null);
              }}
              placeholder="Record an operational update..."
              required
            />
          </label>
          <p className="form-help">
            Notes are append-only. Add a new note to clarify or correct an
            earlier entry.
          </p>
          {historyNoteError && (
            <p className="auth-error" role="alert">
              {historyNoteError}
            </p>
          )}
          <div className="dialog-actions">
            <button
              type="submit"
              disabled={historyNoteSaving || !historyNoteDescription.trim()}
            >
              Add note
            </button>
          </div>
        </form>
        <ServiceOrderHistoryTimeline entries={detail.history.items} />
        {detail.history.nextCursor && (
          <button
            className="secondary"
            type="button"
            onClick={() => void loadMoreHistory()}
            disabled={loadingMore}
          >
            {loadingMore ? "Loading History…" : "Load more History"}
          </button>
        )}
      </section>
      <ManagerCredentialsDialog
        open={diagnosisDialogOpen}
        busy={diagnosisSaving}
        error={diagnosisError}
        credentialRole="Employee"
        onCancel={cancelDiagnosis}
        onSubmit={confirmDiagnosis}
      />
      <ManagerCredentialsDialog
        open={historyNoteDialogOpen}
        busy={historyNoteSaving}
        error={historyNoteError}
        credentialRole="Employee"
        onCancel={cancelHistoryNote}
        onSubmit={confirmHistoryNote}
      />
      <ManagerCredentialsDialog
        open={partRequirementDialogOpen}
        busy={partRequirementSaving}
        error={partRequirementError}
        credentialRole="Employee"
        onCancel={cancelPartRequirement}
        onSubmit={confirmPartRequirement}
      />
      <ManagerCredentialsDialog
        open={reservationDialogOpen}
        busy={reservationSaving}
        error={reservationError}
        credentialRole="Employee"
        onCancel={cancelPartReservation}
        onSubmit={confirmPartReservation}
      />
      <ManagerCredentialsDialog
        open={releaseDialogOpen}
        busy={releaseSaving}
        error={releaseError}
        credentialRole="Employee"
        onCancel={cancelReservationRelease}
        onSubmit={confirmReservationRelease}
      />
      <ManagerCredentialsDialog
        open={editRequirementDialogOpen}
        busy={editRequirementSaving}
        error={editRequirementError}
        credentialRole="Employee"
        onCancel={cancelRequirementEdit}
        onSubmit={confirmRequirementEdit}
      />
      <ManagerCredentialsDialog
        open={partsLifecycleDialogOpen}
        busy={partsLifecycleSaving}
        error={partsLifecycleError}
        credentialRole="Employee"
        onCancel={cancelPartsLifecycle}
        onSubmit={confirmPartsLifecycle}
      />
      <ManagerCredentialsDialog
        open={cancelDialogOpen}
        busy={cancelSaving}
        error={cancelError}
        credentialRole="Manager or Admin"
        onCancel={dismissCancellation}
        onSubmit={confirmCancellation}
      />
      <ManagerCredentialsDialog
        open={startWorkDialogOpen}
        busy={startWorkSaving}
        error={startWorkError}
        credentialRole="Employee"
        onCancel={cancelStartWork}
        onSubmit={confirmStartWork}
      />
      {pickupPreview && (
        <div className="dialog-backdrop">
          <section
            className="credential-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="service-order-pickup-title"
          >
            <div className="credential-dialog-heading">
              <div>
                <h2 id="service-order-pickup-title">Confirm device Pickup</h2>
                <p>
                  Service order #{pickupPreview.displayNumber} ·{" "}
                  {pickupPreview.customerName}
                </p>
                <p>
                  {pickupPreview.deviceBrand} {pickupPreview.deviceModel} ·{" "}
                  {pickupPreview.deviceSerialNumber}
                </p>
              </div>
            </div>
            <p>
              Outstanding balance: {money(pickupPreview.balanceDue)}. Pickup
              does not settle or change financial balances.
            </p>
            {pickupPreview.status === "FIXED" ? (
              <p>
                Fixed Pickup does not consume, release or otherwise change stock
                reservations.
              </p>
            ) : (
              <>
                <p>
                  For each active reservation, enter the additional quantity
                  used. The unused remainder will be released.
                </p>
                {pickupPreview.activeReservations.length === 0 ? (
                  <p>
                    No active reservations. No stock disposition is required.
                  </p>
                ) : (
                  <ul className="service-order-detail-list">
                    {pickupPreview.activeReservations.map((line) => (
                      <li key={line.reservationLineId}>
                        <div>
                          <strong>{line.productName}</strong>
                          <small>
                            Remaining reserved:{" "}
                            {line.remainingActiveReservedQuantity}
                          </small>
                        </div>
                        <label className="auth-field">
                          Used quantity
                          <input
                            type="number"
                            min={0}
                            max={line.remainingActiveReservedQuantity}
                            step={1}
                            value={
                              pickupPartUsage[line.reservationLineId] ?? "0"
                            }
                            onChange={(event) => {
                              setPickupPartUsage((current) => ({
                                ...current,
                                [line.reservationLineId]:
                                  event.currentTarget.value,
                              }));
                              setPickupPreviewError(null);
                            }}
                            required
                          />
                        </label>
                        <small>
                          To release:{" "}
                          {line.remainingActiveReservedQuantity -
                            (Number(
                              pickupPartUsage[line.reservationLineId] ?? "0",
                            ) || 0)}
                        </small>
                      </li>
                    ))}
                  </ul>
                )}
              </>
            )}
            <p className="form-help">
              Pickup cannot be directly undone or cancelled. Any correction
              requires a separate auditable operation.
            </p>
            {pickupPreviewError && (
              <p className="auth-error" role="alert">
                {pickupPreviewError}
              </p>
            )}
            {pickupError && (
              <p className="auth-error" role="alert">
                {pickupError}
              </p>
            )}
            <div className="dialog-actions">
              <button
                type="button"
                className="secondary"
                onClick={cancelPickup}
                disabled={pickupSaving}
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={continuePickup}
                disabled={pickupSaving}
              >
                Continue to employee verification
              </button>
            </div>
          </section>
        </div>
      )}
      <ManagerCredentialsDialog
        open={pickupCredentialsDialogOpen}
        busy={pickupSaving}
        error={pickupError}
        credentialRole="Employee"
        onCancel={cancelPickup}
        onSubmit={confirmPickup}
      />
      <ManagerCredentialsDialog
        open={markNotFixedDialogOpen}
        busy={markNotFixedSaving}
        error={markNotFixedError}
        credentialRole="Employee"
        onCancel={cancelMarkNotFixed}
        onSubmit={confirmMarkNotFixed}
      />
      <ManagerCredentialsDialog
        open={markFixedDialogOpen}
        busy={markFixedSaving}
        error={markFixedError}
        credentialRole="Employee"
        onCancel={cancelMarkFixed}
        onSubmit={confirmMarkFixed}
      />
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
  return Number.isNaN(date.getTime()) ? value : dateFormatter.format(date);
}
