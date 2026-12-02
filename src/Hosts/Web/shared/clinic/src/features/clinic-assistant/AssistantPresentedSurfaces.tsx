"use client";

import { useMemo } from "react";
import {
  PresentedSurface,
  PresentedSurfaceAppearanceProvider,
  type PresentedRecord,
  type GuidedSurfaceSurfaceResponse,
  type PresentedSurfaceAppearance,
} from "@vitarish/intelligence";
import { useLocalizedText } from "../../localization";
import { reservationStatuses } from "../../components/appointments/reservations/reservationStatusChip";
import { formatAppointmentTimeOfDay } from "./appointmentPresentation";
import {
  appointmentDateDetailField,
  appointmentDateTimeDetailField,
  appointmentDetailFields,
  appointmentIdentityFields,
  appointmentPrimaryField,
  appointmentStatusField,
  appointmentTimeDetailField,
  clinicPresentedKindIcons,
  clinicPresentedKinds,
  occurrenceDetailFields,
  occurrenceEndField,
  occurrenceOpenStatus,
  occurrenceStartField,
  occurrenceStatusField,
} from "./presentedKinds";

const reservationReferencePattern = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const selectableAppointment = (record: PresentedRecord) =>
  record.kind === clinicPresentedKinds.appointment && reservationReferencePattern.test(record.reference);

export function readOccurrenceSelection(record: PresentedRecord) {
  if (record.kind !== clinicPresentedKinds.shiftOccurrence ||
      record.fields[occurrenceStatusField]?.value !== occurrenceOpenStatus) return undefined;
  const [shiftId, date, extra] = record.reference.split("/");
  if (!shiftId || !reservationReferencePattern.test(shiftId) ||
      !date || !/^\d{4}-\d{2}-\d{2}$/.test(date) || extra !== undefined) return undefined;
  return { shiftId, originalDate: date };
}

const hasAppointmentIdentity = (record: PresentedRecord) =>
  record.kind === clinicPresentedKinds.appointment &&
  appointmentIdentityFields.some((field) => Object.hasOwn(record.fields, field));

export interface AssistantPresentedSurfacesProps {
  surfaces: readonly GuidedSurfaceSurfaceResponse[];
  /** Opens a patient the search presented; the reference is the run-scoped candidate token. */
  onSelectCandidate?: (candidateToken: string) => void;
  recordSelection?: { reference?: string; select: (record: PresentedRecord) => void };
}

/** True when a reply's surfaces already show its patient search, so the plain candidate list stays hidden. */
export function presentsPatientCandidates(surfaces: readonly GuidedSurfaceSurfaceResponse[]): boolean {
  return surfaces.some((surface) => {
    const data = surface.dataModel;
    return typeof data === "object" && data !== null &&
      Object.values(data as Record<string, unknown>).some((value) =>
        typeof value === "object" && value !== null && (value as { kind?: unknown }).kind === clinicPresentedKinds.patientCandidate);
  });
}

/** The Clinic assistant's presented surfaces (ADR-0022 decision 8), with Clinic's labels, icons and screens. */
export function AssistantPresentedSurfaces({ surfaces, onSelectCandidate, recordSelection }: AssistantPresentedSurfacesProps) {
  const { t, locale } = useLocalizedText();
  const appearance = useMemo<PresentedSurfaceAppearance>(() => {
    const translated = (key: string, fallback: string) => {
      const text = t(key as never);
      return text === key ? fallback : text;
    };
    return {
      fieldLabel: (_kind, field) => translated(`clinic.assistantSurface.fields.${field}`, field),
      statusLabel: (kind, value) => kind === clinicPresentedKinds.setupGoal
        ? translated(`clinic.setup.goals.${value}`, value)
        : translated(`clinic.assistantSurface.statuses.${value}`, value),
      kindIcon: (kind) => clinicPresentedKindIcons[kind] ?? "file-lines",
      recordStatus: (record) => {
        if (record.kind === clinicPresentedKinds.shiftOccurrence) {
          const status = record.fields[occurrenceStatusField]?.value;
          if (typeof status !== "string") return undefined;
          return {
            field: occurrenceStatusField,
            label: translated(`clinic.assistantSurface.statuses.${status}`, t("clinic.assistantSurface.unknownStatus")),
            icon: status === occurrenceOpenStatus ? "calendar-day" : "lock",
            color: status === occurrenceOpenStatus ? "success" : "default",
          };
        }
        if (record.kind !== clinicPresentedKinds.appointment) return undefined;
        const status = record.fields[appointmentStatusField]?.value;
        const statusKey = typeof status === "string" ? status.toLowerCase() : "";
        const fallback = t("clinic.assistantSurface.unknownStatus");
        const statusCode = Object.hasOwn(reservationStatuses, statusKey)
          ? reservationStatuses[statusKey as keyof typeof reservationStatuses]
          : undefined;
        const canonicalName = statusKey.charAt(0).toUpperCase() + statusKey.slice(1);
        const label = statusCode === undefined ? fallback : translated(`clinic.assistantSurface.statuses.${canonicalName}`, fallback);
        if (statusCode === reservationStatuses.pending) return { field: appointmentStatusField, label, icon: "bell", color: "warning" };
        if (statusCode === reservationStatuses.confirmed) return { field: appointmentStatusField, label, icon: "shield-check", color: "success" };
        return { field: appointmentStatusField, label, icon: "circle-info", color: "default" };
      },
      primaryField: (record) => hasAppointmentIdentity(record) ? appointmentPrimaryField : undefined,
      titleDetailLabel: (record) => hasAppointmentIdentity(record)
        ? translated(`clinic.assistantSurface.fields.${record.title.type === "DateTime" ? appointmentDateTimeDetailField : appointmentDateDetailField}`, appointmentDateDetailField)
        : undefined,
      identityFields: (record) => hasAppointmentIdentity(record) ? appointmentIdentityFields : [],
      detailFields: (record) => record.kind === clinicPresentedKinds.appointment ? appointmentDetailFields
        : record.kind === clinicPresentedKinds.shiftOccurrence ? occurrenceDetailFields : [],
      formatField: (record, field) => ((record.kind === clinicPresentedKinds.appointment && field === appointmentTimeDetailField) ||
          (record.kind === clinicPresentedKinds.shiftOccurrence && (field === occurrenceStartField || field === occurrenceEndField)))
        ? formatAppointmentTimeOfDay(record.fields[field]?.value, locale)
        : undefined,
      missingIdentityLabel: t("clinic.assistantWorkspace.appointmentContext.unavailable"),
      selection: (record) => recordSelection && (selectableAppointment(record) || readOccurrenceSelection(record)) ? {
        label: t(record.kind === clinicPresentedKinds.shiftOccurrence ? "clinic.assistantWorkspace.occurrenceContext.select" : "clinic.assistantWorkspace.appointmentContext.select"),
        actionLabel: record.kind === clinicPresentedKinds.shiftOccurrence ? t("clinic.assistantWorkspace.occurrenceContext.choose") : undefined,
        selectedLabel: t(record.kind === clinicPresentedKinds.shiftOccurrence ? "clinic.assistantWorkspace.occurrenceContext.selected" : "clinic.assistantWorkspace.appointmentContext.selected"),
        selected: record.reference === recordSelection.reference,
      } : undefined,
      canOpen: (record) => (record.kind === clinicPresentedKinds.patientCandidate && Boolean(onSelectCandidate)) ||
        Boolean(recordSelection && (selectableAppointment(record) || readOccurrenceSelection(record))),
      openRecord: (record: PresentedRecord) => {
        if (record.kind === clinicPresentedKinds.patientCandidate) onSelectCandidate?.(record.reference);
        if (selectableAppointment(record) || readOccurrenceSelection(record)) recordSelection?.select(record);
      },
    };
  }, [recordSelection, locale, onSelectCandidate, t]);
  if (surfaces.length === 0) return null;
  return (
    <PresentedSurfaceAppearanceProvider value={appearance}>
      <div className="flex flex-col gap-4">
        {surfaces.map((surface) => <PresentedSurface key={surface.surfaceId} surface={surface} />)}
      </div>
    </PresentedSurfaceAppearanceProvider>
  );
}
