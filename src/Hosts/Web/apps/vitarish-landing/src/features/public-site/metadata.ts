import type { Metadata } from "next";
import { supportedLocales, type SupportedLocale } from "@vitarish/localization";
import { LandingRoutes } from "../../app/routes";
import { publicHref, publicSiteOrigin, type PublicPage } from "../../app/publicRoutes";
import { publicCopy } from "./copy";
import { teamCopy, teamPortraits } from "./teamCopy";

const absolute = (path: string) => new URL(path, publicSiteOrigin).href;
const pageUrl = (locale: SupportedLocale, page: PublicPage) => absolute(publicHref(locale, page));

export function publicLanguageAlternates(page: PublicPage) {
  return {
    ...Object.fromEntries(supportedLocales.map((language) => [language, pageUrl(language, page)])),
    "x-default": page === "home" ? absolute(LandingRoutes.Home) : pageUrl("en", page),
  };
}

export function publicMetadata(locale: SupportedLocale, page: PublicPage): Metadata {
  const { title, description } = publicCopy[locale].pages[page];
  const canonical = pageUrl(locale, page);
  return {
    title,
    description,
    alternates: { canonical, languages: publicLanguageAlternates(page) },
    openGraph: { title, description, url: canonical, siteName: "Vitarish", type: "website", locale },
  };
}

export function publicStructuredData(locale: SupportedLocale, page: PublicPage): string {
  const copy = publicCopy[locale];
  const { title, description } = copy.pages[page];
  const organizationId = `${publicSiteOrigin}/#organization`;
  const websiteId = `${publicSiteOrigin}/#website`;
  const platformId = `${publicSiteOrigin}/#platform`;
  const darmanId = `${LandingRoutes.Darman}/#application`;
  const publisher = { "@id": organizationId };
  const url = pageUrl(locale, page);
  const people = teamCopy[locale].people.map((person, index) => ({
    "@type": "Person",
    "@id": `${publicSiteOrigin}${teamPortraits[index].image}#person`,
    name: person.name,
    jobTitle: person.role,
    description: person.bio,
    image: absolute(teamPortraits[index].image),
    worksFor: publisher,
  }));
  const mainEntity = page === "about" || page === "contact" || page === "purpose" ? publisher
    : { "@id": page === "solutions" ? darmanId : platformId };
  const graph = [
    { "@type": "Organization", "@id": organizationId, name: "VORN", alternateName: "Vanguards of Rationalist Networks", foundingDate: "2019", url: pageUrl(locale, "about") },
    { "@type": "WebSite", "@id": websiteId, name: "Vitarish", url: publicSiteOrigin, publisher, inLanguage: supportedLocales },
    { "@type": "SoftwareApplication", "@id": platformId, name: "Vitarish", description: copy.pages.platform.description, url: pageUrl(locale, "platform"), publisher },
    ...((page === "home" || page === "solutions") ? [
      { "@type": "SoftwareApplication", "@id": darmanId, name: "DARMAN", description: copy.darman, url: LandingRoutes.Darman, publisher, isPartOf: { "@id": platformId } },
    ] : []),
    ...((page === "home" || page === "about") ? people : []),
    {
      "@type": page === "about" ? "AboutPage" : page === "contact" ? "ContactPage" : "WebPage",
      "@id": url,
      url,
      name: title,
      description,
      inLanguage: locale,
      isPartOf: { "@id": websiteId },
      mainEntity,
    },
  ];
  return JSON.stringify({ "@context": "https://schema.org", "@graph": graph }).replace(/</g, "\\u003c");
}
