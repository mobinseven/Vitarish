import { headers } from "next/headers";
import { resolveI18nAppLocale } from "@vitarish/localization";
import { contentSecurityPolicyNonce } from "@vitarish/ui/content-security-policy";
import { PublicSite } from "../features/public-site/PublicSite";
import { publicMetadata } from "../features/public-site/metadata";

function rootLocale(request: Awaited<ReturnType<typeof headers>>) {
  return resolveI18nAppLocale({
    cookieHeader: request.get("cookie"),
    acceptLanguageHeader: request.get("accept-language"),
  }).locale;
}

export async function generateMetadata() {
  return publicMetadata(rootLocale(await headers()), "home");
}

export default async function RootPage() {
  const request = await headers();
  return <PublicSite locale={rootLocale(request)} page="home" nonce={contentSecurityPolicyNonce(request)} />;
}
