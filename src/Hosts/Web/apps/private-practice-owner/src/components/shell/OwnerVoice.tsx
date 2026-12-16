"use client";

import { usePathname, useRouter } from "next/navigation";
import { useAuthSession, useTenantAuthorization } from "@vitarish/auth";
import { ClinicVoice } from "@vitarish/clinic";
import { Routes } from "@/app/routes";
import { resolveClinicAssistantScope } from "./clinicAssistantScope";

export function OwnerVoice({ children }: { children: React.ReactNode }) {
  const { user, isAuthenticated } = useAuthSession();
  const { hasAccess } = useTenantAuthorization("owner");
  const router = useRouter();
  const scope = resolveClinicAssistantScope(usePathname());
  if (!isAuthenticated || !hasAccess || !user?.userId) return children;
  return <ClinicVoice key={user.userId} patient={scope.kind === "patient" ? scope.patientId : undefined}
    openPatient={id => router.push(Routes.Clinic.Patients.Detail(id))}
    openSurgery={id => router.push(Routes.Clinic.Surgeries.Detail(id))}>{children}</ClinicVoice>;
}
