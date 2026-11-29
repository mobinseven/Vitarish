import type { ReactNode } from "react";
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  OperationsAssistantActionReview,
  AssistantActionReview,
} from "../features/clinic-assistant/AssistantActions";
import type { AssistantAction } from "../features/clinic-assistant/hooks";
import {
  appointmentManagementOperationIds,
  appointmentManagementArgumentFields,
  appointmentReviewProjectionKey,
  operationsActionTypes,
  operationsReviewActionTypes,
  type AppointmentReviewPresentation,
} from "../features/clinic-assistant/operationsActionTypes";
import { formatDate, formatTimeOfDay, LocalizationProvider, clinicMessageCatalogs } from "../localization";

const confirm = vi.fn();
const reject = vi.fn();
const confirmOperation = vi.fn();
const rejectOperation = vi.fn();
const reviseOperation = vi.fn();
vi.mock("../features/clinic-assistant/hooks", () => ({
  useConfirmAssistantAction: () => ({
    mutateAsync: confirm,
    isPending: false,
  }),
  useRejectAssistantAction: () => ({
    mutateAsync: reject,
    isPending: false,
  }),
  useAssistantAction: vi.fn(),
  useConfirmOperationsAssistantAction: () => ({
    mutateAsync: confirmOperation,
    isPending: false,
  }),
  useRejectOperationsAssistantAction: () => ({
    mutateAsync: rejectOperation,
    isPending: false,
  }),
  useOperationsAssistantAction: vi.fn(),
  useReviseOperationsAssistantAction: () => ({ mutateAsync: reviseOperation, isPending: false }),
  operationsAssistantActionQueryKey: (actionId: string) => ["operations-action", actionId],
}));
vi.mock("@vitarish/ui", () => ({
  FaIcon: ({ icon }: { icon: string }) => (
    <span data-icon={icon} aria-hidden="true" />
  ),
}));

const common = {
  actions: { cancel: "Cancel", save: "Save", delete: "Delete" },
  values: { notAvailable: "Not available", unknown: "Unknown" },
  states: { loading: "Loading" },
};
function Wrapper({ children }: { children: ReactNode }) {
  return (
    <LocalizationProvider
      locale="en"
      messages={{ ...clinicMessageCatalogs.en, common }}
    >
      {children}
    </LocalizationProvider>
  );
}
function action(
  actionId: string,
  capability: string,
  actionType: string,
): AssistantAction {
  return {
    actionId,
    agentRunId: "run-1",
    conversationId: "conversation-1",
    capability,
    actionType,
    status: "Proposed",
    reviewPayload: actionType.includes("appointment")
      ? { slot: { service: actionId } }
      : { templateName: actionId, items: [] },
    expiresAt: "2026-08-01T12:00:00Z",
    completionPayload: null,
    failure: null,
  };
}

describe("clinic-assistant independent actions", () => {
  beforeEach(() => {
    confirm.mockReset();
    reject.mockReset();
    confirmOperation.mockReset();
    rejectOperation.mockReset();
    reviseOperation.mockReset();
  });

  it("renders and decides an operations proposal from authoritative review data", async () => {
    confirmOperation.mockResolvedValue({
      actionId: "shift-1",
      status: "Completed",
    });
    render(
      <OperationsAssistantActionReview
        action={{
          actionId: "shift-1",
          agentRunId: "run-operations",
          conversationId: "conversation-operations",
          capability: "Operations",
          actionType: "create_shift",
          status: "Proposed",
          reviewPayload: {
            actionType: "create_shift",
            shift: {
              serviceName: "General consultation",
              serviceProviderName: "Dr Test",
              startTime: "09:00",
              endTime: "10:00",
              timeZone: "Asia/Tehran",
            },
          },
          expiresAt: "2026-08-01T12:00:00Z",
          completionPayload: null,
          failure: null,
        }}
      />,
      { wrapper: Wrapper },
    );

    expect(screen.getByText("Create shift")).toBeInTheDocument();
    expect(screen.getByText("General consultation")).toBeInTheDocument();
    expect(screen.getByText("Dr Test")).toBeInTheDocument();
    expect(screen.getByText("09:00–10:00")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Confirm action" }));

    await waitFor(() =>
      expect(confirmOperation).toHaveBeenCalledWith("shift-1"),
    );
    expect(confirm).not.toHaveBeenCalled();
  });
  afterEach(cleanup);

  it("shows the server-resolved composite cancellation target and excludes the display projection from edits", async () => {
    reviseOperation.mockResolvedValue({ actionId: "cancel-composite-revised" });
    const reservationId = "opaque-reservation-id";
    const appointmentReview: AppointmentReviewPresentation = {
      patientName: "Sara Amini",
      serviceName: "General consultation",
      providerName: "Dr. Mina",
      date: "2030-01-02",
      shiftStartTime: "09:30",
      timeZone: "Asia/Tehran",
      status: "Confirmed",
      estimatedSessionMinutes: 30,
    };
    render(
      <OperationsAssistantActionReview
        action={{
          actionId: "cancel-composite",
          agentRunId: "run-cancel-composite",
          conversationId: "conversation-cancel-composite",
          capability: "Operations",
          actionType: operationsActionTypes.appointmentManage,
          status: "Proposed",
          reviewPayload: {
            operation: appointmentManagementOperationIds.cancelReservation,
            payload: { [appointmentManagementArgumentFields.reservationId]: reservationId },
            [appointmentReviewProjectionKey]: appointmentReview,
          },
          expiresAt: "2030-01-01T12:00:00Z",
          completionPayload: null,
          failure: null,
        }}
      />,
      { wrapper: Wrapper },
    );

    const target = screen.getByRole("group", { name: "Appointment targeted for cancellation" });
    expect(within(target).getByText("Sara Amini")).toBeInTheDocument();
    expect(within(target).getByText("General consultation")).toBeInTheDocument();
    expect(within(target).getByText("Dr. Mina")).toBeInTheDocument();
    expect(within(target).getByText(formatDate("2030-01-02", "en"))).toBeInTheDocument();
    expect(within(target).getByText(formatTimeOfDay("09:30", "en"))).toBeInTheDocument();
    expect(within(target).getByText("Confirmed")).toBeInTheDocument();
    expect(screen.queryByText(reservationId)).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Edit" }));
    const recordEditor = screen.getByRole("textbox", { name: "Record" });
    expect(recordEditor).toHaveValue(reservationId);
    fireEvent.change(recordEditor, { target: { value: "edited-reservation-id" } });
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(reviseOperation).toHaveBeenCalledWith({
      actionId: "cancel-composite",
      argumentsJson: {
        operation: appointmentManagementOperationIds.cancelReservation,
        payload: { [appointmentManagementArgumentFields.reservationId]: "edited-reservation-id" },
      },
    }));
    expect(reviseOperation.mock.calls[0][0].argumentsJson).not.toHaveProperty(appointmentReviewProjectionKey);
  });

  it("uses the persisted target in the legacy cancellation card and keeps the confirm action available", async () => {
    confirmOperation.mockResolvedValue({ actionId: "cancel-legacy", status: "Completed" });
    const appointmentReview: AppointmentReviewPresentation = {
      patientName: "Resolved patient",
      serviceName: "Consultation",
      providerName: "Dr. Mina",
      date: "2030-01-02",
      shiftStartTime: "09:30",
      timeZone: "Asia/Tehran",
      status: "Confirmed",
      estimatedSessionMinutes: 30,
    };
    render(
      <OperationsAssistantActionReview
        action={{
          actionId: "cancel-legacy",
          agentRunId: "run-cancel-legacy",
          conversationId: "conversation-cancel-legacy",
          capability: "Operations",
          actionType: operationsReviewActionTypes.cancelAppointment,
          status: "Proposed",
          reviewPayload: {
            actionType: operationsReviewActionTypes.cancelAppointment,
            patient: { displayName: "Different payload patient", maskedIdentification: "not the target" },
            [appointmentReviewProjectionKey]: appointmentReview,
          },
          expiresAt: "2030-01-01T12:00:00Z",
          completionPayload: null,
          failure: null,
        }}
      />,
      { wrapper: Wrapper },
    );

    const target = screen.getByRole("group", { name: "Appointment targeted for cancellation" });
    expect(within(target).getByText("Resolved patient")).toBeInTheDocument();
    expect(screen.queryByText("Different payload patient")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Confirm action" }));
    await waitFor(() => expect(confirmOperation).toHaveBeenCalledWith("cancel-legacy"));
  });

  it("shows explicit unavailable target state for legacy, unresolved, and mismatched cancellation reviews", () => {
    const base = (actionId: string, reviewPayload: Record<string, unknown>): AssistantAction => ({
      actionId,
      agentRunId: "run-" + actionId,
      conversationId: "conversation-" + actionId,
      capability: "Operations",
      actionType: operationsReviewActionTypes.cancelAppointment,
      status: "Proposed",
      reviewPayload,
      expiresAt: "2030-01-01T12:00:00Z",
      completionPayload: null,
      failure: null,
    });
    const appointmentReview: AppointmentReviewPresentation = {
      patientName: "Must not appear",
      serviceName: "Consultation",
      providerName: "Dr. Mina",
      date: "2030-01-02",
      shiftStartTime: "09:30",
      timeZone: "Asia/Tehran",
      status: "Confirmed",
      estimatedSessionMinutes: 30,
    };
    render(
      <div>
        <OperationsAssistantActionReview action={base("cancel-legacy-missing", { actionType: operationsReviewActionTypes.cancelAppointment })} />
        <OperationsAssistantActionReview action={base("cancel-unresolved", {
          actionType: operationsReviewActionTypes.cancelAppointment,
          [appointmentReviewProjectionKey]: null,
        })} />
        <OperationsAssistantActionReview action={base("cancel-mismatched", {
          actionType: operationsReviewActionTypes.createShift,
          [appointmentReviewProjectionKey]: appointmentReview,
        })} />
      </div>,
      { wrapper: Wrapper },
    );

    expect(screen.getAllByRole("alert")).toHaveLength(3);
    expect(screen.getAllByText("Cancellation target details unavailable")).toHaveLength(3);
    expect(screen.queryByText("Must not appear")).toBeNull();
    expect(screen.getAllByRole("button", { name: "Confirm action" })).toHaveLength(3);
  });

  it("keeps a proposal actionable when confirmation transport fails", async () => {
    confirm.mockRejectedValue(new Error("offline"));
    render(
      <AssistantActionReview
        patientId="patient-1"
        action={action("appointment-1", "Appointments", "create_appointment")}
      />,
      { wrapper: Wrapper },
    );
    fireEvent.click(
      screen.getByRole("button", { name: "Confirm appointment" }),
    );
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "The action could not be updated",
    );
    expect(screen.getByRole("status")).toHaveTextContent("Proposed");
    expect(
      screen.getByRole("button", { name: "Confirm appointment" }),
    ).toBeEnabled();
  });

  it("confirms or rejects each backend action identifier independently", async () => {
    confirm.mockResolvedValue({
      actionId: "appointment-1",
      status: "Completed",
    });
    reject.mockResolvedValue({
      actionId: "prescription-1",
      status: "Rejected",
    });
    render(
      <div>
        <AssistantActionReview
          patientId="patient-1"
          action={action("appointment-1", "Appointments", "create_appointment")}
        />
        <AssistantActionReview
          patientId="patient-1"
          action={action(
            "prescription-1",
            "Prescriptions",
            "create_prescription",
          )}
        />
      </div>,
      { wrapper: Wrapper },
    );
    fireEvent.click(
      screen.getByRole("button", { name: "Confirm appointment" }),
    );
    fireEvent.click(screen.getAllByRole("button", { name: "Reject" })[1]);
    await waitFor(() => {
      expect(confirm).toHaveBeenCalledWith("appointment-1");
      expect(reject).toHaveBeenCalledWith("prescription-1");
    });
  });

  it("preserves completed and expired cards without stale confirmation controls", () => {
    const completed = {
      ...action("appointment-1", "Appointments", "create_appointment"),
      status: "Completed" as const,
      completionPayload: { appointmentId: "reservation-42" },
    };
    const expired = {
      ...action("prescription-1", "Prescriptions", "create_prescription"),
      status: "Expired" as const,
    };
    render(
      <div>
        <AssistantActionReview patientId="patient-1" action={completed} />
        <AssistantActionReview patientId="patient-1" action={expired} />
      </div>,
      { wrapper: Wrapper },
    );
    expect(screen.getByText("Completion: reservation-42")).toBeInTheDocument();
    expect(
      screen.getAllByRole("status").map((status) => status.textContent),
    ).toEqual(
      expect.arrayContaining([
        expect.stringContaining("Completed"),
        expect.stringContaining("Expired"),
      ]),
    );
    expect(
      screen.queryByRole("button", { name: /Confirm/ }),
    ).not.toBeInTheDocument();
  });
});
