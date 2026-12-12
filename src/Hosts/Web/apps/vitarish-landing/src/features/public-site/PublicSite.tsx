import { HeaderIcon, Link, MarketingActionLink, Separator, Surface } from "./publicComponents";
import { supportedLocales, type SupportedLocale } from "@vitarish/localization";
import { readOnboardingUrl } from "@vitarish/journey/onboarding-host";
import { LandingRoutes } from "../../app/routes";
import { publicHref, publicPages, type PublicPage } from "../../app/publicRoutes";
import { catalogs } from "../../localization/messages";
import { readWhatsAppNumber, whatsappChatUrl } from "./whatsapp";
import { WelcomeBackPill } from "./welcome-back-pill";
import { publicCopy } from "./copy";
import { publicStructuredData } from "./metadata";
import { Team } from "./Team";
import { ThemeToggle } from "./ThemeToggle";
import styles from "./public-site.module.css";

const capabilityIcons = ["calendar-days", "messages", "list-check"];
const topicIcons = ["id-card", "people-group", "layer-group"];
const vornContactEmail = "hi@vorn.ir";

export function PublicSite({ locale, page, nonce }: { locale: SupportedLocale; page: PublicPage; nonce?: string }) {
  const copy = publicCopy[locale];
  const landing = catalogs[locale].landing;
  const content = copy.pages[page];
  const otherLocale = supportedLocales.find((candidate) => candidate !== locale)!;
  const onboardingUrl = page === "home" ? readOnboardingUrl(process.env) : null;
  const whatsappNumber = page === "contact" ? readWhatsAppNumber(process.env) : null;
  const overviewPages = publicPages.filter((key) => key !== "home");
  const home = publicHref(locale, "home");

  return (
    <div className={styles.site}>
      <script nonce={nonce} type="application/ld+json" dangerouslySetInnerHTML={{ __html: publicStructuredData(locale, page) }} />
      <header className={styles.header}>
        <div className={`${styles.container} ${styles.headerInner}`}>
          <Link className={styles.brand} href={home} aria-label={landing.editorial.home}>
            <img className="block h-6 w-auto dark:hidden" src="/Master-Hel-Logotype-Dark-®.svg" alt="" />
            <img className="hidden h-6 w-auto dark:block" src="/Master-Hel-Logotype-®.svg" alt="" />
          </Link>
          <nav className={styles.nav} aria-label={copy.navigation}>
            {overviewPages.map((key) => (
              <Link key={key} href={publicHref(locale, key)} aria-current={page === key ? "page" : undefined}>
                {copy.pages[key].label}
              </Link>
            ))}
          </nav>
          <div className={styles.controls}>
            <Link href={publicHref(otherLocale, page)} hrefLang={otherLocale} lang={otherLocale} aria-label={landing.header.languageTooltip}>{landing.header.language}</Link>
            <ThemeToggle label={copy.theme} />
            <MarketingActionLink action={{
              label: copy.signIn, href: LandingRoutes.SignIn, tone: "outline", tooltip: copy.signIn,
              icon: <i aria-hidden="true" className="fa-light fa-arrow-right-to-bracket" />,
            }} />
            <WelcomeBackPill />
          </div>
        </div>
      </header>
      <main className={`${styles.container} ${styles.main}`}>
        <div className={styles.intro}>
          <h1>{content.title}</h1>
          <p>{content.description}</p>
          {page === "home" && (
            <div className={styles.actions}>
              <MarketingActionLink action={{
                label: copy.pages.platform.title, href: publicHref(locale, "platform"), tooltip: copy.pages.platform.title,
                icon: <i aria-hidden="true" className="fa-light fa-layer-group" />,
              }} />
              <Link href={LandingRoutes.Purpose}>{landing.purpose.readMore}</Link>
            </div>
          )}
        </div>
        <Separator />
        {page === "home" && (
          <>
            <section aria-labelledby="public-capabilities" className={styles.capabilities}>
              <h2 id="public-capabilities">{copy.pages.capabilities.label}</h2>
              <div className={styles.tiles}>
                {copy.pages.capabilities.topics.slice(0, 3).map(([title, description], index) => (
                  <Surface key={title} className={styles.surface}>
                    <HeaderIcon icon={capabilityIcons[index]} />
                    <h3>{title}</h3>
                    <p>{description}</p>
                  </Surface>
                ))}
              </div>
              <Link href={publicHref(locale, "capabilities")}>{copy.allCapabilities}</Link>
            </section>
            <Surface role="region" className={styles.surface}>
              <h2>{copy.example}</h2>
              <p><strong>DARMAN</strong> · {copy.darman}</p>
              <div className={styles.actions}>
                <Link href={LandingRoutes.Darman}>{copy.darmanLink}</Link>
                {onboardingUrl && <Link href={onboardingUrl}>{landing.apps.practice.open}</Link>}
              </div>
            </Surface>
            <Team locale={locale} detailed={false} />
            <Surface role="region" className={styles.surface}>
              <h2>{copy.faq}</h2>
              <dl className={styles.questions}>
                {copy.questions.map(([question, answer]) => (
                  <div key={question}><dt>{question}</dt><dd>{answer}</dd></div>
                ))}
              </dl>
            </Surface>
          </>
        )}
        {page === "about" && <Team locale={locale} detailed />}
        {page !== "home" && (
          <div className={page === "contact" ? styles.questions : styles.tiles}>
            {content.topics.map(([title, description], index) => (
              <Surface key={title} role="region" className={styles.surface}>
                <HeaderIcon icon={topicIcons[index] ?? "circle-check"} />
                <h2>{title}</h2>
                <p>{description}</p>
                {page === "contact" && (index === 0
                  ? <Link href={LandingRoutes.Account}>{copy.signIn}</Link>
                  : <Link href={LandingRoutes.Darman}>{copy.darmanLink}</Link>)}
              </Surface>
            ))}
          </div>
        )}
        {page === "platform" && <Link href={publicHref(locale, "capabilities")}>{copy.pages.capabilities.title}</Link>}
        {page === "capabilities" && <Link href={publicHref(locale, "platform")}>{copy.pages.platform.title}</Link>}
        {page === "about" && <Link href={LandingRoutes.Purpose}>{landing.purpose.readMore}</Link>}
        {page === "contact" && (
          <Surface role="region" className={styles.surface}>
            <h2>{landing.brand.name}</h2>
            <p>{copy.emailLead}</p>
            <Link href={`mailto:${vornContactEmail}`}>{vornContactEmail}</Link>
            {whatsappNumber && <><p>{copy.contactLead}</p><Link href={whatsappChatUrl(whatsappNumber, landing.questions.contact.message)}>{landing.questions.contact.link}</Link></>}
          </Surface>
        )}
      </main>
      <footer className={styles.footer}>
        <div className={`${styles.container} ${styles.footerInner}`}>
          <Link href={home}>{landing.brand.name}</Link>
          <Link href={LandingRoutes.Purpose}>{landing.purpose.readMore}</Link>
          <Link href={publicHref(locale, "contact")}>{copy.pages.contact.title}</Link>
        </div>
      </footer>
    </div>
  );
}
