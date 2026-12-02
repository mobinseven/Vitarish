import { expect, test, type Page } from "@playwright/test";
import { Routes } from "../../apps/private-practice-owner/src/app/routes";
import { enMessages } from "../../apps/private-practice-owner/src/localization/messages/en";
import {
  twoHostE2eClinicOrigin,
  twoHostE2eForwardedForHeaderName,
  twoHostE2eLocaleEnvironmentKey,
  twoHostE2eDarmanOrigin,
  twoHostE2eOwnerUsernameEnvironmentKey,
  twoHostE2ePasswordEnvironmentKey,
  twoHostE2eSignInOrigin,
  twoHostE2eTenantBClinicOrigin,
} from "../../scripts/two-host-e2e-artifacts.mjs";
import { TENANT_HOST_HEADER } from "../../shared/api-client/src/apiFetch";
import { authenticationLoginPassword, getAuthenticationSessionGetQueryKey } from "../../shared/auth/src/api/generated/authentication/authentication";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { navigationTransitionDocument } from "../../shared/ui/src/navigation/transitionDocument";
import { faMessages } from "../../apps/private-practice-owner/src/localization/messages/fa";
import { generatedOperationPath } from "./generatedOperationPath";

// Signing in from any clinic page brings the person back to that exact page.
const ownerUsername = process.env[twoHostE2eOwnerUsernameEnvironmentKey];
const ownerPassword = process.env[twoHostE2ePasswordEnvironmentKey];
const passwordLoginPath = generatedOperationPath(authenticationLoginPassword);
const signInTimeoutMilliseconds = 120_000;
const pickerPaintBinding = "recordDarmanPickerPaint";
const locale = process.env[twoHostE2eLocaleEnvironmentKey] === "fa" ? "fa" : "en";
const messages = locale === "fa" ? faMessages : enMessages;

async function configureLocale(page: Page) {
  await page.context().addCookies([twoHostE2eDarmanOrigin, twoHostE2eClinicOrigin, twoHostE2eSignInOrigin]
    .map(url => ({ name: localeCookieName, value: locale, url })));
}

/** Signs in with a password on the central sign-in host, keeping the return target the redirect carried. */
async function signInWhereSent(page: Page, username = ownerUsername) {
  await page.waitForURL((url) => url.origin === twoHostE2eSignInOrigin && url.pathname.startsWith(Routes.Login.Index), {
    timeout: signInTimeoutMilliseconds,
  });
  const sentTo = new URL(page.url());
  expect(sentTo.search, "the sign-in host carries where to continue").not.toBe("");
  if (sentTo.pathname !== Routes.Login.Password) {
    await page.goto(`${twoHostE2eSignInOrigin}${Routes.Login.Password}${sentTo.search}`, { waitUntil: "domcontentloaded" });
  }
  await expect(page.locator('button[type="submit"]')).toBeEnabled({ timeout: 60_000 });
  await page.locator('input[name="username"]').fill(username!);
  await page.locator('input[name="password"]').fill(ownerPassword!);
  const documents: string[] = [];
  const routeVisits: string[] = [];
  page.on("framenavigated", frame => {
    if (frame !== page.mainFrame()) return;
    const { origin, pathname } = new URL(frame.url());
    routeVisits.push(origin + pathname);
  });
  page.on("request", request => {
    if (!request.isNavigationRequest() || request.frame() !== page.mainFrame()) return;
    const { origin, pathname } = new URL(request.url());
    documents.push(origin + pathname);
  });
  const [response] = await Promise.all([
    page.waitForResponse((candidate) => candidate.url().endsWith(passwordLoginPath) && candidate.request().method() === "POST"),
    page.locator('button[type="submit"]').click(),
  ]);
  expect(response.status()).toBe(200);
  return { documents, routeVisits };
}

for (const target of [
  { name: "the clinic password sign-in", entry: Routes.Login.Password, path: Routes.Home },
  { name: "a clinic deep link", entry: Routes.Clinic.Patients.Index, path: Routes.Clinic.Patients.Index },
]) {
  test(`a signed-out visitor to ${target.name} signs in and returns to it`, async ({ page, context }, testInfo) => {
    expect(ownerUsername).toBeTruthy();
    expect(ownerPassword).toBeTruthy();
    await context.setExtraHTTPHeaders({ [twoHostE2eForwardedForHeaderName]: "198.51.100.228" });
    await configureLocale(page);
    await page.goto(`${twoHostE2eClinicOrigin}${target.entry}`, { waitUntil: "domcontentloaded" });
    const { documents, routeVisits } = await signInWhereSent(page);
    await expect(page.getByText(messages.journey.error.title)).toHaveCount(0);

    const expected = new URL(target.path, twoHostE2eClinicOrigin);
    await page.waitForURL(
      (url) => url.origin === expected.origin && url.pathname === expected.pathname && url.search === expected.search,
      { timeout: signInTimeoutMilliseconds },
    );
    await expect(page.locator(`#${navigationTransitionDocument.surfaceId}`)).toBeHidden();
    expect(documents).toEqual([twoHostE2eClinicOrigin + Routes.Handoff]);
    expect(routeVisits).not.toContain(twoHostE2eSignInOrigin + Routes.SignInContinue);
    await page.screenshot({ path: testInfo.outputPath("clinic-destination.png") });
  });
}

const darmanCases = [
  { count: 0, username: "e2e-darman-no-clinic" },
  { count: 1, username: ownerUsername },
  { count: 2, username: "e2e-sign-in-user" },
];

for (const { count, username } of darmanCases) {
  test(`Darman sign-in stays in Darman with ${count} eligible clinics`, async ({ page, context }, testInfo) => {
    await configureLocale(page);
    await context.setExtraHTTPHeaders({ [twoHostE2eForwardedForHeaderName]: `198.51.100.${230 + count}` });
    let pickerPainted = false;
    if (count === 1) {
      await page.exposeFunction(pickerPaintBinding, () => { pickerPainted = true; });
      await page.addInitScript(({ origin, title, binding }) => {
        if (window.location.origin !== origin) return;
        const observer = new MutationObserver(() => {
          requestAnimationFrame(() => {
            const heading = Array.from(document.querySelectorAll("h1")).find(item => item.textContent?.trim() === title);
            if (!heading?.getClientRects().length) return;
            observer.disconnect();
            void (window as unknown as Record<string, () => Promise<void>>)[binding]();
          });
        });
        observer.observe(document, { subtree: true, childList: true });
      }, { origin: twoHostE2eDarmanOrigin, title: messages.workspaceSelection.title, binding: pickerPaintBinding });
    }
    await page.goto(twoHostE2eDarmanOrigin + Routes.Login.Password);
    const { documents, routeVisits } = await signInWhereSent(page, username);
    const picker = page.getByRole("heading", { name: messages.workspaceSelection.title });
    const main = page.getByRole("main");
    const surface = page.locator(`#${navigationTransitionDocument.surfaceId}`);
    if (count === 1) {
      await expect(page).toHaveURL(twoHostE2eClinicOrigin + Routes.Home, { timeout: signInTimeoutMilliseconds });
      await expect(surface).toBeHidden();
      await expect(main.getByRole("heading", { name: messages.home.dashboard.title })).toBeVisible();
      await expect(picker).toHaveCount(0);
      expect(pickerPainted).toBe(false);
      expect(routeVisits).not.toContain(twoHostE2eSignInOrigin + Routes.SignInContinue);
      expect(documents).toEqual([
        twoHostE2eDarmanOrigin + Routes.Handoff,
        twoHostE2eClinicOrigin + Routes.Login.Index,
        twoHostE2eSignInOrigin + Routes.Login.Index,
        twoHostE2eClinicOrigin + Routes.Handoff,
      ]);
      await page.screenshot({ path: testInfo.outputPath("darman-dashboard.png") });
      return;
    }
    await expect(picker).toBeVisible({ timeout: signInTimeoutMilliseconds });
    await expect.poll(() => new URL(page.url()).pathname).toBe(Routes.WorkspaceSelection);
    expect(new URL(page.url()).origin).toBe(twoHostE2eDarmanOrigin);
    expect(documents).toEqual([twoHostE2eDarmanOrigin + Routes.Handoff]);
    expect(routeVisits).not.toContain(twoHostE2eSignInOrigin + Routes.SignInContinue);
    if (count === 0) {
      await expect(main.getByText(messages.workspaceSelection.empty)).toBeVisible();
      await expect(main.getByRole("button", { name: messages.workspaceSelection.create })).toBeVisible();
      const sessionPath = getAuthenticationSessionGetQueryKey()[0];
      const clinic = new URL(sessionPath, twoHostE2eClinicOrigin);
      const unauthorized = await page.request.get(clinic.toString(), { headers: { [TENANT_HOST_HEADER]: clinic.host } });
      expect(unauthorized.status()).toBe(401);
    } else {
      await expect(main.getByRole("listitem")).toHaveCount(count);
    }
    await page.screenshot({ path: testInfo.outputPath("darman-workspaces.png") });
    if (count > 1) {
      await main.getByRole("listitem").first().getByRole("button").click();
      await expect(page).toHaveURL(url =>
        [twoHostE2eClinicOrigin, twoHostE2eTenantBClinicOrigin].includes(url.origin) && url.pathname === Routes.Home,
      { timeout: signInTimeoutMilliseconds });
      await expect(main.getByRole("heading", { name: messages.home.dashboard.title })).toBeVisible();
    }
  });
}
