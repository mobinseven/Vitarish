import type { MetadataRoute } from "next";
import { supportedLocales } from "@vitarish/localization";
import { publicLanguageAlternates } from "../features/public-site/metadata";
import { publicHref, publicPages, publicSiteOrigin } from "./publicRoutes";

export default function sitemap(): MetadataRoute.Sitemap {
  return publicPages.flatMap((page) => {
    const languages = publicLanguageAlternates(page);
    return supportedLocales.map((locale) => ({
      url: new URL(publicHref(locale, page), publicSiteOrigin).href,
      alternates: { languages },
    }));
  });
}
