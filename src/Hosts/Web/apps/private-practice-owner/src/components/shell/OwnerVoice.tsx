"use client";

import { usePathname } from "next/navigation";
import { useAuthSession, useTenantAuthorization } from "@vitarish/auth";
import { ClinicVoice } from "@vitarish/clinic";
import { resolveClinicAssistantScope } from "./clinicAssistantScope";

export function OwnerVoice({ children }: { children: React.ReactNode }) {
  const { user, isAuthenticated } = useAuthSession();
  const { hasAccess } = useTenantAuthorization("owner");
  const scope = resolveClinicAssistantScope(usePathname());
  if (!isAuthenticated || !hasAccess || !user?.userId) return children;
  return <ClinicVoice key={user.userId} patient={scope.kind === "patient" ? scope.patientId : undefined}>{children}</ClinicVoice>;
}
