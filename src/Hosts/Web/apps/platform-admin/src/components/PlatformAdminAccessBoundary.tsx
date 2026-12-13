"use client";

import { TextShimmer } from "@heroui-pro/react/text-shimmer";

import { useEffect } from "react";
import { usePathname, useRouter } from "next/navigation";
import { currentReturnPath, useAuthSession, usePlatformAuthorization } from "@vitarish/auth";
import { navigationTransitionStates, useNavigationTransitionParticipant } from "@vitarish/ui/navigation-runtime";
import { CenteredRegion } from "@vitarish/ui";
import { useLocalizedText } from "@vitarish/localization";
import { ItemCard } from "@heroui-pro/react";
import { FaIcon } from "@vitarish/ui";
import Link from "next/link";
import { Routes } from "../app/routes";
import { AuthenticationSearchParams, AuthenticationWebRoutes } from "@vitarish/auth/routes";

export function PlatformAdminAccessBoundary({
  children,
}: {
  children: React.ReactNode;
}) {
  const pathname = usePathname();
  const router = useRouter();
  const { isAuthenticated, isLoading, isError } = useAuthSession();
  const { hasAccess } = usePlatformAuthorization();
  const { t } = useLocalizedText();
  const isAuthenticationRoute = pathname.startsWith(Routes.Login) || pathname === AuthenticationWebRoutes.Handoff;
  const covered = useNavigationTransitionParticipant(!isAuthenticationRoute && (isLoading || (!isAuthenticated && !isError)),
    !isAuthenticationRoute && isError ? navigationTransitionStates.Failed : !isAuthenticationRoute && isAuthenticated && !hasAccess ? navigationTransitionStates.InteractionRequired : undefined);

  useEffect(() => {
    if (!isAuthenticationRoute && !isLoading && !isError && !isAuthenticated) {
      const query = new URLSearchParams({ [AuthenticationSearchParams.ReturnUrl]: currentReturnPath() ?? pathname });
      router.replace(`${Routes.Login}?${query}`);
    }
  }, [isAuthenticated, isError, isLoading, isAuthenticationRoute, pathname, router]);

  if (isAuthenticationRoute) {
    return <>{children}</>;
  }

  if (isLoading) {
    if (covered) return null;
    return (
      <CenteredRegion>
        <div role="status">
          <TextShimmer>{t("common.states.loading")}</TextShimmer>
        </div>
      </CenteredRegion>
    );
  }

  if (isError && !isAuthenticated) {
    return (
      <CenteredRegion>
        <main role="main" className="text-center">
          <p className="text-muted">{t("admin.sessionUnavailable")}</p>
        </main>
      </CenteredRegion>
    );
  }

  if (!isAuthenticated) {
    if (covered) return null;
    return (
      <CenteredRegion>
        <div role="status">
          <TextShimmer>{t("common.states.loading")}</TextShimmer>
        </div>
      </CenteredRegion>
    );
  }

  if (isAuthenticated && !hasAccess) {
    return (
      <CenteredRegion>
        <main role="main" className="text-center">
          <p className="text-6xl font-semibold tracking-tight text-danger">
            {t("admin.forbiddenCode")}
          </p>
          <h1 className="mt-4 text-2xl font-semibold text-danger">
            {t("admin.forbiddenTitle")}
          </h1>
          <p className="mt-2 text-muted">{t("admin.forbiddenDescription")}</p>
          <nav
            aria-label={t("admin.recoveryNavigation")}
            className="mx-auto mt-8 flex max-w-2xl flex-wrap justify-center gap-4 text-start"
          >
            {(
              [
                {
                  href: Routes.Root,
                  icon: "house",
                  iconClassName: "bg-accent/10 text-accent",
                  title: "homeTitle",
                  description: "homeDescription",
                },
                {
                  href: Routes.Logout,
                  icon: "arrow-right-from-bracket",
                  iconClassName: "bg-danger/10 text-danger",
                  title: "logoutTitle",
                  description: "logoutDescription",
                },
              ] as const
            ).map((item) => (
              <ItemCard<"a">
                key={item.href}
                className="w-full max-w-[18rem] flex-1 basis-[14rem]"
                render={(props) => <Link {...props} href={item.href} />}
              >
                <ItemCard.Icon
                  className={`size-12 rounded-2xl ${item.iconClassName}`}
                >
                  <FaIcon
                    icon={item.icon}
                    aria-hidden="true"
                    className="text-xl"
                  />
                </ItemCard.Icon>
                <ItemCard.Content className="gap-1">
                  <ItemCard.Title>{t(`admin.${item.title}`)}</ItemCard.Title>
                  <ItemCard.Description>
                    {t(`admin.${item.description}`)}
                  </ItemCard.Description>
                </ItemCard.Content>
                <ItemCard.Action>
                  <FaIcon
                    icon="chevron-right"
                    aria-hidden="true"
                    className="size-4 text-muted rtl:rotate-180"
                  />
                </ItemCard.Action>
              </ItemCard>
            ))}
          </nav>
        </main>
      </CenteredRegion>
    );
  }

  return <>{children}</>;
}
