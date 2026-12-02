"use client";

import { createContext, use, useCallback, type ReactNode } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { useCentralSignInNavigation } from "@vitarish/auth/central";
import { SignInFrame } from "@vitarish/auth";
import { Routes } from "@/app/routes";
import { BrandedPageFrame } from "@/components/branding/BrandedPageFrame";
import { LoadingScreen } from "@/components/loading/LoadingScreen";

const SignInNavigation = createContext<(href: string) => void>(() => {
  throw new Error("Sign-in navigation requires the login frame");
});

export function useSignInNavigation() {
  return use(SignInNavigation);
}

function CentralSignInFrame({ children }: { children: ReactNode }) {
  return <BrandedPageFrame showApplicationLogotype={false}>{children}</BrandedPageFrame>;
}

/** The clinic app's router, chrome and destinations around the shared sign-in pages. */
export function LoginFrame({
  children,
  continueOnSignInHost,
}: {
  children: ReactNode;
  continueOnSignInHost: boolean;
}) {
  const router = useRouter();
  const navigate = useCallback((href: string) => router.replace(href), [router]);
  const { onNavigate, progress } = useCentralSignInNavigation(continueOnSignInHost, navigate);
  const searchParams = useSearchParams();
  if (progress) return progress;
  return (
    <SignInFrame
      continueOnSignInHost={continueOnSignInHost}
      searchParams={searchParams}
      onNavigate={onNavigate}
      homeHref={Routes.Home}
      continueHref={Routes.SignInContinue}
      frame={continueOnSignInHost ? CentralSignInFrame : BrandedPageFrame}
      loadingFallback={<LoadingScreen />}
    >
      <SignInNavigation value={onNavigate}>{children}</SignInNavigation>
    </SignInFrame>
  );
}
