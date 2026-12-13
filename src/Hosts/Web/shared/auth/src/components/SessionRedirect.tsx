"use client";

import { TextShimmer } from "@heroui-pro/react/text-shimmer";

import { useEffect, useRef, type ReactNode } from "react";
import { useAuthSession } from "../hooks/useAuthSession";
import {
  ignoreAuthNavigation,
  type AuthNavigate,
  type AuthReturnUrlSearchParams,
} from "../hooks/navigation";
import { StandaloneCenteredPage } from "@vitarish/ui/layout";
import { navigationTransitionStates, useNavigationTransitionParticipant } from "@vitarish/ui/navigation-runtime";
import { AuthenticationEntryFailure } from "./AuthenticationEntryFailure";

interface RedirectSessionState {
  isLoading: boolean;
  isAuthenticated: boolean;
}

interface SessionRedirectOptions {
  authenticatedHref?: string | null;
  anonymousHref?: string | null;
}

interface SessionRedirectProps extends SessionRedirectOptions {
  loadingLabel?: string;
  loadingFallback?: ReactNode;
  onNavigate?: AuthNavigate;
}

interface AuthenticatedRedirectBoundaryProps {
  children: ReactNode;
  authenticatedHref?: string | null;
  loadingLabel?: string;
  loadingFallback?: ReactNode;
  onNavigate?: AuthNavigate;
  returnUrlSearchParams?: AuthReturnUrlSearchParams;
}

export function resolveSessionRedirectTarget({
  isLoading,
  isAuthenticated,
  authenticatedHref = null,
  anonymousHref = null,
}: RedirectSessionState & SessionRedirectOptions): string | null {
  if (isLoading) {
    return null;
  }

  return isAuthenticated ? authenticatedHref : anonymousHref;
}

function SessionRedirectMessage({
  label,
  fallback,
}: {
  label: string;
  fallback?: ReactNode;
}) {
  const covered = useNavigationTransitionParticipant(true);
  if (covered) return null;
  if (fallback) {
    return <>{fallback}</>;
  }

  return (
    <StandaloneCenteredPage className="text-center">
      <TextShimmer role="status">{label}</TextShimmer>
    </StandaloneCenteredPage>
  );
}

export function SessionRedirect({
  authenticatedHref = null,
  anonymousHref = null,
  loadingLabel = "Loading...",
  loadingFallback,
  onNavigate = ignoreAuthNavigation,
}: SessionRedirectProps) {
  const { isAuthenticated, isLoading, isError, error } = useAuthSession();
  const redirectTarget = isError ? null : resolveSessionRedirectTarget({
    isLoading,
    isAuthenticated,
    authenticatedHref,
    anonymousHref,
  });
  useNavigationTransitionParticipant(!isError, isError ? navigationTransitionStates.Failed : undefined);

  useEffect(() => {
    if (redirectTarget) {
      onNavigate(redirectTarget);
    }
  }, [redirectTarget, onNavigate]);

  return isError ? <AuthenticationEntryFailure error={error} /> : <SessionRedirectMessage label={loadingLabel} fallback={loadingFallback} />;
}

export function AuthenticatedRedirectBoundary({
  children,
  authenticatedHref,
  loadingLabel = "Loading...",
  loadingFallback,
  onNavigate = ignoreAuthNavigation,
  returnUrlSearchParams,
}: AuthenticatedRedirectBoundaryProps) {
  const { isAuthenticated, isLoading, isError, error } = useAuthSession();
  // Only a visitor who arrives signed in is sent away. Someone who signs in on this page is
  // sent on by the sign-in form, which knows the server's destination; a second navigation
  // from here would race it.
  const arrivedSignedIn = useRef<boolean | null>(null);
  if (!isLoading && !isError && arrivedSignedIn.current === null) {
    arrivedSignedIn.current = isAuthenticated;
  }

  const returnUrl =
    returnUrlSearchParams?.get("returnUrl") ||
    returnUrlSearchParams?.get("redirectTo");
  const safeReturnUrl =
    returnUrl && returnUrl.startsWith("/") && !returnUrl.startsWith("//")
      ? returnUrl
      : null;

  const redirectTarget = isError ? null : resolveSessionRedirectTarget({
    isLoading,
    isAuthenticated: isAuthenticated && arrivedSignedIn.current === true,
    authenticatedHref: safeReturnUrl || authenticatedHref,
    anonymousHref: null,
  });
  const discovering = isLoading && arrivedSignedIn.current === null;
  const discoveryFailed = isError && arrivedSignedIn.current !== false;
  useNavigationTransitionParticipant(discovering || Boolean(redirectTarget),
    discoveryFailed ? navigationTransitionStates.Failed : !discovering && !redirectTarget ? navigationTransitionStates.InteractionRequired : undefined);

  useEffect(() => {
    if (redirectTarget) {
      onNavigate(redirectTarget);
    }
  }, [redirectTarget, onNavigate]);

  // Anonymous session queries can return to loading while a focus refetch is
  // in flight after a 401. Only initial discovery may replace the form:
  // unmounting it here destroys the pending OTP challenge and entered values.
  if (discoveryFailed) return <AuthenticationEntryFailure error={error} />;
  if ((isLoading && arrivedSignedIn.current === null) || redirectTarget) {
    return <SessionRedirectMessage label={loadingLabel} fallback={loadingFallback} />;
  }

  return <>{children}</>;
}
