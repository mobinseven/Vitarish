"use client";

import { Alert } from "@heroui/react";
import {
  formatDate,
  formatDateTime,
  formatNumber,
  useLocalizedText,
  type SupportedLocale,
  type Translate,
} from "../../localization";
import { surgeryStatusLabelKeys } from "../../components/surgeries/SurgeryStatusChip";
import type { SurgeryStatus } from "../../models/surgeries/surgeryModels";
import { surgeryReminderOffsetLabel } from "../../models/surgeries/surgeryReminderOffset";
import { AppointmentCancellationReview, readAppointmentReview } from "./AppointmentCancellationReview";
import { operationsReviewActionTypes } from "./operationsActionTypes";
import {
  asList,
  asNumber,
  asRecord,
  asText,
  parseRecord,
  type AssistantReviewPayload,
} from "./actionPayload";
import { surgeryActionLabelKeys, type SurgeryActionType } from "./surgeryActionTypes";
import { procedureChangeTitleKey } from "./procedureActionTypes";
import { formatAppointmentTimeOfDay } from "./appointmentPresentation";

interface ActionCardProps {
  payload: AssistantReviewPayload;
  expiresAt?: string;
}

function ReviewField({
  label,
  value,
  clinicianAuthored = false,
}: {
  label: string;
  value: unknown;
  clinicianAuthored?: boolean;
}) {
  if (
    value == null ||
    value === "" ||
    (Array.isArray(value) && value.length === 0)
  )
    return null;
  const rendered = Array.isArray(value) ? value.join(", ") : String(value);
  return (
    <div
      className={
        clinicianAuthored
          ? "rounded-md border-s-4 border-muted bg-surface-secondary p-2"
          : "min-w-0"
      }
    >
      <dt className="text-xs font-semibold text-muted">{label}</dt>
      <dd className="break-words">{rendered}</dd>
    </div>
  );
}

export function AppointmentActionCard({ payload, expiresAt }: ActionCardProps) {
  const { t, locale } = useLocalizedText();
  const slot = asRecord(payload.slot);
  const date = asText(slot.date);
  const duration =
    asNumber(slot.durationMinutes) ?? asNumber(payload.durationMinutes);

  return (
    <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
      <ReviewField
        label={t("clinic.clinicAssistant.fields.date")}
        value={date ? formatDate(date, locale) : null}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.startTime")}
        value={asText(slot.startTime)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.duration")}
        value={
          duration == null
            ? asText(slot.duration)
            : formatNumber(duration, locale)
        }
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.appointmentType")}
        value={asText(payload.appointmentType)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.service")}
        value={asText(slot.service) ?? asText(payload.service)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.practitioner")}
        value={asText(slot.practitioner) ?? asText(payload.practitioner)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.description")}
        value={asText(payload.description)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.warnings")}
        value={asList(payload.availabilityWarnings)}
      />
      {expiresAt ? (<ReviewField
        label={t("clinic.clinicAssistant.fields.expiration")}
        value={formatDateTime(expiresAt, locale)}
      />) : null}
    </dl>
  );
}

const occurrenceReviewKindKeys = {
  Close: "clinic.operationsAssistant.shiftReview.close",
  Move: "clinic.operationsAssistant.shiftReview.move",
  Shorten: "clinic.operationsAssistant.shiftReview.shorten",
  Extend: "clinic.operationsAssistant.shiftReview.extend",
} as const;

export function readDatedShiftReview(payload: AssistantReviewPayload) {
  const change = asRecord(payload.change);
  const before = asRecord(payload.before);
  const kind = asText(change.kind);
  const target = asRecord(change.target);
  const originalDate = asText(target.originalDate);
  const original = asRecord(asRecord(before.current).window);
  const proposed = asRecord(change.proposedWindow);
  const bookingCount = asNumber(before.bookingCount);
  const timeZone = asText(before.timeZone);
  const hasWindow = (window: AssistantReviewPayload) => Boolean(
    asText(window.date) && asText(window.startTime) && asText(window.endTime),
  );
  if (!kind || !Object.hasOwn(occurrenceReviewKindKeys, kind) || !originalDate ||
      !hasWindow(original) || !hasWindow(proposed) || bookingCount == null) return null;
  return { kind: kind as keyof typeof occurrenceReviewKindKeys, originalDate, original, proposed, bookingCount, timeZone };
}

export function DatedShiftActionCard({ payload, expiresAt }: ActionCardProps) {
  const { t, locale } = useLocalizedText();
  const review = readDatedShiftReview(payload);
  if (!review) return <p role="alert">{t("clinic.operationsAssistant.shiftReview.unavailable")}</p>;
  const formatWindow = (window: AssistantReviewPayload) => [
    formatDate(asText(window.date)!, locale),
    t("clinic.assistantWorkspace.occurrenceContext.hours", {
      start: formatAppointmentTimeOfDay(window.startTime, locale) ?? "",
      end: formatAppointmentTimeOfDay(window.endTime, locale) ?? "",
    }),
  ].join(" · ");
  return (
    <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
      <ReviewField label={t("clinic.operationsAssistant.shiftReview.scope")} value={t("clinic.operationsAssistant.shiftReview.singleDate")} />
      <ReviewField label={t("clinic.operationsAssistant.shiftReview.change")} value={t(occurrenceReviewKindKeys[review.kind])} />
      <ReviewField label={t("clinic.operationsAssistant.shiftReview.before")} value={formatWindow(review.original)} />
      <ReviewField label={t("clinic.operationsAssistant.shiftReview.after")} value={review.kind === "Close"
        ? t("clinic.operationsAssistant.shiftReview.closed", { date: formatDate(asText(review.proposed.date)!, locale) })
        : formatWindow(review.proposed)} />
      {review.originalDate !== asText(review.original.date) ? (
        <ReviewField label={t("clinic.operationsAssistant.shiftReview.originalDate")} value={formatDate(review.originalDate, locale)} />
      ) : null}
      <ReviewField label={t("clinic.operationsAssistant.shiftReview.bookings")} value={formatNumber(review.bookingCount, locale)} />
      <ReviewField label={t("clinic.assistantSurface.fields.timeZone")} value={review.timeZone} />
      {expiresAt ? <ReviewField label={t("clinic.clinicAssistant.fields.expiration")} value={formatDateTime(expiresAt, locale)} /> : null}
    </dl>
  );
}

export function PrescriptionActionCard({
  payload,
  expiresAt,
}: ActionCardProps) {
  const { t, locale } = useLocalizedText();
  const items = asList(payload.items).map(asRecord);
  return (
    <div className="space-y-3">
      <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <ReviewField
          label={t("clinic.clinicAssistant.fields.template")}
          value={asText(payload.templateName) ?? asText(payload.templateId)}
        />
        <ReviewField
          label={t("clinic.clinicAssistant.fields.templateVersion")}
          value={asText(payload.templateVersion)}
        />
        <ReviewField
          label={t("clinic.clinicAssistant.fields.coverage")}
          value={asText(payload.insuranceCoverage)}
        />
        <ReviewField
          label={t("clinic.clinicAssistant.fields.warnings")}
          value={asList(payload.warnings)}
        />
        {expiresAt ? (<ReviewField
          label={t("clinic.clinicAssistant.fields.expiration")}
          value={formatDateTime(expiresAt, locale)}
        />) : null}
      </dl>
      {items.map((item, index) => {
        const dosage = parseRecord(item.dosage ?? item.dosageJson);
        return (
          <dl
            key={asText(item.id) ?? index}
            className="grid grid-cols-1 gap-2 rounded-lg border border-border p-3 sm:grid-cols-2"
          >
            <ReviewField
              label={t("clinic.clinicAssistant.fields.medication")}
              value={asText(item.displayName) ?? asText(item.referenceCode)}
            />
            <ReviewField
              label={t("clinic.clinicAssistant.fields.dose")}
              value={asText(item.dose) ?? asText(dosage.dose)}
            />
            <ReviewField
              label={t("clinic.clinicAssistant.fields.frequency")}
              value={asText(item.frequency) ?? asText(dosage.frequency)}
            />
            <ReviewField
              label={t("clinic.clinicAssistant.fields.route")}
              value={asText(item.route) ?? asText(dosage.route)}
            />
            <ReviewField
              label={t("clinic.clinicAssistant.fields.duration")}
              value={asNumber(item.durationDays)}
            />
            <ReviewField
              label={t("clinic.clinicAssistant.fields.instructions")}
              value={asText(item.instructions) ?? asText(dosage.instructions)}
            />
          </dl>
        );
      })}
    </div>
  );
}

export function ClinicalEventActionCard({
  payload,
  expiresAt,
}: ActionCardProps) {
  const { t, locale } = useLocalizedText();
  const content = asRecord(payload.content);
  const performedAt = asText(content.performedAt);
  return (
    <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
      <ReviewField
        label={t("clinic.clinicAssistant.fields.procedure")}
        value={asText(payload.procedureName) ?? asText(content.procedureId)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.visitNumber")}
        value={asNumber(content.visitNumber)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.eventType")}
        value={asText(content.eventType)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.completionStatus")}
        value={asText(content.completionStatus)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.performedAt")}
        value={performedAt ? formatDateTime(performedAt, locale) : null}
      />
      <ReviewField
        clinicianAuthored
        label={t("clinic.clinicAssistant.fields.observations")}
        value={asText(content.observations)}
      />
      <ReviewField
        clinicianAuthored
        label={t("clinic.clinicAssistant.fields.diagnosis")}
        value={asText(content.diagnosis)}
      />
      <ReviewField
        clinicianAuthored
        label={t("clinic.clinicAssistant.fields.plan")}
        value={asText(content.planOrFollowUp)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.narrative")}
        value={asText(content.narrativeNote)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.attachments")}
        value={asList(content.attachmentReferences)}
      />
      <ReviewField
        label={t("clinic.clinicAssistant.fields.warnings")}
        value={asList(payload.warnings)}
      />
      {expiresAt ? (<ReviewField
        label={t("clinic.clinicAssistant.fields.expiration")}
        value={formatDateTime(expiresAt, locale)}
      />) : null}
    </dl>
  );
}

export function OperationsActionCard({ payload, expiresAt, preparedActionType }: ActionCardProps & { preparedActionType?: string }) {
  const { t, locale } = useLocalizedText();
  const patient = asRecord(payload.patient);
  const appointment = asRecord(payload.appointment);
  const reschedule = asRecord(payload.reschedule);
  const shift = asRecord(payload.shift);
  const date = asText(appointment.date) ?? asText(reschedule.targetDate);
  const startTime = asText(shift.startTime);
  const endTime = asText(shift.endTime);
  const actionType = asText(payload.actionType);
  const cancellationActionType = operationsReviewActionTypes.cancelAppointment;
  const isAppointmentCancellation = (preparedActionType ?? actionType) === cancellationActionType;
  const reviewMatchesActionType = preparedActionType === undefined || actionType === preparedActionType;
  const appointmentReview = isAppointmentCancellation && reviewMatchesActionType ? readAppointmentReview(payload) : null;
  const actionLabels = {
    [operationsReviewActionTypes.bookAppointment]: t("clinic.operationsAssistant.actions.bookAppointment"),
    [operationsReviewActionTypes.rescheduleAppointment]: t("clinic.operationsAssistant.actions.rescheduleAppointment"),
    [operationsReviewActionTypes.cancelAppointment]: t("clinic.operationsAssistant.actions.cancelAppointment"),
    reject_appointment: t("clinic.operationsAssistant.actions.rejectAppointment"),
    [operationsReviewActionTypes.createShift]: t("clinic.operationsAssistant.actions.createShift"),
    edit_shift: t("clinic.operationsAssistant.actions.editShift"),
    close_shift: t("clinic.operationsAssistant.actions.closeShift"),
    cancel_shift: t("clinic.operationsAssistant.actions.cancelShift"),
    archive_shift: t("clinic.operationsAssistant.actions.archiveShift"),
  } as const;
  const currentState = asText(payload.expectedAppointmentStatus) ?? asText(payload.expectedShiftStatus);
  const stateLabels = {
    Pending: t("clinic.operationsAssistant.states.pending"), Confirmed: t("clinic.operationsAssistant.states.confirmed"), Cancelled: t("clinic.operationsAssistant.states.cancelled"), Rejected: t("clinic.operationsAssistant.states.rejected"), Expired: t("clinic.operationsAssistant.states.expired"), Waitlisted: t("clinic.operationsAssistant.states.waitlisted"), Present: t("clinic.operationsAssistant.states.present"), Completed: t("clinic.operationsAssistant.states.completed"), Draft: t("clinic.operationsAssistant.states.draft"), Active: t("clinic.operationsAssistant.states.active"), Paused: t("clinic.operationsAssistant.states.paused"), Closed: t("clinic.operationsAssistant.states.closed"), Archived: t("clinic.operationsAssistant.states.archived"),
  } as const;

  const actionLabel = isAppointmentCancellation
    ? t("clinic.operationsAssistant.actions.cancelAppointment")
    : actionType && actionType in actionLabels ? actionLabels[actionType as keyof typeof actionLabels] : actionType;
  return (
    <div className="flex flex-col gap-4">
      {isAppointmentCancellation ? <AppointmentCancellationReview review={appointmentReview} /> : null}
      <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        {!isAppointmentCancellation ? (
          <>
            <ReviewField label={t("clinic.operationsAssistant.fields.patient")} value={asText(patient.displayName)} />
            <ReviewField label={t("clinic.operationsAssistant.fields.maskedIdentification")} value={asText(patient.maskedIdentification)} />
            <ReviewField label={t("clinic.operationsAssistant.fields.maskedPhone")} value={asText(patient.maskedPhone)} />
            <ReviewField label={t("clinic.operationsAssistant.fields.date")} value={date ? formatDate(date, locale) : null} />
            <ReviewField label={t("clinic.operationsAssistant.fields.time")} value={startTime && endTime ? `${startTime}–${endTime}` : startTime} />
            <ReviewField label={t("clinic.operationsAssistant.fields.currentState")} value={currentState && currentState in stateLabels ? stateLabels[currentState as keyof typeof stateLabels] : currentState} />
            <ReviewField label={t("clinic.operationsAssistant.fields.service")} value={asText(shift.serviceName) ?? asText(shift.serviceId)} />
            <ReviewField label={t("clinic.operationsAssistant.fields.provider")} value={asText(shift.serviceProviderName) ?? asText(shift.serviceProviderId)} />
            <ReviewField label={t("clinic.operationsAssistant.fields.timeZone")} value={asText(shift.timeZone)} />
          </>
        ) : null}
        <ReviewField label={t("clinic.operationsAssistant.fields.proposedState")} value={actionLabel} />
        {expiresAt ? (<ReviewField label={t("clinic.operationsAssistant.fields.expiration")} value={formatDateTime(expiresAt, locale)} />) : null}
      </dl>
    </div>
  );
}

type SurgeryReviewRow = { key: string; label: string; value: string | null };

function joined(values: unknown[]): string | null {
  const texts = values.map(asText).filter((value): value is string => value !== null);
  return texts.length > 0 ? texts.join(", ") : null;
}

function surgeryReminderRows(reminders: unknown, t: Translate, locale: SupportedLocale): string | null {
  return joined(
    asList(reminders).map(asRecord).map((reminder) =>
      t("clinic.surgeries.assistant.reminder", {
        offset: surgeryReminderOffsetLabel(asNumber(reminder.minutesBefore) ?? 0, t, locale),
        subject: asText(reminder.subject) ?? "",
      }),
    ),
  );
}

function surgeryPlanRows(plan: Record<string, unknown>, t: Translate, locale: SupportedLocale): SurgeryReviewRow[] {
  const status = asText(plan.status);
  const scheduledAt = asText(plan.scheduledAt);
  const duration = asNumber(plan.durationMinutes);
  return [
    { key: "name", label: t("clinic.surgeries.fields.name"), value: asText(plan.name) },
    { key: "type", label: t("clinic.surgeries.fields.type"), value: asText(plan.typeName) },
    {
      key: "status",
      label: t("clinic.surgeries.fields.status"),
      value: status && status in surgeryStatusLabelKeys ? t(surgeryStatusLabelKeys[status as SurgeryStatus]) : status,
    },
    { key: "scheduledAt", label: t("clinic.surgeries.fields.scheduledAt"), value: scheduledAt ? formatDateTime(scheduledAt, locale) : null },
    {
      key: "duration",
      label: t("clinic.surgeries.fields.duration"),
      value: duration === null ? null : t("clinic.surgeries.durationValue", { minutes: formatNumber(duration, locale) }),
    },
    { key: "location", label: t("clinic.surgeries.fields.location"), value: asText(plan.location) },
    {
      key: "team",
      label: t("clinic.surgeries.fields.team"),
      value: joined(
        asList(plan.team).map(asRecord).map((member) =>
          t("clinic.surgeries.assistant.teamMember", { name: asText(member.displayName) ?? "", role: asText(member.role) ?? "" }),
        ),
      ),
    },
    { key: "tools", label: t("clinic.surgeries.fields.tools"), value: joined(asList(plan.tools)) },
    { key: "reminders", label: t("clinic.surgeries.fields.reminders"), value: surgeryReminderRows(plan.reminders, t, locale) },
  ];
}

function surgeryTypeRows(type: Record<string, unknown>, t: Translate, locale: SupportedLocale): SurgeryReviewRow[] {
  return [
    { key: "name", label: t("clinic.surgeries.fields.type"), value: asText(type.name) },
    { key: "tools", label: t("clinic.surgeries.fields.tools"), value: joined(asList(type.tools)) },
    { key: "roles", label: t("clinic.surgeries.assistant.fields.defaultTeamRoles"), value: joined(asList(type.defaultTeamRoles)) },
    { key: "reminders", label: t("clinic.surgeries.fields.reminders"), value: surgeryReminderRows(type.reminders, t, locale) },
  ];
}

function surgeryMessageRows(message: Record<string, unknown>, t: Translate): SurgeryReviewRow[] {
  return [
    { key: "subject", label: t("clinic.surgeries.assistant.fields.cancellationSubject"), value: asText(message.subject) },
    { key: "message", label: t("clinic.surgeries.assistant.fields.cancellationMessage"), value: asText(message.textBody) },
  ];
}

/** The proposed state, or for an edit only the fields it changes, as before → after. */
function surgeryChangeRows(
  after: SurgeryReviewRow[] | null,
  before: SurgeryReviewRow[] | null,
  t: Translate,
): SurgeryReviewRow[] {
  if (!after) return before ?? [];
  if (!before) return after;
  const none = t("clinic.surgeries.assistant.none");
  return after.flatMap((row) => {
    const previous = before.find((item) => item.key === row.key)?.value ?? null;
    return previous === row.value
      ? []
      : [{ ...row, value: t("clinic.surgeries.assistant.change", { before: previous ?? none, after: row.value ?? none }) }];
  });
}

/** Every surgery-workflow action: a plan, edit, completion, or cancellation, a surgery type change, or the cancellation message. */
export function SurgeryActionCard({
  actionType,
  payload,
  expiresAt,
}: ActionCardProps & { actionType: SurgeryActionType }) {
  const { t, locale } = useLocalizedText();
  const patient = asRecord(payload.patient);
  const section = (key: string, toRows: (value: Record<string, unknown>) => SurgeryReviewRow[]) =>
    payload[key] ? toRows(asRecord(payload[key])) : null;
  const plan = (value: Record<string, unknown>) => surgeryPlanRows(value, t, locale);
  const type = (value: Record<string, unknown>) => surgeryTypeRows(value, t, locale);
  const message = (value: Record<string, unknown>) => surgeryMessageRows(value, t);
  const rows = [
    ...surgeryChangeRows(section("surgery", plan), section("previousSurgery", plan), t),
    ...surgeryChangeRows(section("surgeryType", type), section("previousSurgeryType", type), t),
    ...surgeryChangeRows(section("cancellationMessage", message), section("previousCancellationMessage", message), t),
  ];

  return (
    <div className="space-y-3">
      {payload.notifiesPatientAndTeam === true ? (
        <Alert status="warning">
          <Alert.Indicator />
          <Alert.Content>
            <Alert.Title>{t("clinic.surgeries.assistant.notifiesPatientAndTeam")}</Alert.Title>
          </Alert.Content>
        </Alert>
      ) : null}
      <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <ReviewField label={t("clinic.surgeries.assistant.action")} value={t(surgeryActionLabelKeys[actionType])} />
        <ReviewField label={t("clinic.surgeries.fields.patient")} value={asText(patient.displayName)} />
        <ReviewField label={t("clinic.surgeries.assistant.fields.identification")} value={asText(patient.maskedIdentification)} />
        {rows.map((row) => (
          <ReviewField key={row.key} label={row.label} value={row.value} />
        ))}
        {expiresAt ? (<ReviewField label={t("clinic.clinicAssistant.fields.expiration")} value={formatDateTime(expiresAt, locale)} />) : null}
      </dl>
    </div>
  );
}

/**
 * A prepared change to a patient's procedure or step: what it does, the server-resolved procedure and step,
 * and exactly what will be written.
 */
export function ProcedureChangeActionCard({ payload }: ActionCardProps) {
  const { t, locale } = useLocalizedText();
  const change = asRecord(payload.change);
  const kind = asText(change.kind);
  const titleKey = procedureChangeTitleKey(kind);
  const position = asNumber(change.stepPosition);
  const stepTitle = asText(change.stepTitle);
  const remindAt = asText(change.remindAt);
  const channel = asText(change.channel);
  const isNote = kind === "add_note";
  if (!titleKey) {
    return (
      <Alert status="danger">
        <Alert.Content>
          <Alert.Description>{t("clinic.clinicAssistant.actionUnavailable")}</Alert.Description>
        </Alert.Content>
      </Alert>
    );
  }
  return (
    <div className="flex flex-col gap-3">
      <p className="font-semibold">{t(titleKey)}</p>
      <dl className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <ReviewField label={t("clinic.clinicAssistant.procedureChange.fields.procedure")} value={asText(change.procedureName)} />
        <ReviewField
          label={t("clinic.clinicAssistant.procedureChange.fields.step")}
          value={position != null && stepTitle ? t("clinic.clinicAssistant.procedureChange.fields.stepAt", { position: formatNumber(position, locale), title: stepTitle }) : stepTitle}
        />
        <ReviewField label={t("clinic.clinicAssistant.procedureChange.fields.remindAt")} value={remindAt ? formatDateTime(remindAt, locale) : null} />
        <ReviewField
          label={t("clinic.clinicAssistant.procedureChange.fields.channel")}
          value={channel === "email" ? t("clinic.clinicAssistant.procedureChange.channels.email") : channel === "sms" ? t("clinic.clinicAssistant.procedureChange.channels.sms") : null}
        />
        <ReviewField
          clinicianAuthored
          label={t(isNote ? "clinic.clinicAssistant.procedureChange.fields.note" : "clinic.clinicAssistant.procedureChange.fields.message")}
          value={asText(change.text)}
        />
        <ReviewField label={t("clinic.clinicAssistant.procedureChange.fields.description")} value={asText(change.description)} />
      </dl>
    </div>
  );
}
