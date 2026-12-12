import type { Metadata } from "next";
import { CentralAuthenticationSessionRenewal } from "@vitarish/auth/central-server";
import { headers } from "next/headers";
import { I18nAppLayout, resolveI18nAppLocale } from "@vitarish/localization";
import { ContentSecurityPolicyNonceMeta, contentSecurityPolicyNonce } from "@vitarish/ui/content-security-policy";
import { ThemePaletteClassScript } from "@vitarish/ui/theme-palette";
import { NavigationTransitionDocument, navigationTransitionDocument } from "@vitarish/ui/navigation-document";
import { LandingRoutes } from "./routes";
import { isPublicSitePath, publicPathHeader, publicRoute } from "./publicRoutes";
import { AppProviders } from "../components/providers/AppProviders";
import { getMessages } from "../localization";
import { applicationFontVariables, inter } from "./fonts";
import { publicPaletteClasses, workspacePaletteClasses } from "./theme";
import "./globals.css";

export async function generateMetadata(): Promise<Metadata> {
  const headerStore = await headers();
  const { locale } = resolveI18nAppLocale({
    cookieHeader: headerStore.get("cookie"),
    acceptLanguageHeader: headerStore.get("accept-language"),
  });
  const messages = getMessages(locale) as { metadata: { root: { title: string; description: string } } };
  return {
    title: messages.metadata.root.title,
    description: messages.metadata.root.description,
    icons: { icon: "/512.webp", apple: "/512.webp" },
  };
}
export default async function RootLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  const headerStore = await headers();
  const nonce = contentSecurityPolicyNonce(headerStore);
  const path = headerStore.get(publicPathHeader);
  const publicSite = isPublicSitePath(path);
  const selectedLocale = publicRoute(path)?.locale;

  return (
    <>
      <head>
        <link rel="stylesheet" href="/fontawesome/css/all.min.css" />
        <ContentSecurityPolicyNonceMeta nonce={nonce} />
        <ThemePaletteClassScript classes={publicSite ? publicPaletteClasses : workspacePaletteClasses} nonce={nonce} />
      </head>
      <I18nAppLayout
        selectedLocale={selectedLocale}
        cookieHeader={headerStore.get("cookie")}
        acceptLanguageHeader={headerStore.get("accept-language")}
        getMessages={getMessages}
        htmlClassName={publicSite ? inter.variable : applicationFontVariables}
        bodyClassName={publicSite ? "public-site-theme bg-background text-foreground" : "bg-background text-foreground"}
      >
        {!publicSite && <NavigationTransitionDocument nonce={nonce} signInHref={LandingRoutes.SignIn} homeHref={LandingRoutes.Home} />}
        <div {...{ [navigationTransitionDocument.contentAttribute]: "" }} inert={!publicSite} suppressHydrationWarning>
        <AppProviders nonce={nonce}>
          <CentralAuthenticationSessionRenewal />
          {children}
        </AppProviders>
        </div>
      </I18nAppLayout>
    </>
  );
}
