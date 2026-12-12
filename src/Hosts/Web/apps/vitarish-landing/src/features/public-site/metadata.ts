import type { Metadata } from "next";
import { supportedLocales, type SupportedLocale } from "@vitarish/localization";
import { LandingRoutes } from "../../app/routes";
import { publicHref, publicSiteOrigin, type PublicPage } from "../../app/publicRoutes";
import { catalogs } from "../../localization/messages";
import { publicCopy } from "./copy";
import { teamCopy, teamPortraits, teamSection } from "./teamCopy";

const absolute = (path: string) => new URL(path, publicSiteOrigin).href;
const pageUrl = (locale: SupportedLocale, page: PublicPage) => absolute(publicHref(locale, page));

export function publicMetadata(locale: SupportedLocale, page: PublicPage): Metadata {
  const { title, description } = publicCopy[locale].pages[page];
  const canonical = pageUrl(locale, page);
  return {
    title,
    description,
    alternates: {
      canonical,
      languages: {
        ...Object.fromEntries(supportedLocales.map((language) => [language, pageUrl(language, page)])),
        "x-default": page === "home" ? absolute(LandingRoutes.Home) : pageUrl("en", page),
      },
    },
    openGraph: { title, description, url: canonical, siteName: "Vitarish", type: "website", locale },
  };
}

export function publicStructuredData(locale: SupportedLocale, page: PublicPage): string {
  const copy = publicCopy[locale];
  const brand = catalogs[locale].landing.brand.name;
  const { title, description } = copy.pages[page];
  const organizationId = `${publicSiteOrigin}/#organization`;
  const websiteId = `${publicSiteOrigin}/#website`;
  const url = pageUrl(locale, page);
  const team = teamCopy[locale];
  const graph = [
    { "@type": "Organization", "@id": organizationId, name: "Vitarish", alternateName: "ویتاریش", url: publicSiteOrigin },
    { "@type": "WebSite", "@id": websiteId, name: brand, url: publicSiteOrigin, publisher: { "@id": organizationId }, inLanguage: supportedLocales },
    {
      "@type": page === "home" ? ["WebPage", "FAQPage"] : page === "about" ? "AboutPage" : page === "contact" ? "ContactPage" : "WebPage",
      "@id": url,
      url,
      name: title,
      description,
      inLanguage: locale,
      isPartOf: { "@id": websiteId },
      about: { "@id": organizationId },
      mainEntity: page === "home" ? copy.questions.map(([name, text]) => ({
        "@type": "Question", name, acceptedAnswer: { "@type": "Answer", text },
      })) : page === "about" ? team.people.map((person, index) => ({
        "@type": "Person",
        name: person.name,
        jobTitle: person.role,
        description: person.bio,
        image: absolute(teamPortraits[index].image),
        url: `${url}#${teamSection}`,
        worksFor: { "@type": "Organization", name: "VORN", alternateName: "Vanguards of Rationalist Networks" },
      })) : undefined,
    },
  ];
  return JSON.stringify({ "@context": "https://schema.org", "@graph": graph }).replace(/</g, "\\u003c");
}
