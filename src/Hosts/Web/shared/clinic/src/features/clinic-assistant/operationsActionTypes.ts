/**
 * Operations prepared-action types the review renders specially, as the clinic API stores and returns them
 * (`appointment_manage` in the Clinic operations capability, `AssistantStaffInvitation.ActionType`,
 * `AssistantStaffManagement.RemoveActionType`, `ClinicSetupAssistant.ProfileActionType`).
 */
export const operationsActionTypes = {
  appointmentManage: "appointment_manage",
  inviteMember: "invite_member",
  removeMember: "remove_member",
  updateClinicProfile: "update_clinic_profile",
} as const;

/** Appointment administration operation IDs used by its server-owned review projection. */
export const appointmentManagementOperationIds = {
  cancelReservation: "cancel_reservation",
} as const;

/** Action types carried in the legacy operations review payload. */
export const operationsReviewActionTypes = {
  cancelAppointment: "cancel_appointment",
  createShift: "create_shift",
} as const;

/** The resolved target identity added by the guarded appointment action detail response. */
export const appointmentReviewProjectionKey = "appointmentReview" as const;

export const appointmentReviewProjectionFields = [
  "patientName",
  "serviceName",
  "providerName",
  "date",
  "shiftStartTime",
  "timeZone",
  "status",
  "estimatedSessionMinutes",
] as const;

/** Appointment administration payload field names used by its raw mutation contract. */
export const appointmentManagementArgumentFields = {
  reservationId: "id",
} as const;

export interface AppointmentReviewPresentation {
  patientName: string | null;
  serviceName: string | null;
  providerName: string | null;
  date: string | null;
  shiftStartTime: string | null;
  timeZone: string | null;
  status: string | null;
  estimatedSessionMinutes: number | null;
}
