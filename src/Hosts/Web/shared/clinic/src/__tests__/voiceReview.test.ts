import { describe, expect, it } from "vitest";
import { formatDate, formatDateTime } from "../localization";
import { appointmentManagementOperationIds, operationsActionTypes, operationsReviewActionTypes } from "../features/clinic-assistant/operationsActionTypes";
import { formatAppointmentTimeOfDay } from "../features/clinic-assistant/appointmentPresentation";
import { formatClinicVoiceReview, type VoiceReviewLabels } from "../features/clinic-assistant/voiceReview";

const labels: VoiceReviewLabels = {
  booking: "Book appointment",
  move: "Reschedule appointment",
  cancellation: "Cancel appointment",
  surgeryPlan: "Plan surgery",
  surgeryTimeChange: "Change surgery time",
  previousTime: "Previous time",
  newTime: "New time",
  practiceTimeZone: timeZone => `Practice time zone: ${timeZone}`,
  location: location => `Location: ${location}`,
  duration: minutes => `${minutes} minutes`,
  team: members => `Team: ${members.join(", ")}`,
  tools: tools => `Tools: ${tools.join(", ")}`,
  reminders: reminders => `Reminders: ${reminders.join(", ")}`,
  teamMember: (name, role) => `${name}, ${role}`,
  reminder: (minutesBefore, subject) => `${minutesBefore} minutes before, ${subject}`,
};

const appointmentDetails = {
  patientName: "Sam Patient",
  serviceName: "Consultation",
  providerName: "Dr Sample",
  date: "2026-12-21",
  shiftStartTime: "10:30:00",
  timeZone: "Asia/Tehran",
  status: "pending",
  estimatedSessionMinutes: 30,
};

const surgeryPlan = (scheduledAt: string, updates: Record<string, unknown> = {}) => ({
  name: "Sample surgery",
  typeName: "Sample surgery",
  status: "planned",
  scheduledAt,
  durationMinutes: 45,
  location: "Room 2",
  team: [{ displayName: "Dr Team", role: "Surgeon" }],
  tools: ["Laser"],
  reminders: [{
    name: "Morning reminder",
    minutesBefore: 30,
    subject: "Confirm arrival",
    textBody: "PRIVATE-REMINDER-SENTINEL",
  }],
  ...updates,
});

describe("Clinic Voice action read-back", () => {
  it("speaks the localized booking operation and complete appointment details without review keys or ids", () => {
    const appointmentId = "11111111-1111-4111-8111-111111111111";
    const text = formatClinicVoiceReview({
      actionType: operationsReviewActionTypes.bookAppointment,
      appointmentReview: appointmentDetails,
      appointmentId,
    }, "en", labels);

    expect(text).toContain("Book appointment");
    expect(text).toContain("Sam Patient");
    expect(text).toContain("Consultation");
    expect(text).toContain("Dr Sample");
    expect(text).toContain(formatDate(appointmentDetails.date, "en", { dateStyle: "long", timeZone: "UTC" }));
    expect(text).toContain("10:30");
    expect(text).toContain("Asia/Tehran");
    expect(text).toContain("30 minutes");
    expect(text).not.toContain(appointmentId);
    expect(text).not.toContain("appointmentReview");
    expect(text).not.toContain("actionType");
  });

  it("reads the old and new appointment details for a move and supports the legacy booking operation", () => {
    const previousAppointmentReview = { ...appointmentDetails, date: "2026-12-19", shiftStartTime: "09:00:00" };
    const moved = formatClinicVoiceReview({
      actionType: operationsReviewActionTypes.rescheduleAppointment,
      previousAppointmentReview,
      appointmentReview: appointmentDetails,
    }, "en", labels);
    expect(moved).toContain("Reschedule appointment");
    expect(moved).toContain("Previous time");
    expect(moved).toContain("New time");
    expect(moved).toContain(formatDate(previousAppointmentReview.date, "en", { dateStyle: "long", timeZone: "UTC" }));
    expect(moved).toContain(formatDate(appointmentDetails.date, "en", { dateStyle: "long", timeZone: "UTC" }));
    expect(moved).toContain(formatAppointmentTimeOfDay(previousAppointmentReview.shiftStartTime, "en"));
    expect(moved).toContain(formatAppointmentTimeOfDay(appointmentDetails.shiftStartTime, "en"));

    const legacy = formatClinicVoiceReview({
      actionType: operationsActionTypes.appointmentManage,
      operation: appointmentManagementOperationIds.createReservation,
      appointmentReview: appointmentDetails,
    }, "en", labels);
    expect(legacy).toContain("Book appointment");
  });

  it("distinguishes cancellation from booking with the same appointment details", () => {
    const text = formatClinicVoiceReview({
      actionType: operationsReviewActionTypes.cancelAppointment,
      appointmentReview: appointmentDetails,
    }, "en", labels);

    expect(text).toContain("Cancel appointment");
    expect(text).not.toContain("Book appointment");
    expect(text).toContain("Sam Patient");
    expect(text).toContain("Asia/Tehran");
  });

  it("speaks surgery creation details in the practice timezone and deduplicates catalog labels", () => {
    const scheduledAt = "2026-12-21T06:30:00Z";
    const text = formatClinicVoiceReview({
      actionType: "create_surgery",
      patient: { displayName: "Sam Patient", maskedIdentification: "MASKED-SENTINEL" },
      timeZone: "Asia/Tehran",
      surgery: surgeryPlan(scheduledAt),
    }, "en", labels);

    expect(text).toContain("Plan surgery");
    expect(text).toContain("Sam Patient");
    expect(text?.match(/Sample surgery/gu)).toHaveLength(1);
    expect(text).toContain(formatDateTime(scheduledAt, "en", { timeZone: "Asia/Tehran" }));
    expect(text).toContain("Asia/Tehran");
    expect(text).toContain("Room 2");
    expect(text).toContain("45 minutes");
    expect(text).toContain("Dr Team, Surgeon");
    expect(text).toContain("Laser");
    expect(text).toContain("Confirm arrival");
    expect(text).not.toContain("PRIVATE-REMINDER-SENTINEL");
    expect(text).not.toContain("MASKED-SENTINEL");
    expect(text).not.toContain("scheduledAt");
  });

  it("reads only an isolated surgery time edit with both practice-local times", () => {
    const previousScheduledAt = "2026-12-21T06:30:00Z";
    const nextScheduledAt = "2026-12-22T07:15:00Z";
    const text = formatClinicVoiceReview({
      actionType: "update_surgery",
      patient: { displayName: "Sam Patient" },
      timeZone: "Asia/Tehran",
      previousSurgery: surgeryPlan(previousScheduledAt),
      surgery: surgeryPlan(nextScheduledAt),
    }, "en", labels);

    expect(text).toContain("Change surgery time");
    expect(text).toContain("Previous time");
    expect(text).toContain("New time");
    expect(text).toContain(formatDateTime(previousScheduledAt, "en", { timeZone: "Asia/Tehran" }));
    expect(text).toContain(formatDateTime(nextScheduledAt, "en", { timeZone: "Asia/Tehran" }));
    expect(text).toContain("Asia/Tehran");
    expect(formatClinicVoiceReview({
      actionType: "update_surgery",
      patient: { displayName: "Sam Patient" },
      timeZone: "Asia/Tehran",
      previousSurgery: surgeryPlan(previousScheduledAt),
      surgery: surgeryPlan(nextScheduledAt, { location: "Different room" }),
    }, "en", labels)).toBeUndefined();
  });

  it("fails closed for missing time zones, incomplete details, and identifier-shaped display values", () => {
    expect(formatClinicVoiceReview({
      actionType: operationsReviewActionTypes.bookAppointment,
      appointmentReview: { ...appointmentDetails, timeZone: null },
    }, "en", labels)).toBeUndefined();
    expect(formatClinicVoiceReview({
      actionType: operationsReviewActionTypes.bookAppointment,
      appointmentReview: { ...appointmentDetails, patientName: "11111111-1111-4111-8111-111111111111" },
    }, "en", labels)).toBeUndefined();
    expect(formatClinicVoiceReview({
      actionType: "create_surgery",
      patient: { displayName: "Sam Patient" },
      timeZone: "Asia/Tehran",
      surgery: { name: "Sample surgery", scheduledAt: "2026-12-21T06:30:00Z" },
    }, "en", labels)).toBeUndefined();
  });
});
