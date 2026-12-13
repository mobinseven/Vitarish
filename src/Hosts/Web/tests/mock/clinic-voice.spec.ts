import { ClinicAssistantMessageResponseKind } from "../../shared/clinic/src/api/generated/clinic/model/clinicAssistantMessageResponseKind";
import { VoiceProtocol as wire } from "../../shared/intelligence/src/api/voiceProtocol";
import { expect, test } from "@playwright/test";
import { Routes } from "../../apps/private-practice-owner/src/app/routes";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { mockFixtureIds } from "../../shared/mock-runtime/src/mockStore";
import { voicePilotEnvironmentKey } from "../../scripts/spec-capture-options.mjs";
import { describeSurgeryFlow } from "./surgerySteps";

describeSurgeryFlow("clinic-voice", [async ({ page, locale, capture }) => {
  test.skip(process.env[voicePilotEnvironmentKey] !== "true", "The voice pilot is disabled.");
  const labels = clinicMessageCatalogs[locale].clinic.voice;
  await page.addInitScript(() => {
    Object.defineProperty(navigator.mediaDevices, "getUserMedia", { value: async () => {
      const context = new AudioContext();
      return context.createMediaStreamDestination().stream;
    } });
  });
  let sendReply: () => void = () => { throw new Error("Missing voice socket"); };
  const question = locale === "fa" ? "چه روزی وقت خالی داریم؟" : "Which day is free?";
  const answer = locale === "fa" ? "دوشنبه وقت خالی داریم." : "Monday is free.";
  const starts: Array<string | undefined> = [];
  let audioFrames = 0;
  await page.routeWebSocket(`**${wire.RouteSuffix}`, socket => {
    sendReply = () => socket.send(JSON.stringify({
      type: wire.Result, message: question, blocks: [],
      display: { agentRunId: crypto.randomUUID(), conversationId: crypto.randomUUID(), actions: [],
        messages: [{ kind: ClinicAssistantMessageResponseKind.AssistantMessage, content: answer }] },
    }));
    socket.onMessage(message => {
      if (typeof message !== "string") {
        audioFrames++;
        return;
      }
      if (JSON.parse(message).type === wire.Start) {
        starts.push(JSON.parse(message).patient);
        socket.send(JSON.stringify({ type: wire.Ready }));
      }
      if (typeof message === "string" && JSON.parse(message).type === wire.Mute)
        socket.send(JSON.stringify({ type: wire.Listening }));
    });
  });
  await page.goto(Routes.Clinic.Assistant);
  await page.addStyleTag({ content: "nextjs-portal { display: none !important; }" });
  const control = (name: string) => page.getByRole("button", { name, exact: true });
  const launch = (name: string) => control(name).or(page.getByRole("row", { name, exact: true })).filter({ visible: true }).first();
  const launcher = launch(labels.expand);
  await launcher.waitFor({ timeout: 60000 });
  await expect(page.getByRole("dialog")).toBeHidden();
  await capture("launcher");
  await launcher.press("Enter");
  const sheet = page.getByRole("dialog", { name: labels.idle });
  await expect(sheet).toBeVisible();
  expect(starts).toEqual([]);
  await expect(page.getByText(labels.disclosure)).toBeVisible();
  await capture("disclosure");
  await control(labels.start).click();
  await expect(page.getByText(labels.listening, { exact: true })).toBeVisible();
  await capture("listening");
  await expect.poll(() => audioFrames).toBeGreaterThan(0);
  await control(labels.minimize).click();
  await expect(sheet).toBeHidden();
  await expect(launcher).toBeFocused();
  await capture("minimized");
  sendReply();
  await expect(page.getByText(answer, { exact: true })).toBeVisible();
  await expect(sheet).toBeHidden();
  await control(labels.mute).click();
  await expect(page.getByText(labels.muted, { exact: true })).toBeVisible();
  await control(labels.unmute).click();
  await launcher.click();
  await expect(sheet).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(sheet).toBeHidden();
  expect(starts).toEqual([undefined]);
  // App Router reflects native history updates in usePathname without reloading the document.
  const navigate = (path: string) => page.evaluate(url => history.pushState(null, "", url), path);
  await navigate(Routes.Clinic.Patients.Index);
  await expect(page.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(starts).toEqual([undefined]);
  await page.evaluate(() => {
    class LocalSpeech {
      processLocally = false;
      static async available(options: { processLocally: boolean }) {
        return options.processLocally ? "available" : "unavailable";
      }
      start() {
        if (!this.processLocally) throw new Error("Network recognition is forbidden");
        Object.assign(window, { localSpeech: this });
      }
      abort() { Object.assign(window, { localSpeech: null }); }
    }
    Object.assign(window, { SpeechRecognition: LocalSpeech });
  });
  await navigate(Routes.Clinic.Patients.Detail(mockFixtureIds.patient));
  await expect(page.getByText(labels.switchContext)).toBeVisible();
  expect(starts).toEqual([undefined]);
  await expect(page.getByText(labels.switchPrompt.replace("{phrase}", labels.switchPhrase))).toBeVisible();
  await capture("patient-switch");
  await page.evaluate(phrase => {
    const local = (window as Window & { localSpeech?: { onresult: (event: unknown) => void } }).localSpeech;
    if (!local) throw new Error("Local microphone did not start");
    local.onresult({ results: [{ isFinal: true, 0: { transcript: phrase } }] });
  }, labels.switchPhrase);
  await expect(page.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(starts).toEqual([undefined, mockFixtureIds.patient]);
  await control(labels.mute).click();
  await expect(page.getByText(labels.muted, { exact: true })).toBeVisible();
  await control(labels.stop).click();
  await expect(sheet).toBeHidden();
  await launch(labels.start).click();
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(starts).toEqual([undefined, mockFixtureIds.patient, mockFixtureIds.patient]);
  await control(labels.stop).click();
  await expect(sheet).toBeHidden();
  // Without a local recognizer, a patient change still requires explicit confirmation.
  await page.evaluate(() => {
    Object.assign(window, { SpeechRecognition: undefined, webkitSpeechRecognition: undefined });
  });
  await launch(labels.start).click();
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  await navigate(Routes.Clinic.Patients.Index);
  await expect(page.getByText(labels.switchContext)).toBeVisible();
  await control(labels.start).click();
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  await navigate(Routes.Clinic.Patients.Detail(mockFixtureIds.patient));
  await expect(page.getByText(labels.switchContext)).toBeVisible();
  await expect(control(labels.start)).toBeEnabled();
  expect(starts).toHaveLength(5);
  await control(labels.start).click();
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(starts).toHaveLength(6);
  await control(labels.stop).click();
}]);
