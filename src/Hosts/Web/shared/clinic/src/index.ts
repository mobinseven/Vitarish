export { observeScheduleRecovery } from "./hooks/scheduleChanges";
export { ClinicVoice, ClinicVoiceMenuItem, ClinicVoiceToolbar, useClinicVoiceAvailable } from "./features/clinic-assistant/ClinicVoice";
export type { NavigationIntent } from "./navigation";
export { useOwnerReservations } from "./hooks/appointments/reservations/useOwnerReservations";
export {
  useInsuranceProviderCredentials,
  useInsuranceProviderSetup,
} from "./hooks/settings/insurance/useInsuranceProviderSetup";
export { useClinicListDashboardAppointments } from "./api/generated/clinic/clinic";

export { DashboardPage } from "./components/dashboard/DashboardPage";
export { CheckInPage } from "./components/check-in/CheckInPage";
export { PatientListPage } from "./components/patients/list/PatientListPage";
export { PatientRecordShell, patientQuickActions } from "./components/patients/record/PatientRecordShell";
export type { PatientQuickAction } from "./components/patients/record/PatientRecordShell";
export { patientRecordTabs, toPatientRecordTab } from "./components/patients/record/patientRecordTabs";
export type { PatientRecordTab } from "./components/patients/record/patientRecordTabs";
export {
  PatientOverviewTab,
  PatientPrescriptionsTab,
  PatientProceduresTab,
  PatientSurgeriesTab,
  PatientVisitsTab,
} from "./components/patients/record/PatientRecordTabContents";
export {
  AssistantPanel,
  AssistantHeader,
  AssistantComposer,
  AssistantMessageList,
  AssistantMessage,
  AssistantActivity,
  AssistantErrorState,
} from "./features/clinic-assistant/AssistantPanel";
export { OperationsAssistantAside } from "./features/clinic-assistant/OperationsAssistantAside";
export type { OperationsAssistantAsideProps } from "./features/clinic-assistant/OperationsAssistantAside";
export { ClinicSetupHome } from "./features/clinic-setup/ClinicSetupHome";
export type { ClinicSetupHomeProps } from "./features/clinic-setup/ClinicSetupHome";
export { useClinicGetSetupProgress } from "./api/generated/clinic/clinic";
export {
  ClinicAssistantAside,
  type ClinicAssistantScope,
} from "./features/clinic-assistant/ClinicAssistantAside";
export {
  ClinicAssistantWorkspace,
  type ClinicAssistantWorkspaceProps,
} from "./features/clinic-assistant/ClinicAssistantWorkspace";
export {
  OperationsAssistantActionList,
  OperationsAssistantActionReview,
  AssistantActionList,
  AssistantActionReview,
  AssistantActionStatus,
} from "./features/clinic-assistant/AssistantActions";
export {
  AppointmentActionCard,
  PrescriptionActionCard,
  ClinicalEventActionCard,
  OperationsActionCard,
} from "./features/clinic-assistant/ActionCards";
export {
  useConfirmOperationsAssistantAction,
  useOperationsAssistantAction,
  useOperationsAssistantConversation,
  useRejectOperationsAssistantAction,
  useAssistantConversation,
  useAssistantAction,
  useConfirmAssistantAction,
  useRejectAssistantAction,
} from "./features/clinic-assistant/hooks";
export { PatientPrescriptionSubmissionSheet } from "./components/patients/prescriptions/PatientPrescriptionSubmissionSheet";
export { PatientCreatePage } from "./components/patients/create/PatientCreatePage";
export { PatientEditPage } from "./components/patients/edit/PatientEditPage";
export { PatientProcedurePage } from "./components/patients/procedures/PatientProcedurePage";
export { PatientProcedureEventPage } from "./components/patients/procedures/PatientProcedureEventPage";
export { ProcedureTemplateManagementPanel } from "./components/procedures";
export { PrescriptionTemplateWorkspace } from "./components/prescriptions/PrescriptionTemplateWorkspace";
export { OwnerShiftListPage } from "./components/appointments/shifts/OwnerShiftListPage";
export { OwnerShiftDetailPage } from "./components/appointments/shifts/OwnerShiftDetailPage";
export { OwnerShiftCreatePage } from "./components/appointments/shifts/OwnerShiftCreatePage";
export { OwnerShiftEditPage } from "./components/appointments/shifts/OwnerShiftEditPage";
export { OwnerShiftOccurrencePage } from "./components/appointments/shifts/OwnerShiftOccurrencePage";
export { OwnerReservationListPage } from "./components/appointments/reservations/OwnerReservationListPage";
export { OwnerReservationDetailPage } from "./components/appointments/reservations/OwnerReservationDetailPage";
export { VisitDateStepper } from "./components/appointments/visits/VisitDateStepper";
export { VisitResults, VisitSearchField } from "./components/appointments/visits/VisitResults";
export { emptyVisitFilters, selectVisits } from "./models/appointments/visitRows";
export type { Visit, VisitFilters } from "./models/appointments/visitRows";
export { visitPeriodRange } from "./models/appointments/visitPeriod";
export { UserShiftListPage } from "./components/user-appointments/shifts/UserShiftListPage";
export { UserShiftDetailPage } from "./components/user-appointments/shifts/UserShiftDetailPage";
export { UserReservationListPage } from "./components/user-appointments/reservations/UserReservationListPage";
export { UserReservationDetailPage } from "./components/user-appointments/reservations/UserReservationDetailPage";
export { AppointmentSettingsPage } from "./components/appointments/settings/AppointmentSettingsPage";
export { SettingsPage } from "./components/settings/SettingsPage";
export { SettingsUsersPage } from "./components/settings/users/SettingsUsersPage";
export { InsuranceProviderSettingsPage } from "./components/settings/insurance/InsuranceProviderSettingsPage";
export { InsuranceProviderAuthorizationCallbackPage } from "./components/settings/insurance/InsuranceProviderAuthorizationCallbackPage";
export { StatisticsPage } from "./components/statistics/StatisticsPage";
export { RemindersPage } from "./components/reminders/RemindersPage";
export { SurgeryCalendarPage } from "./components/surgeries/SurgeryCalendarPage";
export { SurgeryPlanPage } from "./components/surgeries/SurgeryPlanPage";
export { SurgeryDetailPage } from "./components/surgeries/SurgeryDetailPage";
export { SurgeryTypeManagementPanel } from "./components/surgeries/SurgeryTypeManagementPanel";
export { PatientSurgeriesPanel } from "./components/surgeries/PatientSurgeriesPanel";
export { SurgeryList } from "./components/surgeries/SurgeryList";
export { SurgeryStatusChip } from "./components/surgeries/SurgeryStatusChip";
export { useCanPlanSurgeries } from "./hooks/surgeries/useCanPlanSurgeries";
export { useSurgeryCalendar } from "./hooks/surgeries/useSurgeryCalendar";
export { surgeryCalendarRange, surgeryDayKey } from "./models/surgeries/surgeryCalendarRange";
export { surgeryStatuses } from "./models/surgeries/surgeryModels";
export type { Surgery, SurgeryStatus } from "./models/surgeries/surgeryModels";
export { ServiceListPage } from "./components/services/ServiceListPage";
export { ServiceDetailPage } from "./components/services/ServiceDetailPage";
export { ServiceTypeListPage } from "./components/service-types/ServiceTypeListPage";
export { ServiceTypeDetailPage } from "./components/service-types/ServiceTypeDetailPage";
export { ServiceProviderListPage } from "./components/service-providers/ServiceProviderListPage";
export { ServiceProviderDetailPage } from "./components/service-providers/ServiceProviderDetailPage";
export { patientTagClassName } from "./components/patients/tags/patientTagColor";
export { reservationStatusChipProps, reservationStatuses } from "./components/appointments/reservations/reservationStatusChip";
export type { ReservationStatusChipProps } from "./components/appointments/reservations/reservationStatusChip";

export { PatientChatHistory } from "./features/clinic-assistant/PatientChatHistory";
