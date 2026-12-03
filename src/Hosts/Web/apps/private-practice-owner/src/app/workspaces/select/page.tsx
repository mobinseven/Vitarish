import { headers } from "next/headers";
import { notFound } from "next/navigation";
import { isCentralAuthenticationHost } from "@vitarish/auth/central-server";
import { isOnboardingHost, readOnboardingUrl } from "@vitarish/journey/onboarding-host";
import { StandaloneCenteredPage } from "@vitarish/ui/layout";
import { JourneyGateBoundary } from "@/components/journey/JourneyGateBoundary";
import { DarmanWorkspaceSelection } from "./DarmanWorkspaceSelection";

export default async function WorkspaceSelectionPage() {
  const onboardingUrl = readOnboardingUrl(process.env);
  if (await isCentralAuthenticationHost() || (onboardingUrl && isOnboardingHost((await headers()).get("host"), onboardingUrl))) {
    notFound();
  }
  return (
    <StandaloneCenteredPage width="reading">
      <JourneyGateBoundary><DarmanWorkspaceSelection /></JourneyGateBoundary>
    </StandaloneCenteredPage>
  );
}
