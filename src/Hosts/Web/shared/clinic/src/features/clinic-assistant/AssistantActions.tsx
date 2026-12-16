"use client";

import { Button, Card, Chip, Tooltip } from "@heroui/react";
import { useQueries } from "@tanstack/react-query";
import { ActionReviewGroup, type ActionReviewItem, type ActionReviewItemState } from "@vitarish/intelligence";
import { FaIcon } from "@vitarish/ui";
import { useState } from "react";
import { clinicGetAssistantAction } from "../../api/generated/clinic/clinic";
import { ClinicAssistantActionStatus as ActionStatus } from "../../api/generated/clinic/model/clinicAssistantActionStatus";
import type { ConfirmClinicAssistantActionResponse } from "../../api/generated/clinic/model/confirmClinicAssistantActionResponse";
import { ClinicProfileActionCard, ManageActionCard, StaffInviteActionCard, StaffRemovalActionCard } from "./ManageActionCard";
import { readAppointmentReview } from "./AppointmentCancellationReview";
import { appointmentManagementOperationIds, datedShiftFailureCodes, operationsActionTypes, operationsReviewActionTypes } from "./operationsActionTypes";
import { useLocalizedText } from "../../localization";
import {
  AppointmentActionCard,
  ClinicalEventActionCard,
  DatedShiftActionCard,
  OperationsActionCard,
  PrescriptionActionCard,
  ProcedureChangeActionCard,
  SurgeryActionCard,
  readDatedShiftReview,
} from "./ActionCards";
import { isDescribableProcedureChange, isProcedureActionType } from "./procedureActionTypes";
import { asRecord } from "./actionPayload";
import { isSurgeryActionType } from "./surgeryActionTypes";
import type { AssistantAction } from "./hooks";
import {
  useConfirmAssistantAction,
  useConfirmOperationsAssistantAction,
  useOperationsAssistantAction,
  useAssistantAction,
  useRejectOperationsAssistantAction,
  useRejectAssistantAction,
  useReviseOperationsAssistantAction,
  operationsAssistantActionQueryKey,
} from "./hooks";
import {
  AssistantActivity,
  AssistantErrorState,
} from "./AssistantStates";

type ConfirmedActionCallback = (action: AssistantAction, receipt: ConfirmClinicAssistantActionResponse) => void;

export function AssistantActionStatus({
  status,
  failure,
}: {
  status: AssistantAction["status"];
  failure?: string | null;
}) {
  const { t } = useLocalizedText();
  const label = t(`clinic.clinicAssistant.status.${status.toLowerCase()}`);
  if (status === ActionStatus.Completed) {
    return (
      <div role="status">
        <Chip color="success" size="lg" variant="soft">
          <FaIcon icon="check" aria-hidden="true" />
          <Chip.Label>{label}</Chip.Label>
        </Chip>
      </div>
    );
  }

  return (
    <div role="status" aria-live="polite" className="text-sm font-medium">
      {status === ActionStatus.Failed ? <FaIcon icon="triangle-exclamation" className="me-2" aria-hidden="true" /> : <FaIcon icon="circle-info" className="me-2" aria-hidden="true" />}
      {label}
      {failure ? (
        <p className="mt-1 font-normal text-danger">{failure}</p>
      ) : null}
    </div>
  );
}

export function AssistantActionReview({
  action,
  patientId,
  onConfirmed,
}: {
  action: AssistantAction;
  patientId: string;
  onConfirmed?: ConfirmedActionCallback;
}) {
  const { t } = useLocalizedText();
  const confirm = useConfirmAssistantAction(patientId);
  const reject = useRejectAssistantAction(patientId);
  const [requestError, setRequestError] = useState(false);
  const pending = confirm.isPending || reject.isPending;
  const payload = asRecord(action.reviewPayload);
  const completed = action.status === ActionStatus.Completed;
  const expiresAt = completed ? undefined : action.expiresAt;
  const isAppointment = action.actionType === "create_appointment";
  const isPrescription = action.actionType === "create_prescription";
  const isClinicalEvent = action.actionType === "add_clinical_event";
  const isProcedureChange = isProcedureActionType(action.actionType);
  const surgeryActionType = isSurgeryActionType(action.actionType) ? action.actionType : null;
  const confirmLabel = surgeryActionType
    ? t("clinic.surgeries.assistant.confirm")
    : isAppointment
    ? t("clinic.clinicAssistant.actions.confirmAppointment")
    : isPrescription
      ? t("clinic.clinicAssistant.actions.confirmPrescription")
      : isClinicalEvent
        ? t("clinic.clinicAssistant.actions.confirmClinicalEvent")
        : isProcedureChange && isDescribableProcedureChange(action.reviewPayload)
          ? t("clinic.clinicAssistant.procedureChange.confirm")
          : null;
  const review = surgeryActionType ? (
    <SurgeryActionCard actionType={surgeryActionType} payload={payload} expiresAt={expiresAt} />
  ) : isAppointment ? (
    <AppointmentActionCard payload={payload} expiresAt={expiresAt} />
  ) : isPrescription ? (
    <PrescriptionActionCard payload={payload} expiresAt={expiresAt} />
  ) : isClinicalEvent ? (
    <ClinicalEventActionCard payload={payload} expiresAt={expiresAt} />
  ) : isProcedureChange ? (
    <ProcedureChangeActionCard payload={payload} expiresAt={expiresAt} />
  ) : null;

  const update = async (kind: "confirm" | "reject") => {
    setRequestError(false);
    try {
      if (kind === "confirm") {
        const receipt = await confirm.mutateAsync(action.actionId);
        onConfirmed?.(action, receipt);
      } else await reject.mutateAsync(action.actionId);
    } catch {
      // A transport failure does not change the authoritative business status.
      setRequestError(true);
    }
  };

  return (
    <Card>
      <Card.Header className={completed ? "flex flex-col-reverse items-start gap-2" : "flex justify-between gap-3"}>
        <Card.Title>{action.capability}</Card.Title>
        <AssistantActionStatus
          status={pending ? ActionStatus.Confirming : action.status}
          failure={action.failure?.message}
        />
      </Card.Header>
      <Card.Content className="space-y-4">
        {review ?? (
          <p role="alert" className="text-sm text-danger">
            {t("clinic.clinicAssistant.actionUnavailable")}
          </p>
        )}
        {requestError ? (
          <p role="alert" className="text-sm text-danger">
            {t("clinic.clinicAssistant.actionError")}
          </p>
        ) : null}
        {action.status === ActionStatus.Proposed && confirmLabel ? (
          <div className="flex flex-wrap gap-2">
            <Tooltip>
              <Button
                variant="primary"
                isDisabled={pending}
                onPress={() => void update("confirm")}
              >
                <FaIcon icon="check" aria-hidden="true" />
                {confirmLabel}
              </Button>
              <Tooltip.Content>{confirmLabel}</Tooltip.Content>
            </Tooltip>
            <Tooltip>
              <Button
                variant="outline"
                isDisabled={pending}
                onPress={() => void update("reject")}
              >
                <FaIcon icon="xmark" aria-hidden="true" />
                {t("clinic.clinicAssistant.actions.reject")}
              </Button>
              <Tooltip.Content>
                {t("clinic.clinicAssistant.actions.reject")}
              </Tooltip.Content>
            </Tooltip>
          </div>
        ) : null}
      </Card.Content>
    </Card>
  );
}

function AssistantActionLoader({
  patientId,
  actionId,
  onConfirmed,
}: {
  patientId: string;
  actionId: string;
  onConfirmed?: ConfirmedActionCallback;
}) {
  const action = useAssistantAction(patientId, actionId);
  if (action.isLoading) return <AssistantActivity />;
  if (action.error || !action.data)
    return <AssistantErrorState onRetry={() => void action.refetch()} />;
  return (
    <AssistantActionReview patientId={patientId} action={action.data} onConfirmed={onConfirmed} />
  );
}

export function AssistantActionList({
  patientId,
  actionIds,
  onConfirmed,
}: {
  patientId: string;
  actionIds: string[];
  onConfirmed?: ConfirmedActionCallback;
}) {
  return (
    <div className="flex flex-col gap-3">
      {actionIds.map((actionId) => (
        <AssistantActionLoader
          key={actionId}
          patientId={patientId}
          actionId={actionId}
          onConfirmed={onConfirmed}
        />
      ))}
    </div>
  );
}

export function OperationsAssistantActionReview({
  action,
  onReplaced,
  onConfirmed,
}: {
  action: AssistantAction;
  onConfirmed?: ConfirmedActionCallback;
  /** Called when the owner's edit replaced this proposal with a new one. */
  onReplaced?: (originalId: string, replacementId: string) => void;
}) {
  const { t } = useLocalizedText();
  const confirm = useConfirmOperationsAssistantAction();
  const reject = useRejectOperationsAssistantAction();
  const revise = useReviseOperationsAssistantAction();
  const [requestError, setRequestError] = useState(false);
  const pending = confirm.isPending || reject.isPending;
  const payload = asRecord(action.reviewPayload);
  const isCancellation = action.actionType === operationsReviewActionTypes.cancelAppointment ||
    (action.actionType === operationsActionTypes.appointmentManage &&
      payload.operation === appointmentManagementOperationIds.cancelReservation);
  const isDatedShift = action.actionType === operationsActionTypes.changeShiftOccurrence;
  const failureCode = action.failure?.code;
  const datedFailure = isDatedShift && failureCode && Object.hasOwn(datedShiftFailureCodes, failureCode)
    ? t(datedShiftFailureCodes[failureCode as keyof typeof datedShiftFailureCodes]) : undefined;
  const canConfirm = (!isDatedShift || readDatedShiftReview(payload) !== null) && (!isCancellation ||
    ((action.actionType !== operationsReviewActionTypes.cancelAppointment || payload.actionType === action.actionType) &&
      readAppointmentReview(payload) !== null));
  const completed = action.status === ActionStatus.Completed;
  const expiresAt = completed ? undefined : action.expiresAt;
  const update = async (kind: "confirm" | "reject") => {
    setRequestError(false);
    try {
      if (kind === "confirm") {
        const receipt = await confirm.mutateAsync(action.actionId);
        onConfirmed?.(action, receipt);
      } else await reject.mutateAsync(action.actionId);
    } catch {
      setRequestError(true);
    }
  };
  return (
    <Card>
      <Card.Header className={completed ? "flex flex-col-reverse items-start gap-2" : "flex justify-between gap-3"}>
        <Card.Title>{action.actionType === operationsActionTypes.inviteMember ? t("clinic.operationsAssistant.invite.title")
          : action.actionType === operationsActionTypes.removeMember ? t("clinic.operationsAssistant.removeMember.title")
          : action.actionType === operationsActionTypes.updateClinicProfile ? t("clinic.operationsAssistant.clinicProfile.title")
          : isDatedShift ? t("clinic.operationsAssistant.shiftReview.title")
          : t("clinic.operationsAssistant.reviewTitle")}</Card.Title>
        <AssistantActionStatus status={pending ? ActionStatus.Confirming : action.status} failure={datedFailure ?? action.failure?.message} />
      </Card.Header>
      <Card.Content className="space-y-4">
        {isCancellation && action.status === ActionStatus.Completed ? null : isSurgeryActionType(action.actionType) ? (
          <SurgeryActionCard actionType={action.actionType} payload={payload} expiresAt={expiresAt} />
        ) : isProcedureActionType(action.actionType) ? (
          <ProcedureChangeActionCard payload={payload} expiresAt={expiresAt} />
        ) : action.actionType === operationsActionTypes.appointmentManage ? (
          <ManageActionCard
            reviewPayload={action.reviewPayload}
            onRevise={action.status === ActionStatus.Proposed && !pending && !isCancellation ? async (argumentsJson) => {
              const replacement = await revise.mutateAsync({ actionId: action.actionId, argumentsJson });
              onReplaced?.(action.actionId, replacement.actionId);
            } : undefined}
          />
        ) : action.actionType === operationsActionTypes.inviteMember ? (
          <StaffInviteActionCard
            reviewPayload={action.reviewPayload}
            onRevise={action.status === ActionStatus.Proposed && !pending ? async (argumentsJson) => {
              const replacement = await revise.mutateAsync({ actionId: action.actionId, argumentsJson });
              onReplaced?.(action.actionId, replacement.actionId);
            } : undefined}
          />
        ) : action.actionType === operationsActionTypes.removeMember ? (
          <StaffRemovalActionCard reviewPayload={action.reviewPayload} />
        ) : action.actionType === operationsActionTypes.updateClinicProfile ? (
          <ClinicProfileActionCard reviewPayload={action.reviewPayload} />
        ) : isDatedShift ? (
          <DatedShiftActionCard payload={payload} expiresAt={expiresAt} />
        ) : (
          <OperationsActionCard payload={payload} expiresAt={expiresAt} preparedActionType={action.actionType} />
        )}
        {requestError && !completed ? <p role="alert" className="text-sm text-danger">{t(isDatedShift
          ? "clinic.operationsAssistant.shiftReview.uncertain" : "clinic.operationsAssistant.actionError")}</p> : null}
        {action.status === ActionStatus.Proposed && (!isProcedureActionType(action.actionType) || isDescribableProcedureChange(action.reviewPayload)) ? (
          <div className="flex flex-wrap gap-2">
            {canConfirm ? (
              <Tooltip><Button variant="primary" isDisabled={pending} onPress={() => void update("confirm")}><FaIcon icon="check" aria-hidden="true" />{t("clinic.operationsAssistant.confirm")}</Button><Tooltip.Content>{t("clinic.operationsAssistant.confirm")}</Tooltip.Content></Tooltip>
            ) : null}
            <Tooltip><Button variant="outline" isDisabled={pending} onPress={() => void update("reject")}><FaIcon icon="xmark" aria-hidden="true" />{t("clinic.operationsAssistant.reject")}</Button><Tooltip.Content>{t("clinic.operationsAssistant.reject")}</Tooltip.Content></Tooltip>
          </div>
        ) : null}
      </Card.Content>
    </Card>
  );
}

function OperationsAssistantActionLoader({ actionId, onConfirmed }: { actionId: string; onConfirmed?: ConfirmedActionCallback }) {
  const action = useOperationsAssistantAction(actionId);
  if (action.isLoading) return <AssistantActivity />;
  if (action.error || !action.data) return <AssistantErrorState onRetry={() => void action.refetch()} />;
  return <OperationsAssistantActionReview action={action.data} onConfirmed={onConfirmed} />;
}

export function OperationsAssistantActionList({ actionIds, onConfirmed }: { actionIds: string[]; onConfirmed?: ConfirmedActionCallback }) {
  return <div className="flex flex-col gap-3">{actionIds.map((actionId) => <OperationsAssistantActionLoader key={actionId} actionId={actionId} onConfirmed={onConfirmed} />)}</div>;
}

function reviewState(action: AssistantAction): ActionReviewItemState {
  switch (action.status) {
    case ActionStatus.Proposed: return "pending";
    case ActionStatus.Completed: return "done";
    case ActionStatus.Failed: return "failed";
    default: return "closed";
  }
}

/** Everything one operations reply prepared, reviewed together and confirmed one by one (ADR-0022). */
export function OperationsActionGroup({
  actionIds,
  onReplaced,
}: {
  actionIds: readonly string[];
  onReplaced?: (originalId: string, replacementId: string) => void;
}) {
  const confirm = useConfirmOperationsAssistantAction();
  const queries = useQueries({
    queries: actionIds.map((actionId) => ({
      queryKey: operationsAssistantActionQueryKey(actionId),
      queryFn: ({ signal }: { signal: AbortSignal }) => clinicGetAssistantAction(actionId, undefined, signal),
      staleTime: 0,
    })),
  });
  if (queries.some((query) => query.isLoading)) return <AssistantActivity />;
  const failed = queries.find((query) => query.error || !query.data);
  if (failed) return <AssistantErrorState onRetry={() => void failed.refetch()} />;
  const items: ActionReviewItem[] = queries.map((query) => {
    const action = query.data!;
    return {
      id: action.actionId,
      state: reviewState(action),
      retryable: action.failure?.retryable === true,
      content: <OperationsAssistantActionReview action={action} onReplaced={onReplaced} />,
    };
  });
  return <ActionReviewGroup items={items} confirm={async (id) => { await confirm.mutateAsync(id); }} />;
}
