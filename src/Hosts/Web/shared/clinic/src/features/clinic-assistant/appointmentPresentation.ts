import { formatTimeOfDay, type SupportedLocale } from "../../localization";

const timeOfDayPattern = /^(?:[01]\d|2[0-3]):[0-5]\d(?::[0-5]\d)?$/;

/** Formats a server-presented clinic clock value without applying the browser's time zone. */
export function formatAppointmentTimeOfDay(value: unknown, locale: SupportedLocale): string | null {
  if (typeof value !== "string" || !timeOfDayPattern.test(value)) return null;
  return formatTimeOfDay(value, locale);
}
