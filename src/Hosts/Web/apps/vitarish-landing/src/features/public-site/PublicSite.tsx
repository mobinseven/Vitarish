import { stories } from "./stories";
import { PublicMenu } from "./PublicMenu";
import { buttonVariants } from "@heroui/styles";
import { Card, Link } from "./publicComponents";
import { supportedLocales, type SupportedLocale } from "@vitarish/localization";
import { readOnboardingUrl } from "@vitarish/journey/onboarding-host";
import { LandingRoutes } from "../../app/routes";
import { publicHref, publicPages, type PublicPage } from "../../app/publicRoutes";
import { catalogs } from "../../localization/messages";
import { WelcomeBackPill } from "./welcome-back-pill";
import { publicCopy } from "./copy";
import { publicStructuredData } from "./metadata";
import { Team } from "./Team";
import { ThemeToggle } from "./ThemeToggle";
import { Consultation } from "./Consultation";
import { VoiceDemo } from "./VoiceDemo";
import styles from "./public-site.module.css";

const consultationEmail = "info@vitarish.com";
const problemIcons = ["file-lines", "magnifying-glass", "list-check", "people-group", "calendar-days", "layer-group"];

function Action({ label, href, icon, primary }: { label: string; href: string; icon: string; primary?: boolean }) {
  return <a href={href} title={label} className={buttonVariants({ variant: primary ? "primary" : "outline", size: "lg" })}>
    <i className={`fa-light fa-${icon}`} aria-hidden="true" />
    {label}
  </a>;
}

function CardGrid({ topics, icons = [] }: { topics: readonly (readonly [string, string])[]; icons?: string[] }) {
  return (
    <div className={styles.grid}>
      {topics.map(([title, description], index) => (
        <Card className={styles.card} key={title}>
          {icons[index] && <i className={`fa-light fa-${icons[index]} ${styles.cardIcon}`} aria-hidden="true" />}
          <h3>{title}</h3>
          <p>{description}</p>
        </Card>
      ))}
    </div>
  );
}

export function PublicSite({ locale, page, nonce }: { locale: SupportedLocale; page: PublicPage; nonce?: string }) {
  const copy = publicCopy[locale];
  const landing = catalogs[locale].landing;
  const story = page === "home" || page === "contact" ? undefined : stories[locale][page];
  const content = copy.pages[page];
  const otherLocale = supportedLocales.find((candidate) => candidate !== locale)!;
  const onboardingUrl = page === "home" || page === "solutions" ? readOnboardingUrl(process.env) : null;
  const home = publicHref(locale, "home");
  const contact = publicHref(locale, "contact");
  const consultationRecipient = process.env.VITARISH_CONSULTATION_RECIPIENT;
  const consultationEnabled = consultationRecipient === undefined || consultationRecipient === consultationEmail;
  const pageLink = (key: PublicPage, label = copy.pages[key].label) => (
    <Link href={publicHref(locale, key)} aria-current={page === key ? "page" : undefined}>{label}</Link>
  );
  const menuLink = (key: PublicPage, label = copy.pages[key].label) => ({ href: publicHref(locale, key), label, current: page === key });
  const darmanLink = { href: LandingRoutes.Darman, label: copy.darmanLink };
  const languageLink = <Link href={publicHref(otherLocale, page)} hrefLang={otherLocale} lang={otherLocale} aria-label={landing.header.languageTooltip}>{landing.header.language}</Link>;
  const darman = (
    <Card className={`${styles.card} ${styles.darman}`}>
      {page === "home" && <p className={styles.caption}>{copy.example}</p>}
      <h3 className={styles.darmanName} lang="en">DARMAN</h3>
      <p>{copy.darman}</p>
      <div className={styles.actions}>
        <Link href={LandingRoutes.Darman}>{copy.darmanLink}</Link>
        {onboardingUrl && <Link href={onboardingUrl}>{landing.apps.practice.open}</Link>}
      </div>
    </Card>
  );

  return (
    <div className={styles.site}>
      <script nonce={nonce} type="application/ld+json" dangerouslySetInnerHTML={{ __html: publicStructuredData(locale, page) }} />
      <header className={styles.header}>
        <div className={`${styles.container} ${styles.headerInner}`}>
          <Link className={styles.brand} href={home} aria-label={landing.editorial.home}>
            <img className={styles.lightImage} src="/Master-Hel-Logotype-Dark-®.svg" alt="" />
            <img className={styles.darkImage} src="/Master-Hel-Logotype-®.svg" alt="" />
          </Link>
          <nav className={styles.desktopNav} aria-label={copy.navigation}>
            <PublicMenu label={copy.pages.platform.label} links={[menuLink("platform", copy.explore), menuLink("purpose")]} />
            <PublicMenu label={copy.pages.solutions.label} links={[menuLink("solutions", copy.solutionsLink), darmanLink]} />
            {pageLink("about")}
            {pageLink("contact")}
          </nav>
          <div className={styles.controls}>
            {languageLink}
            <ThemeToggle label={copy.theme} />
            <div className={styles.desktopSignIn}><Action label={copy.signIn} href={LandingRoutes.SignIn} icon="arrow-right-to-bracket" /></div>
            <div className={styles.desktopSignIn}><WelcomeBackPill /></div>
            <PublicMenu mobile rtl={locale === "fa"} label={copy.navigation} closeLabel={copy.closeMenu} links={[
              ...publicPages.filter((key) => key !== "home").map((key) => menuLink(key)),
              darmanLink,
              { href: LandingRoutes.SignIn, label: copy.signIn },
            ]} />
          </div>
        </div>
      </header>
      <main>
        <div className={`${styles.container} ${page === "home" ? styles.hero : styles.intro}`}>
          {page === "home" && <div className={styles.mark} aria-hidden="true">
            <img className={styles.lightImage} src="/brand/mark-dark.svg" alt="" />
            <img className={styles.darkImage} src="/brand/mark-light.svg" alt="" />
          </div>}
          <h1>{content.title}</h1>
          <p>{content.description}</p>
          {page === "home" && <div className={styles.actions}>
            <Action label={copy.consult} href={contact} icon="calendar-days" primary />
            <Action label={copy.explore} href={publicHref(locale, "platform")} icon="layer-group" />
          </div>}
        </div>
        {page === "home" && <>
          <VoiceDemo locale={locale} />
          <section aria-labelledby="everyday-work" className={`${styles.band} ${styles.alternate}`}>
            <div className={styles.container}>
              <h2 id="everyday-work">{copy.problemsTitle}</h2>
              <CardGrid topics={copy.problems} icons={problemIcons} />
            </div>
          </section>
          <section aria-labelledby="specialized-work" className={styles.band}>
            <div className={`${styles.container} ${styles.split}`}>
              <div>
                <h2 id="specialized-work">{copy.solutionsTitle}</h2>
                <p>{copy.solutionsDescription}</p>
                <div className={styles.actions}><Action label={copy.solutionsLink} href={publicHref(locale, "solutions")} icon="layer-group" /></div>
              </div>
              {darman}
            </div>
          </section>
        </>}
        {(page === "home" || page === "about") && <Team locale={locale} detailed={page === "about"} />}
        {content.topics.length > 0 && <div className={`${styles.band} ${styles.alternate}`}><div className={styles.container}>
          <div className={content.topics.length === 2 ? styles.teamGrid : styles.grid}>
            {content.topics.map(([title, description]) => <Card className={styles.card} key={title}><h2>{title}</h2><p>{description}</p></Card>)}
          </div>
        </div></div>}
        {story && <section className={styles.band}>
          <div className={`${styles.container} ${styles.split}`}>
            <h2>{story[0]}</h2>
            <div><p>{story[1]}</p><p>{story[2]}</p></div>
          </div>
        </section>}
        {page === "solutions" && <section className={`${styles.band} ${styles.alternate}`} aria-label={copy.example}>
          <div className={`${styles.container} ${styles.split}`}><h2>{copy.example}</h2>{darman}</div>
        </section>}
        {page === "contact" ? <div className={`${styles.container} ${styles.contact}`}>
          {consultationEnabled && <Consultation locale={locale} />}
          <p>{copy.emailLead} <Link href={`mailto:${consultationEmail}`}>{consultationEmail}</Link></p>
        </div> : <section aria-labelledby="consultation-title" data-theme="dark" className={`${styles.band} ${styles.darkBand}`}>
          <div className={`${styles.container} ${styles.split}`}>
            <div><h2 id="consultation-title">{copy.ctaTitle}</h2><p>{copy.ctaDescription}</p></div>
            <div><Action label={copy.consult} href={contact} icon="calendar-days" primary /></div>
          </div>
        </section>}
      </main>
      <footer data-theme="dark" className={`${styles.footer} ${styles.darkBand}`}>
        <div className={`${styles.container} ${styles.footerInner}`}>
          <div>
            <Link className={styles.brand} href={home} aria-label={landing.editorial.home}>
              <img src="/Master-Hel-Logotype-®.svg" alt="" />
            </Link>
            <p>{copy.pages.home.description}</p>
          </div>
          <nav className={styles.footerNav} aria-label={copy.footerNavigation}>
            {publicPages.filter((key) => key !== "home").map((key) => <div key={key}>{pageLink(key)}</div>)}
            <Link href={LandingRoutes.Darman}>{copy.darmanLink}</Link>
          </nav>
          <div className={styles.footerContact}>
            <strong>VORN</strong>
            <Link href={`mailto:${consultationEmail}`}>{consultationEmail}</Link>
            <Link href={LandingRoutes.SignIn}>{copy.signIn}</Link>
          </div>
        </div>
      </footer>
    </div>
  );
}
