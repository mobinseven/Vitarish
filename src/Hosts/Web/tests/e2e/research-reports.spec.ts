import { expect, test } from "@playwright/test";
import { Routes } from "../../apps/private-practice-owner/src/app/routes";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { clinicGetResearchCitation, clinicListResearchReports } from "../../shared/clinic/src/api/generated/clinic/clinic";
import type { ClinicResearchReportOptionResponse } from "../../shared/clinic/src/api/generated/clinic/model";
import { twoHostE2eProofScreenshotEnvironmentKey, twoHostE2eTenantBClinicOrigin, twoHostE2eTenantBOwnerUsername } from "../../scripts/two-host-e2e-artifacts.mjs";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { generatedOperationPath } from "./generatedOperationPath";
import { defaultClinicOrigin, signInToClinic } from "./signInHost";

const research = clinicMessageCatalogs.en.clinic.research;
// The E2E host seeds this owner and tenant in E2eResearchReports.
const owner = "e2e-research-owner";
const origin = new URL(defaultClinicOrigin);
origin.hostname = "research-proof.localhost";

test("research assistant opens a current citation for each seeded report", async ({ page, browser }) => {
  const password = process.env.VITARISH_E2E_PASSWORD;
  expect(password).toBeTruthy();
  await page.context().addCookies([{ name: localeCookieName, value: "en", url: origin.origin }]);
  await signInToClinic(page, owner, password!, origin.origin);
  const catalogPath = generatedOperationPath(clinicListResearchReports);
  const catalog = page.waitForResponse(response => new URL(response.url()).pathname === catalogPath && response.ok());
  await page.goto(new URL(Routes.Clinic.Assistant, origin).href);
  const reports = await (await catalog).json() as ClinicResearchReportOptionResponse[];
  expect(reports.map(report => report.title).sort()).toEqual(["Antibiotic response", "Follow-up appointment attendance"]);
  await page.getByRole("button", { name: research.title }).click();

  const citationPathPrefix = generatedOperationPath(clinicGetResearchCitation).split("${")[0];
  const citationPaths: string[] = [];
  for (const report of reports) {
    const message = {
      calls: [{
        tool: "read_research_report",
        arguments: { definitionId: report.definitionId, periodStart: report.periodStart, periodEndExclusive: report.periodEndExclusive },
      }],
      result: { messages: [{ kind: "assistantMessage", content: "The reviewed report is available." }] },
    };
    const composer = page.getByRole("textbox", { name: research.composer });
    await composer.fill("e2e-script:" + JSON.stringify(message));
    await page.getByRole("button", { name: clinicMessageCatalogs.en.clinic.clinicAssistant.composer.send }).click();
    const citationResponse = page.waitForResponse(response =>
      new URL(response.url()).pathname.startsWith(citationPathPrefix) && response.ok());
    await page.getByRole("button", { name: research.openCitation }).click();
    citationPaths.push(new URL((await citationResponse).url()).pathname);
    const citation = page.getByRole("region", { name: research.openCitation });
    await expect(citation.getByRole("heading", { name: report.title })).toBeVisible();
    await expect(citation).toContainText(report.title === "Antibiotic response" ? "84.4%" : "66%");
  }

  const proof = process.env[twoHostE2eProofScreenshotEnvironmentKey];
  if (proof) await page.screenshot({ path: proof });

  const unavailable = "The reviewed report is unavailable.";
  const withheld = {
    calls: [{
      tool: "read_research_report",
      // E2eResearchReports registers this otherwise identical attendance definition with a stricter threshold.
      arguments: { definitionId: "7d274c1f-4769-432b-b17e-44e867e48301", periodStart: reports[0].periodStart, periodEndExclusive: reports[0].periodEndExclusive },
      expectedResearchStatus: "Withheld",
    }],
    result: { messages: [{ kind: "assistantMessage", content: unavailable }] },
  };
  await page.getByRole("textbox", { name: research.composer }).fill("e2e-script:" + JSON.stringify(withheld));
  await page.getByRole("button", { name: clinicMessageCatalogs.en.clinic.clinicAssistant.composer.send }).click();
  await expect(page.getByRole("status").filter({ hasText: unavailable })).toBeVisible();
  await expect(page.getByRole("button", { name: research.openCitation })).toHaveCount(0);

  const otherPractice = await browser.newContext();
  try {
    const otherPage = await otherPractice.newPage();
    await signInToClinic(otherPage, twoHostE2eTenantBOwnerUsername, password!, twoHostE2eTenantBClinicOrigin);
    for (const path of citationPaths) {
      const status = await otherPage.evaluate(async citationPath => {
        const response = await fetch(citationPath, {
          credentials: "include",
          headers: { "X-Vitarish-Tenant-Host": location.host },
        });
        return response.status;
      }, path);
      expect(status).toBe(404);
    }
  } finally {
    await otherPractice.close();
  }
});
