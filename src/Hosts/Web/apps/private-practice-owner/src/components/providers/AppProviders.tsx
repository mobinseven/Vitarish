"use client";

import { useAuthSession } from "@vitarish/auth";
import { observeScheduleRecovery } from "@vitarish/clinic";
import { usePathname } from "next/navigation";
import { NavigationTransitionReadiness } from "@vitarish/auth/navigation-readiness";
import { AuthenticationWebRoutes } from "@vitarish/auth/routes";

import { Toast } from "@heroui/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { ThemeProvider } from "next-themes";
import { type ReactNode, useEffect, useLayoutEffect, useRef, useState } from "react";
import { MockApiBootstrap } from "@vitarish/mock-runtime";
import { navigationTransitionDocument, navigationTransitionRuntime } from "@vitarish/ui/navigation-runtime";
import { themeModeAttribute } from "@vitarish/ui/theme-palette";
import { themeModeOptions, themePreferenceStorageKey } from "./themeMode";

function ScheduleRecovery({ client }: { client: QueryClient }) {
  // Observe the existing session without initiating authentication on public routes.
  const { isAuthenticated, user, isError } = useAuthSession({ enabled: false });
  useEffect(() => {
    if (isAuthenticated && !isError) return observeScheduleRecovery(client);
  }, [client, isAuthenticated, isError, user?.userId]);
  return null;
}

export function Providers({ children, nonce }: { children: ReactNode; nonce?: string }) {
  const pathname = usePathname();
  const previousPath = useRef(pathname);
  useLayoutEffect(() => {
    if (previousPath.current === AuthenticationWebRoutes.Handoff && pathname !== previousPath.current) {
      navigationTransitionRuntime()?.release(navigationTransitionDocument.navigationParticipant);
    }
    previousPath.current = pathname;
  }, [pathname]);
  const [queryClient] = useState(
    () =>
      new QueryClient({
        defaultOptions: {
          queries: { staleTime: 5 * 60 * 1000, retry: 1 },
        },
      }),
  );

  return (
    <MockApiBootstrap><QueryClientProvider client={queryClient}>
      <ThemeProvider
        attribute={themeModeAttribute}
        storageKey={themePreferenceStorageKey}
        defaultTheme="system"
        themes={[...themeModeOptions]}
        enableSystem
        disableTransitionOnChange
        nonce={nonce}
      >
        {pathname !== AuthenticationWebRoutes.Handoff && <ScheduleRecovery client={queryClient} />}
        <NavigationTransitionReadiness sessionEnabled={pathname !== AuthenticationWebRoutes.Handoff} />
        {children}
        <Toast.Provider placement="bottom" />
      </ThemeProvider>
    </QueryClientProvider></MockApiBootstrap>
  );
}
