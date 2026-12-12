import { scenarios } from "../../apps/vitarish-landing/src/features/public-site/scenarios";
import { expect, test } from "@playwright/test";
import path from "node:path";
import { LandingRoutes } from "../../apps/vitarish-landing/src/app/routes";
import { navigationTransitionDocument } from "../../shared/ui/src/navigation/transitionContract";
import { publicHref, publicPages, publicSiteOrigin } from "../../apps/vitarish-landing/src/app/publicRoutes";
import { teamCopy, teamSection } from "../../apps/vitarish-landing/src/features/public-site/teamCopy";
import { publicCopy } from "../../apps/vitarish-landing/src/features/public-site/copy";
import { catalogs } from "../../apps/vitarish-landing/src/localization/messages";
import {
  landingMockApp,
  mockScreenshotOutputEnvironmentKey,
  mockScreenshotRootFor,
  mockScreenshotScenarioEnvironmentKey,
  mockScenarios,
} from "../../scripts/spec-capture-options.mjs";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { getLocaleDirection, supportedLocales } from "../../shared/localization/src/locales";

const readyScenario = mockScenarios[0];
const scenario = process.env[mockScreenshotScenarioEnvironmentKey] ?? readyScenario;
const outputRoot = process.env[mockScreenshotOutputEnvironmentKey] ?? mockScreenshotRootFor(landingMockApp);
const frontDoorPath = LandingRoutes.Home;
const settleDelayMilliseconds = 500;
const transitionSelector = `#${navigationTransitionDocument.surfaceId}`;

test.describe.configure({ mode: "parallel" });

for (const locale of supportedLocales) {
  test(`${scenario} ${locale} front-door`, async ({ context, page }, testInfo) => {
    test.skip(scenario !== readyScenario, "Public pages render the same in every mock scenario.");
    const origin = new URL(testInfo.project.use.baseURL ?? "").origin;
    await context.addCookies([{ name: localeCookieName, value: locale, url: origin }]);
    const steps = path.join(outputRoot, scenario, `${locale}-${testInfo.project.name}`, "mock-landing");
    const alternateLocale = supportedLocales.find((candidate) => candidate !== locale)!;

    await page.goto(frontDoorPath, { waitUntil: "load" });
    await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
    await expect(page.getByRole("heading", { level: 1, name: publicCopy[locale].pages.home.title })).toBeVisible();
    const header = page.getByRole("banner");
    const platform = publicCopy[locale].pages.platform;
    const platformMenu = header.getByRole("button", { name: platform.label, exact: true });
    if (await platformMenu.isVisible()) {
      await platformMenu.click();
      await page.getByRole("menuitem", { name: publicCopy[locale].explore }).click();
    } else {
      await header.getByRole("button", { name: publicCopy[locale].navigation }).click();
      await page.getByRole("dialog").getByRole("link", { name: platform.label, exact: true }).click();
    }
    await expect(page).toHaveURL(new URL(publicHref(locale, "platform"), origin).href);

    for (const [index, section] of publicPages.entries()) {
      const currentPath = publicHref(locale, section);
      await page.goto(currentPath, { waitUntil: "load" });
      await expect(page.locator("html")).toHaveAttribute("dir", getLocaleDirection(locale));
      await expect(page.getByRole("heading", { level: 1, name: publicCopy[locale].pages[section].title })).toBeVisible();
      await expect(page.locator('link[rel="canonical"]')).toHaveAttribute("href", new URL(currentPath, publicSiteOrigin).href);
      await expect(page.getByRole("link", { name: catalogs[locale].landing.header.languageTooltip })).toHaveAttribute("href", publicHref(alternateLocale, section));
      await page.addStyleTag({ content: "nextjs-portal { display: none !important; }" });
      await page.evaluate(() => document.fonts.ready);
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
      await page.screenshot({ fullPage: true, path: path.join(steps, `public-${index + 1}-${section}.png`) });
      if (section === "home") {
        const demo = scenarios[locale];
        await page.getByRole("button", { name: demo.examples[1][0], exact: true }).click();
        await expect(page.getByText(demo.examples[1][2][0], { exact: true })).toBeVisible();
        await page.getByRole("button", { name: demo.after, exact: true }).click();
        await expect(page.getByText(demo.examples[2][2][1], { exact: true })).toBeVisible();
        await page.locator("#voice").screenshot({ path: path.join(steps, "voice-example.png") });
      }
    }

    await page.getByRole("link", { name: catalogs[locale].landing.header.languageTooltip }).click();
    await expect(page).toHaveURL(new URL(publicHref(alternateLocale, "contact"), origin).href);
    await expect(page.locator("html")).toHaveAttribute("lang", alternateLocale);
    await expect(page.locator("html")).toHaveAttribute("dir", getLocaleDirection(alternateLocale));
    await expect(page.getByRole("heading", { level: 1, name: publicCopy[alternateLocale].pages.contact.title })).toBeVisible();
  });
}

for (const locale of supportedLocales) {
  test(`${scenario} ${locale} purpose reading`, async ({ context, page }, testInfo) => {
    test.skip(scenario !== readyScenario, "The public article does not depend on mock data.");
    const text = catalogs[locale].landing;
    const origin = new URL(testInfo.project.use.baseURL ?? "").origin;
    await context.addCookies([{ name: localeCookieName, value: locale, url: origin }]);
    await page.goto(LandingRoutes.Home, { waitUntil: "load" });
    await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
    await page.locator(transitionSelector).waitFor({ state: "hidden" });
    await page.goto(LandingRoutes.Purpose, { waitUntil: "load" });
    await expect(page).toHaveURL(new URL(LandingRoutes.Purpose, origin).toString(), { timeout: 60_000 });
    await page.waitForLoadState("networkidle");
    await page.locator(transitionSelector).waitFor({ state: "hidden" });
    await expect(page).toHaveTitle(text.purpose.title);
    await expect(page.locator("html")).toHaveAttribute("dir", getLocaleDirection(locale));
    await expect(page.getByRole("heading", { level: 1, name: text.purpose.title })).toBeVisible();
    await expect(page.getByText(text.purpose.description)).toBeVisible();

    const header = page.getByRole("banner");
    const headerNavigation = header.getByRole("navigation", { name: text.editorial.navigation });
    const directHome = headerNavigation.getByRole("link", { name: text.editorial.home });
    const desktopNavigation = await directHome.isVisible();
    const menuButton = header.getByRole("button", { name: text.editorial.navigation });
    const brand = header.getByRole("link", { name: text.editorial.home }).last();
    const languageButton = header.getByRole("button", { name: text.header.language });
    await expect(menuButton).toHaveAttribute("title", text.editorial.navigationTooltip);
    const [menuBounds, brandBounds, languageBounds] = await Promise.all([
      menuButton.boundingBox(), brand.boundingBox(), languageButton.boundingBox(),
    ]);
    expect(menuBounds).not.toBeNull();
    expect(brandBounds).not.toBeNull();
    expect(languageBounds).not.toBeNull();
    expect(overlaps(menuBounds!, brandBounds!)).toBe(false);
    expect(overlaps(brandBounds!, languageBounds!)).toBe(false);
    const menu = page.getByRole("menu", { name: text.editorial.navigation });
    // A real click waits until the navigation transition no longer covers the article.
    await menuButton.click();
    await expect(menu.getByRole("menuitem", { name: desktopNavigation ? text.apps.practice.discover : text.editorial.home })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(menu).toBeHidden();
    await menuButton.focus();
    await page.keyboard.press("Enter");
    await expect(menu.getByRole("menuitem", { name: desktopNavigation ? text.apps.practice.discover : text.editorial.home })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(menu).toBeHidden();
    await expect(menuButton).toBeFocused();
    await menuButton.evaluate((element) => element.blur());
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
    await page.addStyleTag({ content: "nextjs-portal { display: none !important; }" });
    await page.screenshot({
      fullPage: true,
      path: path.join(outputRoot, scenario, `${locale}-${testInfo.project.name}`, "mock-landing", "02-purpose-article.png"),
    });
    const footer = page.getByRole("contentinfo");
    const footerNavigation = footer.getByRole("navigation", { name: text.editorial.navigation });
    const footerToggle = footerNavigation.getByRole("button", { name: text.editorial.navigation });
    await footerToggle.focus();
    await page.keyboard.press("Enter");
    await expect(footerToggle).toHaveAttribute("aria-expanded", "true");
    const footerHome = footerNavigation.getByRole("link", { name: text.editorial.home });
    await expect(footerHome).toBeVisible();
    await expect(footerHome).toHaveAttribute("href", LandingRoutes.Home);
    await footerToggle.evaluate((element) => element.blur());
    await footer.screenshot({
      path: path.join(outputRoot, scenario, `${locale}-${testInfo.project.name}`, "mock-landing", "03-purpose-footer-expanded.png"),
    });
    await footerToggle.focus();
    await page.keyboard.press("Enter");
    await expect(footerToggle).toHaveAttribute("aria-expanded", "false");
    await expect(footerHome).toBeHidden();
    const otherLocale = supportedLocales.find((candidate) => candidate !== locale)!;
    const otherText = catalogs[otherLocale].landing;
    await page.getByRole("button", { name: text.header.language }).click();
    await page.waitForLoadState("networkidle");
    await page.locator(transitionSelector).waitFor({ state: "hidden" });
    await expect(page.getByRole("heading", { level: 1, name: otherText.purpose.title })).toBeVisible();
    await expect(page).toHaveTitle(otherText.purpose.title);
    const otherHeader = page.getByRole("banner");
    if (desktopNavigation) {
      await otherHeader.getByRole("navigation", { name: otherText.editorial.navigation }).getByRole("link", { name: otherText.editorial.home }).click();
    } else {
      await otherHeader.getByRole("button", { name: otherText.editorial.navigation }).click();
      await page.getByRole("menu", { name: otherText.editorial.navigation }).getByRole("menuitem", { name: otherText.editorial.home }).click();
    }
    await expect(page).toHaveURL(new URL(LandingRoutes.Home, origin).toString());
  });
}

function overlaps(a: { x: number; y: number; width: number; height: number }, b: { x: number; y: number; width: number; height: number }) {
  return a.x < b.x + b.width && a.x + a.width > b.x && a.y < b.y + b.height && a.y + a.height > b.y;
}

for (const locale of supportedLocales) {
  test(`${scenario} ${locale} about team`, async ({ page }, testInfo) => {
    test.skip(scenario !== readyScenario, "The team introduction does not depend on mock data.");
    const team = teamCopy[locale];
    await page.goto(publicHref(locale, "home"), { waitUntil: "load" });
    await page.getByRole("link", { name: team.more }).click();
    const origin = new URL(testInfo.project.use.baseURL ?? "").origin;
    await expect(page).toHaveURL(new URL(`${publicHref(locale, "about")}#${teamSection}`, origin).toString());
    const region = page.getByRole("region", { name: team.title });
    for (const person of team.people) {
      await expect(region.getByRole("heading", { name: person.name })).toBeVisible();
      await expect(region.getByText(person.bio)).toBeVisible();
    }
    await page.addStyleTag({ content: "nextjs-portal { display: none !important; }" });
    await page.screenshot({
      fullPage: true,
      path: path.join(outputRoot, scenario, `${locale}-${testInfo.project.name}`, "mock-landing", "04-about-team.png"),
    });
  });
}

for (const locale of supportedLocales) {
  test(`${scenario} ${locale} content studio`, async ({ context, page }, testInfo) => {
    const text = catalogs[locale].contentsStudio;
    const origin = new URL(testInfo.project.use.baseURL ?? "").origin;
    const steps = path.join(outputRoot, scenario, `${locale}-${testInfo.project.name}`, "mock-content-studio");
    await context.addCookies([{ name: localeCookieName, value: locale, url: origin }]);
    await page.goto(LandingRoutes.Studio, { waitUntil: "load" });
    await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
    await page.waitForLoadState("networkidle");
    await page.locator(transitionSelector).waitFor({ state: "hidden" });
    await page.addStyleTag({ content: "nextjs-portal { display: none !important; }" });
    await expect(page.getByRole("heading", { level: 1, name: text.title })).toBeVisible();
    // The studio is a working tool: it fits the viewport width whatever the locale.
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
    await page.waitForTimeout(settleDelayMilliseconds);
    await page.screenshot({ fullPage: true, path: path.join(steps, "01-entries.png") });
    if (scenario !== readyScenario) return;

    // The type filter shows its All choice rather than an empty placeholder.
    await expect(page.getByRole("button", { name: new RegExp(text.all) }).first()).toBeVisible();
    const row = page.getByRole("listitem").filter({ hasText: "Our purpose" });
    await row.getByRole("button", { name: text.edit }).click();
    await expect(page.getByRole("button", { name: text.backToEntries })).toBeVisible();
    await expect(page.getByRole("heading", { level: 2, name: text.fields })).toBeVisible();
    await page.waitForLoadState("networkidle");
    await page.waitForTimeout(settleDelayMilliseconds);
    await page.screenshot({ fullPage: true, path: path.join(steps, "02-entry-editor.png") });

    await page.getByRole("button", { name: text.revisions }).click();
    const history = page.getByRole("dialog");
    await expect(history.getByText(text.revision.replace("{version}", "3"))).toBeVisible();
    await page.waitForTimeout(settleDelayMilliseconds);
    await page.screenshot({ path: path.join(steps, "03-revision-history.png") });
    await page.keyboard.press("Escape");
    await expect(history).toBeHidden();

    await page.getByRole("button", { name: text.backToEntries }).click();
    await page.getByRole("tab", { name: text.structure }).click();
    await expect(page.getByRole("heading", { level: 2, name: text.types })).toBeVisible();
    await page.waitForTimeout(settleDelayMilliseconds);
    await page.screenshot({ fullPage: true, path: path.join(steps, "04-structure.png") });
  });
}
