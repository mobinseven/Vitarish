import { supportedLocales, type SupportedLocale } from "@vitarish/localization";
import { LandingRoutes } from "./routes";

export const publicSiteOrigin = "https://vitarish.com";
export const publicPages = ["home", "platform", "capabilities", "about", "contact"] as const;
export type PublicPage = (typeof publicPages)[number];
export const publicPathHeader = "x-vitarish-public-path";

export function publicHref(locale: SupportedLocale, page: PublicPage): string {
  return `/${locale}${page === "home" ? "" : `/${page}`}`;
}

export function publicRoute(path: string | null) {
  for (const locale of supportedLocales) {
    const page = publicPages.find((candidate) => publicHref(locale, candidate) === path);
    if (page) return { locale, page };
  }
  return null;
}

export function isPublicSitePath(path: string | null) {
  return path === LandingRoutes.Home || publicRoute(path) !== null;
}
