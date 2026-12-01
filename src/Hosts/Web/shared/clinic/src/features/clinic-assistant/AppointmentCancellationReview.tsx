"use client";

import { Alert } from "@heroui/react";
import { formatDate, formatNumber, useLocalizedText } from "../../localization";
import { formatAppointmentTimeOfDay } from "./appointmentPresentation";
import {
  appointmentReviewProjectionKey,
  type AppointmentReviewPresentation,
} from "./operationsActionTypes";
import { asNumber, asRecord, asText } from "./actionPayload";

/** Reads only the server-owned resolved target sibling; missing and malformed data stay explicitly unavailable. */
export function readAppointmentReview(reviewPayload: unknown): AppointmentReviewPresentation | null {
  const root = asRecord(reviewPayload);
  const projection = root[appointmentReviewProjectionKey];
  if (!projection || typeof projection !== "object" || Array.isArray(projection)) return null;
  const target = asRecord(projection);
  const review = {
    patientName: asText(target.patientName),
    serviceName: asText(target.serviceName),
    providerName: asText(target.providerName),
    date: asText(target.date),
    shiftStartTime: asText(target.shiftStartTime),
    timeZone: asText(target.timeZone),
    status: asText(target.status),
    estimatedSessionMinutes: asNumber(target.estimatedSessionMinutes),
  };
  return review.patientName && review.serviceName && review.providerName && review.date &&
    review.shiftStartTime && review.timeZone && review.status ? review : null;
}

export function AppointmentCancellationReview({ review }: { review: AppointmentReviewPresentation | null }) {
  const { t, locale } = useLocalizedText();
  const unavailable = t("clinic.assistantWorkspace.appointmentContext.unavailable");
  if (!review) {
    return (
      <Alert status="warning" role="alert">
        <Alert.Indicator />
        <Alert.Content>
          <Alert.Title>{t("clinic.operationsAssistant.appointmentReview.unavailableTitle")}</Alert.Title>
          <Alert.Description>{t("clinic.operationsAssistant.appointmentReview.unavailableDescription")}</Alert.Description>
        </Alert.Content>
      </Alert>
    );
  }
  const date = review.date ? formatDate(review.date, locale) || unavailable : unavailable;
  const shiftStart = formatAppointmentTimeOfDay(review.shiftStartTime, locale) ?? unavailable;
  const statusKey = review.status ? `clinic.operationsAssistant.states.${review.status.toLowerCase()}` : "";
  const translatedStatus = statusKey ? t(statusKey as never) : "";
  const status = translatedStatus && translatedStatus !== statusKey ? translatedStatus : review.status ?? unavailable;
  const sessionMinutes = review.estimatedSessionMinutes !== null && Number.isFinite(review.estimatedSessionMinutes) && review.estimatedSessionMinutes >= 0
    ? formatNumber(review.estimatedSessionMinutes, locale)
    : unavailable;
  const title = t("clinic.operationsAssistant.appointmentReview.title");
  const fields = [
    [t("clinic.operationsAssistant.fields.patient"), review.patientName ?? unavailable],
    [t("clinic.operationsAssistant.fields.service"), review.serviceName ?? unavailable],
    [t("clinic.operationsAssistant.fields.provider"), review.providerName ?? unavailable],
    [t("clinic.operationsAssistant.fields.date"), date],
    [t("clinic.operationsAssistant.fields.shiftStartTime"), shiftStart],
    [t("clinic.operationsAssistant.fields.timeZone"), review.timeZone ?? unavailable],
    [t("clinic.operationsAssistant.fields.currentState"), status],
    [t("clinic.operationsAssistant.fields.estimatedSessionMinutes"), sessionMinutes],
  ];
  return (
    <div role="group" aria-label={title} className="flex flex-col gap-3">
      <h3 className="text-sm font-semibold text-foreground">{title}</h3>
      <dl className="grid grid-cols-2 gap-3">
        {fields.map(([label, value], index) => (
          <div key={label} className={index === 0 ? "col-span-2" : undefined}>
            <dt className="text-xs font-semibold text-muted">{label}</dt>
            <dd className={index === 0 ? "[overflow-wrap:anywhere] text-base font-semibold" : "[overflow-wrap:anywhere]"}>{value}</dd>
          </div>
        ))}
      </dl>
    </div>
  );
}
