"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { TextShimmer } from "@heroui-pro/react/text-shimmer";
import { useLocalizedText } from "@vitarish/localization";
import { carryNavigationTransition, takeNavigationTransition, isCurrentNavigationTransition, navigationTransitionSignal } from "@vitarish/ui/navigation";
import { withoutNavigationTransition } from "@vitarish/ui/navigation-context";
import { navigationTransitionStates, useNavigationTransitionParticipant } from "@vitarish/ui/navigation-runtime";
import { StandaloneCenteredPage } from "@vitarish/ui/layout";
import { isCentralContinuationReturnTo } from "../centralHost";
import type { AuthNavigate } from "../hooks/navigation";
import { ApiError, resetAntiforgeryToken } from "@vitarish/api-client";
import { authenticationContinuationBegin, authenticationContinuationComplete, authenticationTenantHandoffRedeem } from "../api/generated/authentication/authentication";
import { AuthenticationSearchParams, AuthenticationWebRoutes } from "../routes";
import { getRequestedReturnUrl } from "../hooks/requestedReturnUrl";
import { AuthenticationEntryFailure } from "./AuthenticationEntryFailure";

function AuthenticationProgress({ failed, error }: { failed: boolean; error?: unknown }) {
  const covered = useNavigationTransitionParticipant(!failed, failed ? navigationTransitionStates.Failed : undefined);
  const { t } = useLocalizedText();
  if (failed) return <AuthenticationEntryFailure error={error} />;
  if (covered) return null;
  return <StandaloneCenteredPage className="text-center"><TextShimmer role="status">{t("auth.guard.loading")}</TextShimmer></StandaloneCenteredPage>;
}

/** Keeps interactive authentication exclusively on Auth while preserving the originating app. */
export function CentralAuthenticationBoundary({ signInUrl, securityPath, defaultReturnPath }: {
  signInUrl: string; securityPath?: string; defaultReturnPath?: string;
}) {
  const started = useRef(false);
  const [failed, setFailed] = useState(false);
  const [error, setError] = useState<unknown>();
  useEffect(() => {
    if (started.current) return;
    started.current = true;
    const attempt = takeNavigationTransition();
    if (securityPath) {
      window.location.replace(carryNavigationTransition(new URL(window.location.pathname.startsWith(AuthenticationWebRoutes.Account) ? withoutNavigationTransition(window.location.pathname + window.location.search) : securityPath, signInUrl).toString()));
      return;
    }
    const returnPath = getRequestedReturnUrl(new URLSearchParams(window.location.search)) ?? defaultReturnPath;
    authenticationContinuationBegin({ returnPath: returnPath ? withoutNavigationTransition(returnPath) : null }, undefined, navigationTransitionSignal()).then(({ token }) => {
      if (!isCurrentNavigationTransition(attempt)) return;
      const method = window.location.pathname.startsWith(AuthenticationWebRoutes.SignIn + "/")
        ? window.location.pathname : AuthenticationWebRoutes.SignIn;
      const target = new URL(method, signInUrl);
      const continuation = new URL(AuthenticationWebRoutes.Continue, signInUrl);
      continuation.searchParams.set(AuthenticationSearchParams.Request, token);
      target.searchParams.set(AuthenticationSearchParams.ReturnUrl, continuation.pathname + continuation.search);
      window.location.replace(carryNavigationTransition(target.toString()));
    }).catch(error => { if (isCurrentNavigationTransition(attempt)) { setError(error); setFailed(true); } });
  }, [securityPath, signInUrl, defaultReturnPath]);
  return <AuthenticationProgress failed={failed} error={error} />;
}

/** Redeems the one-time, host- and browser-bound ticket and loads the app with its session. */
export function CentralAuthenticationHandoff() {
  const started = useRef(false);
  const [failed, setFailed] = useState(false);
  const [error, setError] = useState<unknown>();
  useEffect(() => {
    if (started.current) return;
    started.current = true;
    const attempt = takeNavigationTransition();
    const token = window.location.hash.slice(1);
    window.history.replaceState(null, "", window.location.pathname + window.location.search);
    if (!token) { setFailed(true); return; }
    authenticationTenantHandoffRedeem({ token }, undefined, navigationTransitionSignal()).then(result => { if (isCurrentNavigationTransition(attempt)) window.location.replace(carryNavigationTransition(result.returnUrl)); })
      .catch(error => { if (isCurrentNavigationTransition(attempt)) { setError(error); setFailed(true); } });
  }, []);
  return <AuthenticationProgress failed={failed} error={error} />;
}

async function completeContinuation(token: string, attempt: ReturnType<typeof takeNavigationTransition>) {
  const result = await authenticationContinuationComplete({ token }, undefined, navigationTransitionSignal());
  if (!isCurrentNavigationTransition(attempt)) return;
  const target = new URL(result.returnUrl, window.location.origin);
  const local = target.origin === window.location.origin;
  const restart = target.pathname === AuthenticationWebRoutes.SignIn && !target.search && !target.hash;
  if (target.username || target.password ||
      (!local && (target.protocol !== window.location.protocol || (!restart && target.pathname !== AuthenticationWebRoutes.Handoff)))) {
    throw new Error("Invalid authentication continuation destination");
  }
  window.location.replace(carryNavigationTransition(target.toString()));
}

/** Runs a correlated continuation from the sign-in frame that already owns it. */
export function useCentralSignInNavigation(enabled: boolean, navigate: AuthNavigate) {
  const started = useRef(false);
  const [progress, setProgress] = useState<{ failed: boolean; error?: unknown }>();
  const onNavigate = useCallback((href: string) => {
    if (!enabled || !isCentralContinuationReturnTo(href)) {
      navigate(href);
      return;
    }
    if (started.current) return;
    started.current = true;
    const attempt = takeNavigationTransition();
    setProgress({ failed: false });
    const token = new URL(href, window.location.origin).searchParams.get(AuthenticationSearchParams.Request);
    if (!token) {
      setProgress({ failed: true });
      return;
    }
    resetAntiforgeryToken();
    void completeContinuation(token, attempt).catch(error => {
      if (isCurrentNavigationTransition(attempt)) setProgress({ failed: true, error });
    });
  }, [enabled, navigate]);
  return { onNavigate, progress: progress && <AuthenticationProgress {...progress} /> };
}

/** Auth's signed-in continuation endpoint; anonymous visitors return here after authentication. */
export function CentralAuthenticationContinue() {
  const started = useRef(false);
  const [failed, setFailed] = useState(false);
  const [error, setError] = useState<unknown>();
  useEffect(() => {
    if (started.current) return;
    started.current = true;
    const attempt = takeNavigationTransition();
    const token = new URLSearchParams(window.location.search).get(AuthenticationSearchParams.Request);
    if (!token) { setFailed(true); return; }
    completeContinuation(token, attempt)
      .catch(error => {
        if (!isCurrentNavigationTransition(attempt)) return;
        if (error instanceof ApiError && error.status === 401) {
          const signIn = new URL(AuthenticationWebRoutes.SignIn, window.location.origin);
          signIn.searchParams.set(AuthenticationSearchParams.ReturnUrl, withoutNavigationTransition(window.location.pathname + window.location.search));
          window.location.replace(carryNavigationTransition(signIn.toString()));
        } else { setError(error); setFailed(true); }
      });
  }, []);
  return <AuthenticationProgress failed={failed} error={error} />;
}
