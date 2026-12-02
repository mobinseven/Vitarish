"use client";

import { useCallback } from "react";
import { useRouter } from "next/navigation";
import { useQueryClient } from "@tanstack/react-query";
import { resetAntiforgeryToken } from "@vitarish/api-client";
import { TenantHandoffPage } from "@vitarish/journey";
import { isCurrentNavigationTransition, type takeNavigationTransition } from "@vitarish/ui/navigation";
import { withoutNavigationTransition } from "@vitarish/ui/navigation-context";
import { navigationTransitionDocument, navigationTransitionRuntime } from "@vitarish/ui/navigation-runtime";
import { Routes } from "@/app/routes";

export function DarmanTenantHandoff() {
  const router = useRouter();
  const queryClient = useQueryClient();
  const onRedeemed = useCallback(async (href: string, attempt: ReturnType<typeof takeNavigationTransition>) => {
    const target = new URL(href, window.location.origin);
    if (target.origin !== window.location.origin || target.username || target.password ||
        target.pathname.startsWith("//") || target.pathname === Routes.Handoff) {
      throw new Error("Invalid Darman handoff destination");
    }

    navigationTransitionRuntime()?.hold(navigationTransitionDocument.navigationParticipant);
    await queryClient.cancelQueries();
    if (!isCurrentNavigationTransition(attempt)) return;
    queryClient.clear();
    resetAntiforgeryToken();
    const isPublicDestination = target.pathname === Routes.Root || target.pathname === Routes.PracticeOverview ||
      target.pathname === Routes.SignInContinue;
    router.replace(isPublicDestination ? Routes.Home :
      withoutNavigationTransition(target.pathname + target.search + target.hash));
  }, [queryClient, router]);

  return <TenantHandoffPage signInPath={Routes.Login.Index} onRedeemed={onRedeemed} />;
}
