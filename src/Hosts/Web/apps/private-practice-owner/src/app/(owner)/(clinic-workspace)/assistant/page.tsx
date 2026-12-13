"use client";

import { DashboardMenuToggle } from "@vitarish/ui";
import { isClinicAssistantPage } from "@/components/shell/clinicAssistantScope";
import { usePathname, useRouter } from "next/navigation";
import { ClinicAssistantWorkspace, ClinicVoiceToolbar } from "@vitarish/clinic";
import { Routes } from "@/app/routes";
import { useClinicNavigation } from "@/components/clinic-navigation";

export default function AssistantRoute() {
  const router = useRouter();
  const isCurrent = isClinicAssistantPage(usePathname());
  return (
    <ClinicAssistantWorkspace
      navigationControl={<><DashboardMenuToggle />{isCurrent && <ClinicVoiceToolbar />}</>}
      onNavigate={useClinicNavigation()}
      onOpenPatient={(patientId) => router.push(Routes.Clinic.Patients.Detail(patientId))}
    />
  );
}
