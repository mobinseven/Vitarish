import { headers } from "next/headers";
import { isOnboardingHost, readOnboardingUrl } from "@vitarish/journey/onboarding-host";
import { Routes } from "@/app/routes";
import type { ReactNode } from "react";
import { CentralAuthenticationLayout, isCentralAuthenticationHost } from "@vitarish/auth/central-server";
import { LoginFrame } from "./LoginFrame";

export default async function LoginLayout({ children }: { children: ReactNode }) {
  const central = await isCentralAuthenticationHost();
  const onboardingUrl = readOnboardingUrl(process.env);
  const onboarding = onboardingUrl && isOnboardingHost((await headers()).get("host"), onboardingUrl);
  return <CentralAuthenticationLayout defaultReturnPath={onboarding ? undefined : Routes.Home}><LoginFrame continueOnSignInHost={central}>{children}</LoginFrame></CentralAuthenticationLayout>;
}
