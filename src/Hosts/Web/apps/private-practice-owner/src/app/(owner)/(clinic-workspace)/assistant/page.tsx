"use client";

import { DashboardMenuToggle } from "@vitarish/ui";
import { useRouter } from "next/navigation";
import { ClinicAssistantWorkspace, ClinicVoiceToolbar } from "@vitarish/clinic";
import { Routes } from "@/app/routes";
import { useClinicNavigation } from "@/components/clinic-navigation";

export default function AssistantRoute() {
  const router = useRouter();
  return (
    <ClinicAssistantWorkspace
      navigationControl={<><DashboardMenuToggle /><ClinicVoiceToolbar /></>}
      onNavigate={useClinicNavigation()}
      onOpenPatient={(patientId) => router.push(Routes.Clinic.Patients.Detail(patientId))}
    />
  );
}
