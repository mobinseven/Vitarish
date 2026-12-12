import type { MetadataRoute } from "next";
import { supportedLocales } from "@vitarish/localization";
import { publicHref, publicPages, publicSiteOrigin } from "./publicRoutes";

export default function sitemap(): MetadataRoute.Sitemap {
  return publicPages.flatMap((page) => {
    const languages = Object.fromEntries(supportedLocales.map((locale) => [locale, `${publicSiteOrigin}${publicHref(locale, page)}`]));
    return Object.values(languages).map((url) => ({ url, alternates: { languages } }));
  });
}
