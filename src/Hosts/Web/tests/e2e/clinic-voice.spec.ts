import { expect, test } from "@playwright/test";
import { Routes } from "../../apps/private-practice-owner/src/app/routes";
import { twoHostE2eLocaleEnvironmentKey, twoHostE2eOwnerUsernameEnvironmentKey, twoHostE2ePasswordEnvironmentKey } from "../../scripts/two-host-e2e-artifacts.mjs";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { intelligenceRunAgentConversation } from "../../shared/intelligence/src/api/generated/intelligence/intelligence";
import { VoiceProtocol } from "../../shared/intelligence/src/api/voiceProtocol";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { defaultClinicOrigin, forwardedForHeaderName, signInToClinic } from "./signInHost";
import { generatedOperationPath } from "./generatedOperationPath";

const voiceOwnerIp = "198.51.100.217";
const voicePath = generatedOperationPath(intelligenceRunAgentConversation) + VoiceProtocol.RouteSuffix;
const locale = process.env[twoHostE2eLocaleEnvironmentKey] === "fa" ? "fa" : "en";

test("the disabled voice pilot denies even an authenticated clinic owner before audio capture", async ({ page }) => {
  const owner = process.env[twoHostE2eOwnerUsernameEnvironmentKey];
  const password = process.env[twoHostE2ePasswordEnvironmentKey];
  expect(owner).toBeTruthy();
  expect(password).toBeTruthy();
  await page.setExtraHTTPHeaders({ [forwardedForHeaderName]: voiceOwnerIp });
  await signInToClinic(page, owner!, password!);
  await page.context().addCookies([{ name: localeCookieName, value: locale, url: defaultClinicOrigin }]);
  await page.goto(Routes.Clinic.Assistant);
  const clinic = clinicMessageCatalogs[locale].clinic;
  await expect(page.getByRole("heading", { name: clinic.assistantWorkspace.suggestions.title })).toBeVisible();
  await expect(page.getByRole("button", { name: clinic.voice.expand })).toHaveCount(0);
  const status = await page.evaluate(async path => (await fetch(path, { credentials: "include" })).status, voicePath);
  expect(status).toBe(403);
  const opened = await page.evaluate(({ path, protocol }) => new Promise<boolean>(resolve => {
    const socket = new WebSocket(new URL(path, location.href), protocol);
    socket.onopen = () => { socket.close(); resolve(true); };
    socket.onerror = () => resolve(false);
  }), { path: voicePath, protocol: VoiceProtocol.Version });
  expect(opened).toBe(false);
});
