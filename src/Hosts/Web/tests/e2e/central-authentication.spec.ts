import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { Routes as AdminRoutes } from "../../apps/platform-admin/src/app/routes";
import { Routes as PatientRoutes } from "../../apps/patients/src/app/routes";
import { Routes as ProjectRoutes } from "../../apps/vitarish-pm/src/app/routes";
import { Routes as KnowledgeRoutes } from "../../apps/knowledge-qa-demo/src/app/routes";
import { getMessages } from "../../apps/platform-admin/src/localization/messages";
import { AuthenticationSearchParams, AuthenticationWebRoutes } from "../../shared/auth/src/routes";
import { authenticationContinuationBegin, authenticationTenantHandoffRedeem, authenticationAntiforgeryGet, authenticationBrowserSessionsGet, authenticationLoginPassword, authenticationLogoutPost, authenticationSessionGet } from "../../shared/auth/src/api/generated/authentication/authentication";
import { REQUEST_ID_HEADER, TENANT_HOST_HEADER } from "../../shared/api-client/src/apiFetch";
import { navigationTransitionDocument } from "../../shared/ui/src/navigation/transitionContract";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { submitEmailCodeOnSharedHost } from "./emailCodeSignIn";
import { submitPasswordOnSignInHost } from "./signInHost";
import { twoHostE2eClinicOrigin, twoHostE2eOwnerUsernameEnvironmentKey, twoHostE2eForwardedForHeaderName, twoHostE2eKnowledgeOrigin, twoHostE2ePasswordEnvironmentKey, twoHostE2ePatientsOrigin, twoHostE2ePlatformAdminOrigin, twoHostE2eProjectManagementOrigin, twoHostE2eProofScreenshotEnvironmentKey, twoHostE2eSignInOrigin } from "../../scripts/two-host-e2e-artifacts.mjs";
import { generatedOperationPath } from "./generatedOperationPath";
import type { BrowserSessionsResponse } from "../../shared/auth/src/api/generated/authentication/model";

async function post(page: Page, path: string, body: unknown) {
  return page.evaluate(async ({ path, body, tenantHeader, requestIdHeader, antiforgeryPath }) => {
    const headers = { [tenantHeader]: window.location.host };
    const anti = await (await fetch(antiforgeryPath, { headers, credentials: "include" })).json();
    return (await fetch(path, { method: "POST", credentials: "include", headers: { ...headers, "Content-Type": "application/json", [requestIdHeader]: crypto.randomUUID(), [anti.headerName]: anti.requestToken }, body: JSON.stringify(body) })).status;
  }, { path, body, tenantHeader: TENANT_HOST_HEADER, requestIdHeader: REQUEST_ID_HEADER, antiforgeryPath: generatedOperationPath(authenticationAntiforgeryGet) });
}

const fixtureSource = readFileSync(resolve(process.cwd(), "../E2e/Infrastructure/Fixtures/E2eFixtureSeeder.cs"), "utf8");
const platformAdminUsername = /public const string PlatformAdminUserName = "([^"]+)";/.exec(fixtureSource)?.[1];
const knowledgeMemberUsername = /public const string KnowledgeMemberUserName = "([^"]+)";/.exec(fixtureSource)?.[1];
// Patients' profile is a public placeholder. Enter through its actual sign-in
// route to acquire an app session before checking the shared browser family.
const patientsProfileEntry = new URL(PatientRoutes.Login.Index, twoHostE2ePatientsOrigin);
patientsProfileEntry.searchParams.set(AuthenticationSearchParams.ReturnUrl, PatientRoutes.Profile);

test("expired clinic entry restarts after central password sign-in", async ({ page }) => {
  await page.setExtraHTTPHeaders({ [twoHostE2eForwardedForHeaderName]: "198.51.100.238" });
  await verifyClinicRestart(page, AuthenticationWebRoutes.SignInPassword, async href => {
    const result = await submitPasswordOnSignInHost(page, process.env[twoHostE2eOwnerUsernameEnvironmentKey]!,
      process.env[twoHostE2ePasswordEnvironmentKey]!, href);
    expect(result.status()).toBe(200);
  });
});

test("expired clinic entry restarts after central email code verification", async ({ page }) => {
  const email = /public const string ClinicOwnerEmail = "([^"]+)";/.exec(fixtureSource)?.[1];
  expect(email).toBeTruthy();
  await page.setExtraHTTPHeaders({ [twoHostE2eForwardedForHeaderName]: "198.51.100.239" });
  await verifyClinicRestart(page, AuthenticationWebRoutes.SignInEmail, href => submitEmailCodeOnSharedHost(page, email!, href));
});

async function verifyClinicRestart(page: Page, method: string, signIn: (href: string) => Promise<void>) {
  const expired = /public const string ExpiredClinicContinuation = "([^"]+)";/.exec(fixtureSource)?.[1];
  expect(expired).toBeTruthy();
  const continuation = new URL(AuthenticationWebRoutes.Continue, twoHostE2eSignInOrigin);
  continuation.searchParams.set(AuthenticationSearchParams.Request, expired!);
  const login = new URL(method, twoHostE2eSignInOrigin);
  login.searchParams.set(AuthenticationSearchParams.ReturnUrl, continuation.pathname + continuation.search);
  const requests: string[] = [];
  const begin = generatedOperationPath(authenticationContinuationBegin);
  const redeem = generatedOperationPath(authenticationTenantHandoffRedeem);
  page.on("response", response => {
    const url = new URL(response.url());
    if (url.origin === twoHostE2eClinicOrigin && response.ok() && [begin, redeem].includes(url.pathname))
      requests.push(url.pathname);
  });
  await signIn(login.href);
  await expect.poll(() => requests, { timeout: 60_000 }).toEqual([begin, redeem]);
  await expect(page).toHaveURL(url => url.origin === twoHostE2eClinicOrigin &&
    url.pathname !== AuthenticationWebRoutes.Handoff && !url.pathname.startsWith(AuthenticationWebRoutes.SignIn));
  expect((await page.request.get(twoHostE2eClinicOrigin + generatedOperationPath(authenticationSessionGet))).status()).toBe(200);
  await expect(page.locator(`#${navigationTransitionDocument.surfaceId}`)).toBeHidden();
  const proof = process.env[twoHostE2eProofScreenshotEnvironmentKey];
  if (proof && method === AuthenticationWebRoutes.SignInEmail) {
    await expect(page.getByRole("main")).toBeVisible();
    await page.screenshot({ path: proof.replace(/\.png$/i, "-email-clinic-recovery.png") });
  }
  expect(await post(page, generatedOperationPath(authenticationLogoutPost), { logoutId: null, returnUrl: null })).toBe(200);
}

test("one central browser signs in across apps and app logout revokes the whole family", async ({ browser }) => {
  test.setTimeout(360_000);
  const password = process.env[twoHostE2ePasswordEnvironmentKey];
  expect(password).toBeTruthy();
  const origins = [twoHostE2ePlatformAdminOrigin, twoHostE2ePatientsOrigin, twoHostE2eProjectManagementOrigin, twoHostE2eSignInOrigin];
  const context = await browser.newContext({ extraHTTPHeaders: { [twoHostE2eForwardedForHeaderName]: "198.51.100.202" } });
  await context.addCookies(origins.map(url => ({ name: localeCookieName, value: "en", url })));
  const page = await context.newPage();
  let passwordSubmissions = 0;
  page.on("request", request => { if (request.method() === "POST" && request.url().endsWith(generatedOperationPath(authenticationLoginPassword))) passwordSubmissions++; });
  try {
    await page.goto(twoHostE2ePlatformAdminOrigin + AdminRoutes.Audit);
    await expect(page).toHaveURL(url => url.origin === twoHostE2eSignInOrigin && url.pathname === AuthenticationWebRoutes.SignIn, { timeout: 120_000 });
    await page.getByRole("link", { name: new RegExp(getMessages("en").auth.login.passwordMethod) }).click();
    await expect(page.locator('button[type="submit"]')).toBeEnabled();
    expect(platformAdminUsername).toBeTruthy();
    await page.locator('input[name="username"]').fill(platformAdminUsername!);
    await page.locator('input[name="password"]').fill(password!);
    await page.locator('button[type="submit"]').click();
    await expect(page).toHaveURL(twoHostE2ePlatformAdminOrigin + AdminRoutes.Audit, { timeout: 120_000 });
    // No Origin, Referer or tenant header: renewal must resolve the actual Auth host.
    const authSession = await page.request.get(twoHostE2eSignInOrigin + generatedOperationPath(authenticationSessionGet));
    expect(authSession.status()).toBe(200);
    const initialRoots = await page.request.get(twoHostE2eSignInOrigin + generatedOperationPath(authenticationBrowserSessionsGet));
    expect(initialRoots.status()).toBe(200);
    const initialSessions = (await initialRoots.json() as BrowserSessionsResponse).sessions;
    expect(initialSessions.filter(session => session.isCurrent)).toHaveLength(1);
    const initialRootIds = initialSessions.map(session => session.sessionId).sort();
    for (const [origin, route] of [[twoHostE2ePatientsOrigin, PatientRoutes.Profile], [twoHostE2eProjectManagementOrigin, ProjectRoutes.Projects]]) {
      await page.goto(origin === twoHostE2ePatientsOrigin ? patientsProfileEntry.href : origin + route);
      await expect(page).toHaveURL(origin + route, { timeout: 120_000 });
      await expect.poll(async () => (await page.request.get(origin + generatedOperationPath(authenticationSessionGet))).status()).toBe(200);
    }
    expect(passwordSubmissions).toBe(1);
    // App-local credential submission remains unavailable even with a valid linked session.
    await page.goto(twoHostE2eProjectManagementOrigin + ProjectRoutes.Projects);
    await expect(page).toHaveURL(twoHostE2eProjectManagementOrigin + ProjectRoutes.Projects);
    const credentialPath = generatedOperationPath(authenticationLoginPassword);
    for (const path of [credentialPath, credentialPath.toUpperCase(), credentialPath + "/"])
      expect(await post(page, path, { userNameOrEmail: platformAdminUsername, password, returnUrl: null })).toBe(404);
    await page.goto(twoHostE2eSignInOrigin + AuthenticationWebRoutes.AccountSecurity);
    const roots = await page.request.get(twoHostE2eSignInOrigin + generatedOperationPath(authenticationBrowserSessionsGet));
    expect(roots.status()).toBe(200);
    const finalSessions = (await roots.json() as BrowserSessionsResponse).sessions;
    expect(finalSessions.filter(session => session.isCurrent)).toHaveLength(1);
    expect(finalSessions.map(session => session.sessionId).sort()).toEqual(initialRootIds);
    const proof = process.env[twoHostE2eProofScreenshotEnvironmentKey];
    if (proof) {
      await expect(page.getByRole("heading", { name: getMessages("en").auth.browserSessions.title, exact: true })).toBeVisible();
      await expect(page.locator(`#${navigationTransitionDocument.surfaceId}`)).toBeHidden();
      await page.screenshot({ path: proof.replace(/\.png$/i, "-central-browser-security.png"), fullPage: true });
    }
    await page.goto(twoHostE2eProjectManagementOrigin + ProjectRoutes.Projects);
    expect(await post(page, generatedOperationPath(authenticationLogoutPost), { logoutId: null, returnUrl: null })).toBe(200);
    for (const origin of origins) {
      expect((await page.request.get(origin + generatedOperationPath(authenticationSessionGet))).status()).toBe(401);
    }
  } finally { await context.close(); }
});


test("a Knowledge member enters Patients through the same central browser", async ({ browser }) => {
  test.skip(true, "Knowledge is obsolete and explicitly excluded by the owner.");
  test.setTimeout(360_000);
  const password = process.env[twoHostE2ePasswordEnvironmentKey];
  const username = knowledgeMemberUsername;
  expect(password).toBeTruthy();
  expect(username).toBeTruthy();
  const context = await browser.newContext({ extraHTTPHeaders: { [twoHostE2eForwardedForHeaderName]: "198.51.100.203" } });
  await context.addCookies([twoHostE2eSignInOrigin, twoHostE2ePatientsOrigin, twoHostE2eKnowledgeOrigin].map(url => ({ name: localeCookieName, value: "en", url })));
  const page = await context.newPage();
  let passwordSubmissions = 0;
  page.on("request", request => { if (request.method() === "POST" && request.url().endsWith(generatedOperationPath(authenticationLoginPassword))) passwordSubmissions++; });
  try {
    await page.goto(twoHostE2eKnowledgeOrigin + KnowledgeRoutes.KnowledgeQa);
    await expect(page).toHaveURL(url => url.origin === twoHostE2eSignInOrigin && url.pathname === AuthenticationWebRoutes.SignIn, { timeout: 120_000 });
    await page.getByRole("link", { name: new RegExp(getMessages("en").auth.login.passwordMethod) }).click();
    await expect(page.locator('button[type="submit"]')).toBeEnabled();
    await page.locator('input[name="username"]').fill(username!);
    await page.locator('input[name="password"]').fill(password!);
    await page.locator('button[type="submit"]').click();
    await expect(page).toHaveURL(twoHostE2eKnowledgeOrigin + KnowledgeRoutes.KnowledgeQa, { timeout: 120_000 });
    const knowledgeSession = await page.request.get(twoHostE2eKnowledgeOrigin + generatedOperationPath(authenticationSessionGet));
    expect(knowledgeSession.status()).toBe(200);
    await page.goto(patientsProfileEntry.href);
    await expect(page).toHaveURL(twoHostE2ePatientsOrigin + PatientRoutes.Profile, { timeout: 120_000 });
    expect((await page.request.get(twoHostE2ePatientsOrigin + generatedOperationPath(authenticationSessionGet))).status()).toBe(200);
    const roots = await page.request.get(twoHostE2eSignInOrigin + generatedOperationPath(authenticationBrowserSessionsGet));
    expect(roots.status()).toBe(200);
    expect((await roots.json()).sessions).toEqual([expect.objectContaining({ isCurrent: true })]);
    expect(passwordSubmissions).toBe(1);
  } finally {
    if ((await page.request.get(twoHostE2eKnowledgeOrigin + generatedOperationPath(authenticationSessionGet))).status() === 200) {
      await page.goto(twoHostE2eKnowledgeOrigin + KnowledgeRoutes.KnowledgeQa);
      expect(await post(page, generatedOperationPath(authenticationLogoutPost), { logoutId: null, returnUrl: null })).toBe(200);
    }
    await context.close();
  }
});
