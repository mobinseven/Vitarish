"use client";

import { usePathname } from "next/navigation";
import { useAuthSession, useTenantAuthorization } from "@vitarish/auth";
import { ClinicVoice, PatientChatHistory } from "@vitarish/clinic";
import { resolveClinicAssistantScope } from "./clinicAssistantScope";

export function OwnerVoice({ children }: { children: React.ReactNode }) {
  const { user, isAuthenticated } = useAuthSession();
  const { hasAccess } = useTenantAuthorization("owner");
  const scope = resolveClinicAssistantScope(usePathname());
  if (!isAuthenticated || !hasAccess || !user?.userId) return children;
  return <PatientChatHistory key={user.userId}>
    <ClinicVoice patient={scope.kind === "patient" ? scope.patientId : undefined}>{children}</ClinicVoice>
  </PatientChatHistory>;
}
