import type { ClinicAssistantScope } from "@vitarish/clinic";
import { Routes } from "@/app/routes";

export function resolveClinicAssistantScope(pathname: string): ClinicAssistantScope {
  const patients = Routes.Clinic.Patients;
  const prefix = patients.Detail("");
  if (!pathname.startsWith(prefix) || pathname === patients.New || pathname.startsWith(patients.New + "/"))
    return { kind: "practice" };
  const [patientId] = pathname.slice(prefix.length).split("/");
  return patientId ? { kind: "patient", patientId } : { kind: "practice" };
}

export function isClinicAssistantPage(pathname: string) {
  return pathname === Routes.Clinic.Assistant || pathname.startsWith(`${Routes.Clinic.Assistant}/`);
}
