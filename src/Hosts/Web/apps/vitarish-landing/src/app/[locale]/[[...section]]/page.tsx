import { headers } from "next/headers";
import { notFound } from "next/navigation";
import { contentSecurityPolicyNonce } from "@vitarish/ui/content-security-policy";
import { PublicSite } from "../../../features/public-site/PublicSite";
import { publicMetadata } from "../../../features/public-site/metadata";
import { publicRoute } from "../../publicRoutes";

type RouteProps = { params: Promise<{ locale: string; section?: string[] }> };

async function resolvePage(params: RouteProps["params"]) {
  const { locale, section = [] } = await params;
  const route = publicRoute(`/${[locale, ...section].join("/")}`);
  if (!route) notFound();
  return route;
}

export async function generateMetadata({ params }: RouteProps) {
  const { locale, page } = await resolvePage(params);
  return publicMetadata(locale, page);
}

export default async function LocalizedPublicPage({ params }: RouteProps) {
  const { locale, page } = await resolvePage(params);
  return <PublicSite locale={locale} page={page} nonce={contentSecurityPolicyNonce(await headers())} />;
}
