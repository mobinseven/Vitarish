"use client";

import type { ReactNode } from "react";
import { useCallback, useMemo, useState, useSyncExternalStore } from "react";
import {
  DashboardFrame,
  type DashboardContentMode,
  type DashboardIdentity,
  type DashboardMobileNavigation,
  type DashboardNavigationGroup,
  type DashboardNavigationItem,
} from "@vitarish/ui";
import { usePathname, useRouter } from "next/navigation";
import { destinationForPath } from "@/app/navigationRegistry";
import { Routes } from "@/app/routes";
import { signInHrefReturningTo, useAuthSession } from "@vitarish/auth";
import { useTenantAuthorization } from "@vitarish/auth";
import { resolveClinicAssistantScope } from "./clinicAssistantScope";
import { ClinicAssistantAside, ClinicVoiceMenuItem, ClinicVoiceToolbar, useClinicVoiceAvailable } from "@vitarish/clinic";
import { useLocalizedText, type MessageKey } from "@/localization";
import { darmanLogotypes } from "@/components/branding/darmanLogotypes";
import { CommandPalette } from "./CommandPalette/CommandPalette";
import { useClinicNavigation } from "@/components/clinic-navigation";

const subscribeToNothing = () => () => {};

/**
 * False while the server-rendered markup is hydrated and true afterwards. The page streams behind
 * `loading.tsx`, so the session can already be known on the client when the shell hydrates; the
 * shell keeps the server's loading identity until then so the first client render matches it.
 */
function useIsHydrated() {
  return useSyncExternalStore(subscribeToNothing, () => true, () => false);
}

export interface DashboardShellItem {
  href: string;
  icon: string;
  labelKey: MessageKey;
  badgeKey?: MessageKey;
  children?: readonly DashboardShellItem[];
  exactMatch?: boolean;
  /** Path prefixes whose pages count as this item for the active highlight. */
  owns?: readonly string[];
}

export interface DashboardShellNavGroup {
  labelKey: MessageKey;
  items: readonly DashboardShellItem[];
}

export interface DashboardShellProps {
  children: ReactNode;
  contentMode?: DashboardContentMode;
  navGroups: readonly DashboardShellNavGroup[];
  footerItems?: readonly DashboardShellItem[];
  mobileNavigation?: DashboardMobileNavigation;
  clinicOperationsAssistant?: boolean;
}

export function DashboardShell({
  children,
  contentMode = "page",
  footerItems = [],
  mobileNavigation = "sidebar",
  clinicOperationsAssistant = false,
  navGroups,
}: DashboardShellProps) {
  const voiceAvailable = useClinicVoiceAvailable();
  const router = useRouter();
  const pathname = usePathname();
  const { displayProfile, isAuthenticated, isLoading } = useAuthSession();
  const isHydrated = useIsHydrated();
  const { t } = useLocalizedText();
  const { hasAccess: canUseOperationsAssistant } = useTenantAuthorization("owner");
  const [operationsAssistantOpen, setOperationsAssistantOpen] = useState(false);
  const navigateToClinicScreen = useClinicNavigation();
  // The assistant page is the same conversation in full; a second live copy beside it would drift apart.
  const isAssistantPage = pathname === Routes.Clinic.Assistant || pathname.startsWith(`${Routes.Clinic.Assistant}/`);
  const showOperationsAssistant = clinicOperationsAssistant && canUseOperationsAssistant && !isAssistantPage;
  const clinicAssistantScope = useMemo(() => resolveClinicAssistantScope(pathname), [pathname]);
  const operationsAssistant = showOperationsAssistant ? <ClinicAssistantAside isOpen={operationsAssistantOpen} scope={clinicAssistantScope} onNavigate={navigateToClinicScreen} onNavigateToPatient={(patientId) => router.push(Routes.Clinic.Patients.Detail(patientId))} /> : undefined;

  const navigate = useCallback((href: string) => router.push(href), [router]);

  const sidebarIdentity = useMemo<DashboardIdentity>(() => {
    if (isLoading || !isHydrated) {
      return {
        accountHref: Routes.Account.Index,
        accountLabel: t("appShell.userMenu.account"),
        initials: "",
        label: t("common.states.loading"),
        subtitle: t("appShell.brand"),
      };
    }

    if (!isAuthenticated) {
      return {
        // Signing in from here brings the person back to this page.
        accountHref: signInHrefReturningTo(window.location.pathname + window.location.search, Routes.Login.Index),
        accountLabel: t("appShell.userMenu.account"),
        initials: t("appShell.brand").slice(0, 2).toUpperCase(),
        label: t("appShell.brand"),
        subtitle: t("appShell.userMenu.logIn"),
      };
    }

    return {
      accountHref: Routes.Account.Index,
      accountLabel: t("appShell.userMenu.account"),
      initials:
        displayProfile?.initials ??
        getInitials(displayProfile?.displayLabel ?? ""),
      label: displayProfile?.displayLabel ?? "",
      subtitle: t("appShell.userMenu.account"),
    };
  }, [displayProfile, isAuthenticated, isHydrated, isLoading, t, pathname]);

  // The sidebar highlights the destination a page belongs to, so child pages keep their parent lit.
  const currentPath = useMemo(
    () => destinationForPath(pathname, navGroups.flatMap((group) => group.items))?.href ?? pathname,
    [navGroups, pathname],
  );
  const navigationGroups = useMemo(
    () => navGroups.map((group) => toNavigationGroup(group, t)),
    [navGroups, t],
  );
  const footerNavigationItems = useMemo(
    // The session can resolve before hydration, so avoid a client-only sign-out item.
    () => footerItems
      .filter((item) => (isHydrated && isAuthenticated) || item.href !== Routes.Logout)
      .map((item) => toNavigationItem(item, t)),
    [footerItems, t, isAuthenticated, isHydrated],
  );

  return (
    <CommandPalette>
      {(commands) => (
        <DashboardFrame
          aside={operationsAssistant}
          asideMobile={showOperationsAssistant ? "sheet" : "hidden"}
          asideOpen={operationsAssistantOpen}
          asideToggleLabel={showOperationsAssistant ? t("appShell.operationsAssistant") : undefined}
          contentMode={contentMode}
          currentPath={currentPath}
          footerItems={footerNavigationItems}
          footerLabel={t("appShell.userMenu.signOut")}
          identity={sidebarIdentity}
          mobileNavigation={mobileNavigation}
          mobileAside={operationsAssistant}
          navigate={navigate}
          navigationGroups={navigationGroups}
          navigationLabel={t("appShell.navigation.dashboardMenu")}
          onAsideOpenChange={setOperationsAssistantOpen}
          sidebarBrand={
            <div className="flex w-full justify-center">
              <img src={darmanLogotypes.onLight} alt={t("practiceLanding.subBrand")} className="h-5 w-auto dark:hidden" />
              <img src={darmanLogotypes.onDark} alt={t("practiceLanding.subBrand")} className="hidden h-5 w-auto dark:block" />
            </div>
          }
          sidebarSupplement={commands}
          toolbar={voiceAvailable && !isAssistantPage ? <ClinicVoiceToolbar /> : undefined}
          skipLinkLabel={t("appShell.navigation.skipToContent")}
          title={null}
          workspaceOwnsNavbar={isAssistantPage}
        >
          {children}
        </DashboardFrame>
      )}
    </CommandPalette>
  );
}

function toNavigationGroup(
  group: DashboardShellNavGroup,
  t: (key: MessageKey) => string,
): DashboardNavigationGroup {
  return {
    label: t(group.labelKey),
    items: group.items.map((item) => toNavigationItem(item, t)),
  };
}

function toNavigationItem(
  item: DashboardShellItem,
  t: (key: MessageKey) => string,
): DashboardNavigationItem {
  return {
    href: item.href,
    after: item.href === Routes.Clinic.Assistant ? <ClinicVoiceMenuItem /> : undefined,
    icon: item.icon,
    label: t(item.labelKey),
    badge: item.badgeKey ? t(item.badgeKey) : undefined,
    children: item.children?.map((child) => toNavigationItem(child, t)),
    exactMatch: item.exactMatch,
  };
}

function getInitials(label: string) {
  return label
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0])
    .join("")
    .toUpperCase();
}
