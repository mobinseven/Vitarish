"use client";

import { TextShimmer } from "@heroui-pro/react/text-shimmer";

import { useNavigationTransitionParticipant } from "@vitarish/ui/navigation-runtime";
import { useLocalizedText } from "@/localization";
import { StandaloneCenteredPage } from "@vitarish/ui";

export function LoadingScreen() {
  const { t } = useLocalizedText();
  const covered = useNavigationTransitionParticipant(true);
  if (covered) return null;

  return (
    <StandaloneCenteredPage
      className="bg-background text-center"
      role="status"
    >
      <TextShimmer>{t("common.states.loading")}</TextShimmer>
    </StandaloneCenteredPage>
  );
}
