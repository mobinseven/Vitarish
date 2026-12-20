import {
  appointmentReviewProjectionKey,
  type AppointmentReviewPresentation,
} from "./operationsActionTypes";
import { asNumber, asRecord, asText } from "./actionPayload";

/** Reads only the server-owned resolved appointment target; malformed or incomplete data stays unavailable. */
export function readAppointmentReview(reviewPayload: unknown): AppointmentReviewPresentation | null {
  const projection = asRecord(reviewPayload)[appointmentReviewProjectionKey];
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
