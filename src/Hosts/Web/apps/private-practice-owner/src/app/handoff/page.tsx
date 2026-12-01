import { isCentralAuthenticationHost } from "@vitarish/auth/central-server";
import { TenantHandoffPage } from "@vitarish/journey";
import { Routes } from "@/app/routes";
import { DarmanTenantHandoff } from "./DarmanTenantHandoff";

export default async function HandoffRoute() {
  // Clinic creation can redeem an Auth renewal ticket here before opening the new clinic.
  if (await isCentralAuthenticationHost()) return <TenantHandoffPage signInPath={Routes.Login.Index} />;
  return <DarmanTenantHandoff />;
}
