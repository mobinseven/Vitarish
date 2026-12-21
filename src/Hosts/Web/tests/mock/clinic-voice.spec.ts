import { ClinicAssistantMessageResponseKind } from "../../shared/clinic/src/api/generated/clinic/model/clinicAssistantMessageResponseKind";
import { VoiceProtocol as wire } from "../../shared/intelligence/src/api/voiceProtocol";
import { GuidedSurfaceBlockKindResponse } from "../../shared/intelligence/src/api/generated/intelligence/model/guidedSurfaceBlockKindResponse";
import { expect, test } from "@playwright/test";
import { Routes } from "../../apps/private-practice-owner/src/app/routes";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { formatDateTime } from "../../shared/clinic/src/localization";
import { intelligenceMessageCatalogs } from "../../shared/intelligence/src/localization/catalogs";
import catalog from "../../shared/intelligence/src/surfaces/assistant-catalog.json";
import { mockFixtureIds } from "../../shared/mock-runtime/src/mockStore";
import { voicePilotEnvironmentKey } from "../../scripts/spec-capture-options.mjs";
import { describeSurgeryFlow } from "./surgerySteps";

describeSurgeryFlow("clinic-voice", [async ({ page, locale, capture }) => {
  test.skip(process.env[voicePilotEnvironmentKey] !== "true", "The voice pilot is disabled.");
  const labels = clinicMessageCatalogs[locale].clinic.voice;
  await page.context().grantPermissions(["microphone"]);
  const microphones = [
    { deviceId: "sample-microphone", label: "Sample microphone" },
    { deviceId: "alternate-microphone", label: "Alternate microphone" },
  ];
  await page.addInitScript(({ devices, lang }) => {
    Object.defineProperties(navigator.mediaDevices, {
      enumerateDevices: { value: async () => devices.map(device => ({ ...device, kind: "audioinput", groupId: "" })) },
      getUserMedia: { value: async (constraints: MediaStreamConstraints) => {
        const requested = typeof constraints.audio === "object" ? constraints.audio.deviceId : undefined;
        const deviceId = (typeof requested === "object" && !Array.isArray(requested) ? requested.exact : undefined) ?? devices[0].deviceId;
        const context = new AudioContext();
        const stream = context.createMediaStreamDestination().stream;
        Object.defineProperty(stream.getAudioTracks()[0], "getSettings", { value: () => ({ deviceId }) });
        return stream;
      } },
    });
    const NativeUtterance = window.SpeechSynthesisUtterance;
    window.SpeechSynthesisUtterance = class extends NativeUtterance {
      constructor(text?: string) {
        super(text);
        Object.defineProperty(this, "voice", { writable: true });
      }
    };
    Object.defineProperties(window.speechSynthesis, {
      getVoices: { value: () => [{ localService: true, lang }] },
      speak: { value: () => undefined },
      cancel: { value: () => undefined },
    });
  }, { devices: microphones, lang: locale });
  let send: (frame: Record<string, unknown>) => void = () => { throw new Error("Missing voice socket"); };
  let disconnect: (code?: number) => void = () => { throw new Error("Missing voice socket"); };
  const question = locale === "fa" ? "چه روزی وقت خالی داریم؟" : "Which day is free?";
  const answer = locale === "fa" ? "دوشنبه وقت خالی داریم." : "Monday is free.";
  const followup = locale === "fa" ? "ساعت چند؟" : "What time?";
  const partial = locale === "fa" ? "ساعت ۱۰:۳۰…" : "At 10:30…";
  const rewritten = "Rewritten request omitted from the transcript";
  const toolResult = "Tool result omitted from the transcript";
  const starts: Array<string | undefined> = [];
  const resumes: Array<string | undefined> = [];
  const thread = crypto.randomUUID();
  let audioFrames = 0;
  await page.routeWebSocket(`**${wire.RouteSuffix}`, socket => {
    send = frame => socket.send(JSON.stringify(frame));
    disconnect = code => socket.close({ code });
    socket.onMessage(message => {
      if (typeof message !== "string") {
        audioFrames++;
        return;
      }
      if (JSON.parse(message).type === wire.Start) {
        starts.push(JSON.parse(message).patient);
        resumes.push(JSON.parse(message).conversation);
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
  const sendSpeech = (type: typeof wire.Transcript | typeof wire.Caption, text: string) => send({ type, text });
  sendSpeech(wire.Transcript, question);
  send({ type: wire.Result, message: rewritten, blocks: [], display: {
    agentRunId: crypto.randomUUID(), conversationId: crypto.randomUUID(), actions: [],
    messages: [{ kind: ClinicAssistantMessageResponseKind.AssistantMessage, content: toolResult }],
  } });
  send({ type: wire.Turn, conversationId: thread, actions: [], requiresChat: false });
  sendSpeech(wire.Caption, answer.slice(0, 8));
  sendSpeech(wire.Caption, answer.slice(8));
  send({ type: wire.Listening });
  await expect(sheet).toBeHidden();
  await control(labels.mute).click();
  await expect(page.getByText(labels.muted, { exact: true })).toBeVisible();
  await control(labels.unmute).click();
  await launcher.click();
  const transcript = sheet.getByRole("region", { name: labels.transcript });
  const userRows = transcript.getByRole("group", { name: labels.userSpeaker });
  const assistantRows = transcript.getByRole("group", { name: labels.assistantSpeaker });
  await expect(userRows).toHaveText([labels.userSpeaker + question]);
  await expect(assistantRows).toHaveText([labels.assistantSpeaker + answer]);
  await expect(page.getByText(rewritten, { exact: true })).toHaveCount(0);
  await expect(page.getByText(toolResult, { exact: true })).toHaveCount(0);
  await capture("transcript");
  expect(resumes).toEqual([undefined]);
  sendSpeech(wire.Transcript, followup);
  sendSpeech(wire.Caption, partial);
  send({ type: wire.Interrupted });
  await expect(userRows).toHaveText([labels.userSpeaker + question, labels.userSpeaker + followup]);
  await expect(assistantRows).toHaveText([
    labels.assistantSpeaker + answer, labels.assistantSpeaker + partial + labels.interrupted,
  ]);
  for (let index = 0; index < 18; index++) {
    sendSpeech(wire.Transcript, followup);
    sendSpeech(wire.Caption, [answer, answer, answer].join(" "));
    send({ type: wire.Listening });
  }
  await expect.poll(() => transcript.evaluate(element => element.scrollHeight - element.scrollTop - element.clientHeight)).toBeLessThan(5);
  await transcript.focus();
  await page.keyboard.press("Home");
  await expect.poll(() => transcript.evaluate(element => element.scrollTop)).toBe(0);
  sendSpeech(wire.Transcript, followup);
  sendSpeech(wire.Caption, partial);
  await expect(assistantRows.last()).toContainText(partial);
  await expect.poll(() => transcript.evaluate(element => element.scrollTop)).toBe(0);
  await expect(control(labels.stop)).toBeInViewport();
  await capture("reading-history");
  await control(clinicMessageCatalogs[locale].clinic.assistantWorkspace.latest).click();
  await expect(assistantRows.last()).toBeInViewport();

  const phrase = locale === "fa" ? "تأیید درخواست ۱۲۳۴" : "Confirm request 1234";
  const scheduledAt = "2026-12-21T06:30:00Z";
  const timeZone = "Asia/Tehran";
  const review = {
    actionType: "create_surgery",
    patient: { displayName: locale === "fa" ? "بیمار نمونه" : "Sample patient" },
    timeZone,
    surgery: {
      name: locale === "fa" ? "جراحی نمونه" : "Sample surgery",
      typeName: null, status: "planned", scheduledAt, durationMinutes: null, location: null,
      team: [], tools: [], reminders: [],
    },
  };
  send({
    type: wire.Challenge, fa: locale === "fa", phrase, summary: review.surgery.name,
    review: JSON.stringify(review),
  });
  await expect(sheet.getByText(phrase, { exact: true })).toBeVisible();
  await expect(assistantRows.last()).toContainText(formatDateTime(scheduledAt, locale, { timeZone }));
  await expect(assistantRows.last()).not.toContainText(phrase);
  await capture("readback");
  send({ type: wire.Interrupted });
  await expect(sheet.getByText(phrase, { exact: true })).toHaveCount(0);

  const candidateName = "Synthetic candidate";
  const actionSummary = "Synthetic action";
  const surfaceTitle = "Synthetic surface";
  send({ type: wire.Turn, conversationId: thread, actions: [], requiresChat: true });
  send({ type: wire.Result, message: rewritten, display: {
    agentRunId: crypto.randomUUID(), conversationId: crypto.randomUUID(), messages: [],
    actions: [{ id: crypto.randomUUID(), summary: actionSummary }],
    candidates: [{ candidateToken: "synthetic-token", displayName: candidateName }],
  }, blocks: [{
    kind: GuidedSurfaceBlockKindResponse.Surface,
    surface: {
      surfaceId: "mock-voice-surface", protocol: "a2ui", protocolVersion: "1.0", catalogId: catalog.catalogId,
      components: [{ id: "root", component: "Heading", text: surfaceTitle }], dataModel: {},
    },
  }] });
  await expect(sheet.getByText(labels.screenReview, { exact: true })).toBeVisible();
  await expect(sheet.getByText(candidateName, { exact: true })).toHaveCount(0);
  await expect(sheet.getByText(actionSummary, { exact: true })).toHaveCount(0);
  await expect(sheet.getByText(surfaceTitle, { exact: true })).toHaveCount(0);
  await expect(sheet.getByRole("textbox")).toHaveCount(0);
  send({ type: wire.Selection, position: 1 });
  await expect(sheet.getByText(labels.muted, { exact: true })).toBeVisible();
  await expect(page).toHaveURL(Routes.Clinic.Assistant);
  await control(labels.unmute).click();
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
  expect(resumes.slice(1)).toEqual(Array(5).fill(undefined));
  const patientThread = crypto.randomUUID();
  sendSpeech(wire.Transcript, followup);
  send({ type: wire.Turn, conversationId: patientThread, actions: [], requiresChat: false });
  await expect(userRows).toHaveText([labels.userSpeaker + followup]);
  disconnect();
  await expect(sheet.getByText(labels.failed, { exact: true })).toBeVisible();
  await control(labels.reconnect).click();
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(starts).toHaveLength(7);
  expect(resumes.at(-1)).toBe(patientThread);
  await expect(userRows).toHaveText([labels.userSpeaker + followup]);
  await control(labels.microphone).click();
  await page.getByRole("option", { name: microphones[1].label }).click({ timeout: 10_000 });
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(starts).toHaveLength(8);
  expect(resumes.at(-1)).toBe(patientThread);
  await expect(userRows).toHaveText([labels.userSpeaker + followup]);
  disconnect(1008);
  await expect(sheet.getByText(labels.failed, { exact: true })).toBeVisible();
  await expect(transcript).toHaveCount(0);
  await control(labels.start).click();
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(resumes.at(-1)).toBeUndefined();
  send({ type: wire.Turn, conversationId: patientThread, actions: [], requiresChat: false });
  sendSpeech(wire.Transcript, question);
  await expect(userRows).toHaveText([labels.userSpeaker + question]);
  await control(labels.stop).click();
  await expect(sheet).toBeHidden();
  await launch(labels.start).click();
  await expect(sheet.getByText(labels.listening, { exact: true })).toBeVisible();
  expect(resumes.at(-1)).toBeUndefined();
  await expect(transcript).toHaveCount(0);
  await control(labels.stop).click();

  await navigate(Routes.Clinic.Assistant);
  const chat = clinicMessageCatalogs[locale].clinic.assistantWorkspace;
  await page.getByRole("button", { name: new RegExp(chat.suggestions.items.addShift.title) }).click();
  const confirmAll = intelligenceMessageCatalogs[locale].intelligence.guidedSurface.actionGroup.confirmAll;
  await expect(page.getByRole("button", { name: confirmAll })).toBeVisible();
}]);
