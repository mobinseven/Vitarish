import {
  formatDate,
  formatDateTime,
  type SupportedLocale,
} from "../../localization";
import { formatAppointmentTimeOfDay } from "./appointmentPresentation";
import { readAppointmentReview } from "./appointmentReview";
import { asNumber, asRecord, asText } from "./actionPayload";
import {
  appointmentManagementOperationIds,
  appointmentReviewProjectionKey,
  operationsActionTypes,
  operationsReviewActionTypes,
  previousAppointmentReviewProjectionKey,
} from "./operationsActionTypes";
import { isSurgeryActionType, isSurgeryCreationAction, isSurgeryUpdateAction } from "./surgeryActionTypes";

export type VoiceReviewLabels = {
  booking: string;
  move: string;
  cancellation: string;
  surgeryPlan: string;
  surgeryTimeChange: string;
  previousTime: string;
  newTime: string;
  practiceTimeZone: (timeZone: string) => string;
  location: (location: string) => string;
  duration: (minutes: number) => string;
  team: (members: string[]) => string;
  tools: (tools: string[]) => string;
  reminders: (reminders: string[]) => string;
  teamMember: (name: string, role: string) => string;
  reminder: (minutesBefore: number, subject: string) => string;
};

type SurgeryPlanReview = {
  name: string;
  typeName: string | null;
  status: string;
  scheduledAt: string;
  durationMinutes: number | null;
  location: string | null;
  team: Array<{ displayName: string; role: string }>;
  tools: string[];
  reminders: Array<{ name: string; minutesBefore: number; subject: string; textBody: string }>;
};

const identifierPattern = /[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}/iu;

function safeDisplayText(value: unknown): string | null {
  const text = asText(value)?.trim();
  return text && !identifierPattern.test(text) ? text : null;
}

function validTimeZone(value: unknown, locale: SupportedLocale): value is string {
  if (typeof value !== "string" || !value.trim()) return false;
  try {
    new Intl.DateTimeFormat(locale, { timeZone: value }).format(new Date(0));
    return true;
  } catch {
    return false;
  }
}

function formatAppointmentDetails(
  review: NonNullable<ReturnType<typeof readAppointmentReview>>,
  locale: SupportedLocale,
  labels: VoiceReviewLabels,
): string | undefined {
  const patient = safeDisplayText(review.patientName);
  const service = safeDisplayText(review.serviceName);
  const provider = safeDisplayText(review.providerName);
  if (!patient || !service || !provider || !review.date || !review.shiftStartTime ||
      !validTimeZone(review.timeZone, locale)) return undefined;
  try {
    const date = formatDate(review.date, locale, { dateStyle: "long", timeZone: "UTC" });
    const time = formatAppointmentTimeOfDay(review.shiftStartTime, locale);
    if (!date || !time) return undefined;
    const details = [patient, service, provider, date, time, labels.practiceTimeZone(review.timeZone)];
    if (review.estimatedSessionMinutes !== null) {
      if (!Number.isFinite(review.estimatedSessionMinutes) || review.estimatedSessionMinutes < 0) return undefined;
      details.push(labels.duration(review.estimatedSessionMinutes));
    }
    return details.join(". ");
  } catch {
    return undefined;
  }
}

function readSurgeryPlan(value: unknown): SurgeryPlanReview | undefined {
  const plan = asRecord(value);
  const name = safeDisplayText(plan.name);
  const status = safeDisplayText(plan.status);
  const scheduledAt = asText(plan.scheduledAt);
  const typeName = plan.typeName === null ? null : safeDisplayText(plan.typeName);
  const durationMinutes = plan.durationMinutes === null ? null : asNumber(plan.durationMinutes);
  const location = plan.location === null ? null : safeDisplayText(plan.location);
  if (!name || !status || !scheduledAt || !Number.isFinite(Date.parse(scheduledAt)) ||
      (plan.typeName !== null && !typeName) ||
      (plan.durationMinutes !== null && (durationMinutes === null || !Number.isFinite(durationMinutes) || durationMinutes < 0)) ||
      (plan.location !== null && !location) || !Array.isArray(plan.team) || !Array.isArray(plan.tools) || !Array.isArray(plan.reminders))
    return undefined;

  const team: SurgeryPlanReview["team"] = [];
  for (const value of plan.team) {
    const member = asRecord(value);
    const displayName = safeDisplayText(member.displayName);
    const role = safeDisplayText(member.role);
    if (!displayName || !role) return undefined;
    team.push({ displayName, role });
  }
  const tools: string[] = [];
  for (const value of plan.tools) {
    const tool = safeDisplayText(value);
    if (!tool) return undefined;
    tools.push(tool);
  }
  const reminders: SurgeryPlanReview["reminders"] = [];
  for (const value of plan.reminders) {
    const reminder = asRecord(value);
    const reminderName = safeDisplayText(reminder.name);
    const subject = safeDisplayText(reminder.subject);
    const textBody = reminder.textBody;
    const minutesBefore = asNumber(reminder.minutesBefore);
    if (!reminderName || !subject || typeof textBody !== "string" || minutesBefore === null ||
        !Number.isFinite(minutesBefore) || minutesBefore < 0) return undefined;
    reminders.push({ name: reminderName, minutesBefore, subject, textBody });
  }
  return { name, typeName, status, scheduledAt, durationMinutes, location, team, tools, reminders };
}

function surgeryPlanFieldsMatch(left: SurgeryPlanReview, right: SurgeryPlanReview): boolean {
  return left.name === right.name && left.typeName === right.typeName && left.status === right.status &&
    left.durationMinutes === right.durationMinutes && left.location === right.location &&
    JSON.stringify(left.team) === JSON.stringify(right.team) && JSON.stringify(left.tools) === JSON.stringify(right.tools) &&
    JSON.stringify(left.reminders) === JSON.stringify(right.reminders);
}

function uniqueSurgeryNames(plan: SurgeryPlanReview, locale: SupportedLocale): string[] {
  const values = [plan.typeName, plan.name].filter((value): value is string => value !== null);
  const seen = new Set<string>();
  return values.filter(value => {
    const key = value.toLocaleLowerCase(locale);
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

function formatSurgeryPlanDetails(
  plan: SurgeryPlanReview,
  patient: string,
  timeZone: string,
  locale: SupportedLocale,
  labels: VoiceReviewLabels,
): string | undefined {
  try {
    const scheduledAt = formatDateTime(plan.scheduledAt, locale, { timeZone });
    if (!scheduledAt) return undefined;
    const details = [patient, ...uniqueSurgeryNames(plan, locale), scheduledAt, labels.practiceTimeZone(timeZone)];
    if (plan.durationMinutes !== null) details.push(labels.duration(plan.durationMinutes));
    if (plan.location) details.push(labels.location(plan.location));
    if (plan.team.length) details.push(labels.team(plan.team.map(member => labels.teamMember(member.displayName, member.role))));
    if (plan.tools.length) details.push(labels.tools(plan.tools));
    if (plan.reminders.length) {
      details.push(labels.reminders(plan.reminders.map(reminder => labels.reminder(reminder.minutesBefore, reminder.subject))));
    }
    return details.join(". ");
  } catch {
    return undefined;
  }
}

export function formatClinicVoiceReview(
  value: unknown,
  locale: SupportedLocale,
  labels: VoiceReviewLabels,
  routePatientName?: string,
): string | undefined {
  const review = asRecord(value);
  const actionType = asText(review.actionType);
  const operation = asText(review.operation);

  if (actionType === operationsReviewActionTypes.bookAppointment ||
      (actionType === operationsActionTypes.appointmentManage && operation === appointmentManagementOperationIds.createReservation)) {
    const appointment = readAppointmentReview(value);
    const details = appointment && formatAppointmentDetails(appointment, locale, labels);
    return details ? `${labels.booking}. ${details}` : undefined;
  }

  if (actionType === operationsReviewActionTypes.cancelAppointment ||
      (actionType === operationsActionTypes.appointmentManage && operation === appointmentManagementOperationIds.cancelReservation)) {
    const appointment = readAppointmentReview(value);
    const details = appointment && formatAppointmentDetails(appointment, locale, labels);
    return details ? `${labels.cancellation}. ${details}` : undefined;
  }

  if (actionType === operationsReviewActionTypes.rescheduleAppointment) {
    const previous = readAppointmentReview({
      [appointmentReviewProjectionKey]: review[previousAppointmentReviewProjectionKey],
    });
    const current = readAppointmentReview(value);
    const previousDetails = previous && formatAppointmentDetails(previous, locale, labels);
    const currentDetails = current && formatAppointmentDetails(current, locale, labels);
    if (!previous || !current || previous.patientName !== current.patientName || !previousDetails || !currentDetails) return undefined;
    return `${labels.move}. ${labels.previousTime}. ${previousDetails}. ${labels.newTime}. ${currentDetails}`;
  }

  if (!actionType || !isSurgeryActionType(actionType)) return undefined;
  const patient = safeDisplayText(asRecord(review.patient).displayName ?? routePatientName);
  const timeZone = review.timeZone;
  const plan = readSurgeryPlan(review.surgery);
  if (!patient || !validTimeZone(timeZone, locale) || !plan) return undefined;
  if (isSurgeryCreationAction(actionType)) {
    const details = formatSurgeryPlanDetails(plan, patient, timeZone, locale, labels);
    return details ? `${labels.surgeryPlan}. ${details}` : undefined;
  }
  if (isSurgeryUpdateAction(actionType)) {
    const previous = readSurgeryPlan(review.previousSurgery);
    if (!previous || previous.scheduledAt === plan.scheduledAt || !surgeryPlanFieldsMatch(previous, plan)) return undefined;
    const before = formatDateTime(previous.scheduledAt, locale, { timeZone });
    const after = formatDateTime(plan.scheduledAt, locale, { timeZone });
    if (!before || !after) return undefined;
    return `${labels.surgeryTimeChange}. ${patient}. ${uniqueSurgeryNames(plan, locale).join(". ")}. ${labels.previousTime}: ${before}. ${labels.newTime}: ${after}. ${labels.practiceTimeZone(timeZone)}`;
  }
  return undefined;
}
