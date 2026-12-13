import type { QueryClient, QueryKey } from "@tanstack/react-query";
import type { ClinicAssistantActionDetailsResponse } from "../../api/generated/clinic/model/clinicAssistantActionDetailsResponse";
import { ClinicAssistantActionStatus } from "../../api/generated/clinic/model/clinicAssistantActionStatus";
import type { ConfirmClinicAssistantActionResponse } from "../../api/generated/clinic/model/confirmClinicAssistantActionResponse";
import { refreshReservations, refreshShifts, refreshSurgeries } from "../../hooks/scheduleChanges";
import { operationsActionTypes, operationsReviewActionTypes } from "./operationsActionTypes";
import { isSurgeryActionType } from "./surgeryActionTypes";

export function refreshConfirmedAction(
  client: QueryClient,
  key: QueryKey,
  receipt: ConfirmClinicAssistantActionResponse,
) {
  if (receipt.status !== ClinicAssistantActionStatus.Completed) return;
  const detail = client.getQueryData<ClinicAssistantActionDetailsResponse>(key);
  if (detail?.actionId === receipt.actionId) return refreshActionEffects(client, detail.actionType);
}

export function refreshActionEffects(client: QueryClient, actionType: string) {
  if (isSurgeryActionType(actionType)) return refreshSurgeries(client);
  if (actionType === operationsActionTypes.changeShiftOccurrence ||
      actionType === operationsReviewActionTypes.createShift) return refreshShifts(client);
  if (actionType === operationsActionTypes.appointmentManage ||
      actionType === operationsReviewActionTypes.cancelAppointment) {
    return refreshReservations(client);
  }
}
