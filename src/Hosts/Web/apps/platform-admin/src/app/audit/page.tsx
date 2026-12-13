"use client";

import { TextShimmer } from "@heroui-pro/react/text-shimmer";

import { useAuthSession, usePlatformAuthorization } from "@vitarish/auth";
import { usePartiesPlatformGetTenants } from "@vitarish/platform";
import { PlatformSecurityAuditReviewPage } from "@vitarish/security";
import { CenteredRegion } from "@vitarish/ui";
import { useLocalizedText } from "@vitarish/localization";

export default function AuditPage() {
  const { isAuthenticated, isLoading: sessionLoading } = useAuthSession();
  const { hasAccess } = usePlatformAuthorization();
  const { t } = useLocalizedText();
  const tenants = usePartiesPlatformGetTenants({ query: { enabled: isAuthenticated && hasAccess } });

  if (sessionLoading) return <CenteredRegion><div role="status"><TextShimmer>{t("common.states.loading")}</TextShimmer></div></CenteredRegion>;
  if (!isAuthenticated || !hasAccess) return <CenteredRegion><h1 className="text-2xl font-semibold text-danger">{t("admin.forbiddenTitle")}</h1><p className="mt-2 text-muted">{t("admin.forbiddenDescription")}</p></CenteredRegion>;

  return (
    <PlatformSecurityAuditReviewPage
      tenants={tenants.data ?? []}
      tenantsLoading={tenants.isLoading}
      tenantsError={tenants.isError}
      onRetryTenants={() => void tenants.refetch()}
    />
  );
}
