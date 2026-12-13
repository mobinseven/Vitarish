import type { SurgeryConflictProbe } from "../../models/surgeries/surgeryModels";

const all = ["clinic", "surgeries"] as const;

export const surgeryKeys = {
  all,
  calendars: [...all, "calendar"] as const,
  calendar: (from: string, to: string) =>
    [...surgeryKeys.calendars, from, to] as const,
  detail: (surgeryId: string) =>
    [...surgeryKeys.all, "detail", surgeryId] as const,
  patient: (patientId: string) =>
    [...surgeryKeys.all, "patient", patientId] as const,
  types: () => [...surgeryKeys.all, "types"] as const,
  settings: () => [...surgeryKeys.all, "settings"] as const,
  conflicts: (probe: SurgeryConflictProbe) =>
    [...surgeryKeys.all, "conflicts", probe] as const,
  suggestions: () => [...surgeryKeys.all, "suggestions"] as const,
  staff: () => [...surgeryKeys.all, "staff"] as const,
};
