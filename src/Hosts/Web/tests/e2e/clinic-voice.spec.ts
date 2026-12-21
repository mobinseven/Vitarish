import { expect, test, type Page, type WebSocket as BrowserSocket } from "@playwright/test";
import { randomUUID } from "node:crypto";
import { parseZonedDateTime, today } from "@internationalized/date";
import { Routes } from "../../apps/private-practice-owner/src/app/routes";
import {
  twoHostE2eAgentSharedSecretEnvironmentKey,
  twoHostE2eLocaleEnvironmentKey,
  twoHostE2eOwnerUsernameEnvironmentKey,
  twoHostE2ePasswordEnvironmentKey,
  twoHostE2eProofScreenshotEnvironmentKey,
  twoHostE2eVoicePortEnvironmentKey,
} from "../../scripts/two-host-e2e-artifacts.mjs";
import { voicePilotEnvironmentKey } from "../../scripts/spec-capture-options.mjs";
import {
  appointmentsCreateService, appointmentsCreateServiceProvider, appointmentsCreateServiceType,
  appointmentsCreateShift, appointmentsListReservations,
} from "../../shared/clinic/src/api/generated/appointments/appointments";
import {
  clinicCountPatients, clinicCreateSurgeryCatalog, clinicFindOrCreatePatient, clinicListPatients, getClinicListPatientSurgeriesQueryKey,
} from "../../shared/clinic/src/api/generated/clinic/clinic";
import type { ClinicAssistantCandidateResponse } from "../../shared/clinic/src/api/generated/clinic/model/clinicAssistantCandidateResponse";
import { ClinicAssistantMessageResponseKind } from "../../shared/clinic/src/api/generated/clinic/model/clinicAssistantMessageResponseKind";
import type { SurgeryCatalogDto } from "../../shared/clinic/src/api/generated/clinic/model/surgeryCatalogDto";
import type { SurgeryResponse } from "../../shared/clinic/src/api/generated/clinic/model/surgeryResponse";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { formatDate, formatDateTime, formatTimeOfDay } from "../../shared/clinic/src/localization";
import { intelligenceRunAgentConversation } from "../../shared/intelligence/src/api/generated/intelligence/intelligence";
import { VoiceProtocol } from "../../shared/intelligence/src/api/voiceProtocol";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { defaultClinicOrigin, forwardedForHeaderName, signInToClinic } from "./signInHost";
import { generatedOperationPath } from "./generatedOperationPath";
import { callApi, sourceEnumOrdinal, sourceStringConstant } from "./clinicProofApi";
import { installVoiceDevices, startVoiceProvider } from "./voiceProvider";

const voiceOwnerIp = "198.51.100.217";
const assistantMessageKind = ClinicAssistantMessageResponseKind.AssistantMessage.replace(/^./u, first => first.toLowerCase());
const approvalPhrasePattern = /^تأیید درخواست [0-9]{4}$/u;
const voicePath = generatedOperationPath(intelligenceRunAgentConversation) + VoiceProtocol.RouteSuffix;
const locale = process.env[twoHostE2eLocaleEnvironmentKey] === "fa" ? "fa" : "en";
const voiceEnabled = process.env[voicePilotEnvironmentKey] === "true";

test("the disabled voice pilot denies even an authenticated clinic owner before audio capture", async ({ page }) => {
  test.skip(voiceEnabled, "Run this case with the default voice settings.");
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

const appointmentPayload = "src/Apps/Clinic/Application/Assistant/Operations/AppointmentAdministrationPayload.cs";
const appointmentTool = sourceStringConstant(appointmentPayload, "AppointmentAdministrationToolName");
const searchPatients = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/Presentation/ClinicAssistantPresentations.cs", "SearchPatients",
);
const candidateTokenField = "candidateToken" satisfies keyof ClinicAssistantCandidateResponse;
const prepareSurgery = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/Capabilities/ClinicAssistantActionToolNames.cs", "PrepareOperationsSurgery",
);
const createReservation = sourceStringConstant(appointmentPayload, "CreateReservationOperation");
const scriptPrefix = sourceStringConstant("src/Hosts/E2e/Infrastructure/Events/E2eScriptedAgentRunner.cs", "ScriptPrefix");
const activeShift = sourceEnumOrdinal("src/Modules/Appointments/Contracts/Enums/ShiftStatus.cs", "ShiftStatus", "Active");
const publicShift = sourceEnumOrdinal("src/Modules/Appointments/Contracts/Enums/ShiftVisibility.cs", "ShiftVisibility", "Public");
const bookingStartTime = "10:00:00";
const practiceTimeZone = sourceStringConstant("src/Modules/Parties/Domain/Profiles/TenantBusinessProfile.cs", "DefaultTimeZoneId");

async function post<T>(page: Page, operation: (request: T) => unknown, body: T, expectedStatus = 200): Promise<unknown> {
  const reply = await callApi(page, "POST", generatedOperationPath(operation), body);
  expect(reply.status).toBe(expectedStatus);
  return reply.body;
}

test.use({ trace: "off", screenshot: "off", video: "off" });

test.describe("enabled clinic voice", () => {
  test.skip(!voiceEnabled, "Run this case in a separate two-host invocation with the isolated pilot enabled.");
  test.use({ locale: "fa-IR", timezoneId: practiceTimeZone });

  test("Chat and Voice reject each other's handles and Voice resumes after a dropped transport", async ({ page, context }, testInfo) => {
    const sharedSecret = process.env[twoHostE2eAgentSharedSecretEnvironmentKey];
    const port = Number(process.env[twoHostE2eVoicePortEnvironmentKey]);
    const password = process.env[twoHostE2ePasswordEnvironmentKey];
    const owner = process.env[twoHostE2eOwnerUsernameEnvironmentKey];
    if (!owner || !password || !sharedSecret || !Number.isInteger(port)) throw new Error("Run through the two-host runner.");

    await installVoiceDevices(page);
    await page.setExtraHTTPHeaders({ [forwardedForHeaderName]: "198.51.100.218" });
    await signInToClinic(page, owner, password);
    await context.addCookies([{ name: localeCookieName, value: "fa", url: defaultClinicOrigin }]);
    await page.goto(Routes.Clinic.Assistant);
    const subjectSource = "src/Apps/Clinic/Application/Assistant/AssistantSubjects.cs";
    const subjectKind = sourceStringConstant(subjectSource, "PracticeKind");
    const agentKey = sourceStringConstant(subjectSource, "OperationsAgentKey");
    const script = (content: string) => scriptPrefix + JSON.stringify({
      result: { messages: [{ kind: assistantMessageKind, content }], actions: [] },
    });
    const chatRequest = { agentKey, subjectKind, subjectId: subjectKind, message: script("پاسخ آزمایشی گفتگو") };
    const chat = await post(page, intelligenceRunAgentConversation, chatRequest) as { conversationId: string };

    const denied = await page.evaluate(({ path, protocol, start, conversation }) => new Promise<number>(resolve => {
      const socket = new WebSocket(new URL(path, location.href), protocol);
      socket.onopen = () => socket.send(JSON.stringify({ type: start, conversation }));
      socket.onclose = event => resolve(event.code);
    }), { path: voicePath, protocol: VoiceProtocol.BrowserVersion, start: VoiceProtocol.Start, conversation: chat.conversationId });
    expect(denied).toBe(1008);

    const messages = clinicMessageCatalogs.fa.clinic.voice;
    const runtime = await startVoiceProvider(port, sharedSecret);
    try {
      const launcher = page.getByRole("button", { name: messages.expand, exact: true })
        .or(page.getByRole("row", { name: messages.expand, exact: true })).filter({ visible: true }).first();
      await launcher.press("Enter");
      const sheet = page.getByRole("dialog", { name: messages.idle });
      const openSocket = async (label: string) => {
        const opening = page.waitForEvent("websocket", socket => new URL(socket.url()).pathname === voicePath);
        await sheet.getByRole("button", { name: label, exact: true }).click();
        await expect(sheet.getByText(messages.listening, { exact: true })).toBeVisible();
        return await opening;
      };
      const turn = async (socket: BrowserSocket, spoken: string, answer: string) => {
        const received = socket.waitForEvent("framereceived", {
          predicate: ({ payload }) => typeof payload === "string" && JSON.parse(payload).type === VoiceProtocol.Turn,
        });
        await runtime.speak(page, spoken, script(answer));
        const frame = JSON.parse(String((await received).payload));
        expect(Object.keys(frame).sort()).toEqual(["actions", "conversationId", "requiresChat", "type"]);
        return frame.conversationId as string;
      };

      const socket = await openSocket(messages.start);
      const question = "چه روزی وقت خالی داریم؟";
      const voiceId = await turn(socket, question, "دوشنبه وقت خالی داریم.");
      expect(Boolean(voiceId && voiceId !== chat.conversationId)).toBe(true);
      const transcript = sheet.getByRole("region", { name: messages.transcript });
      await expect(transcript.getByText(question, { exact: true })).toBeVisible();
      await sheet.getByRole("button", { name: messages.minimize, exact: true }).click();
      await expect(sheet).toBeHidden();
      await launcher.press("Enter");
      await expect(transcript.getByText(question, { exact: true })).toBeVisible();

      runtime.dropRelay();
      await expect(sheet.getByText(messages.failed, { exact: true })).toBeVisible();
      const reconnected = await openSocket(messages.reconnect);
      const followup = "ساعت چند؟";
      const resumed = await turn(reconnected, followup, "دوشنبه ساعت ده.");
      expect(resumed === voiceId).toBe(true);
      await expect(transcript.getByText(question, { exact: true })).toBeVisible();
      await expect(transcript.getByText(followup, { exact: true })).toBeVisible();

      await page.screenshot({ path: testInfo.outputPath("voice-reconnected.png") });

      await post(page, intelligenceRunAgentConversation, { ...chatRequest, conversationId: voiceId }, 404);
      const continued = await post(page, intelligenceRunAgentConversation,
        { ...chatRequest, conversationId: chat.conversationId }) as { conversationId: string };
      expect(continued.conversationId === chat.conversationId).toBe(true);
      await sheet.getByRole("button", { name: messages.stop, exact: true }).click();
      await expect(sheet).toBeHidden();
      const start = page.getByRole("button", { name: messages.start, exact: true })
        .or(page.getByRole("row", { name: messages.start, exact: true })).filter({ visible: true }).first();
      const freshSocket = page.waitForEvent("websocket", browserSocket => new URL(browserSocket.url()).pathname === voicePath);
      await start.press("Enter");
      await expect(sheet.getByText(messages.listening, { exact: true })).toBeVisible();
      await expect(transcript).toHaveCount(0);
      const fresh = await turn(await freshSocket, followup, "سؤال تازه");
      expect(Boolean(fresh && fresh !== voiceId && fresh !== chat.conversationId)).toBe(true);
    } finally {
      await context.close();
      await runtime.close();
    }
  });

  test("Persian microphone input books once and updates the already-open calendar", async ({ page, context }) => {
    const sharedSecret = process.env[twoHostE2eAgentSharedSecretEnvironmentKey];
    const port = Number(process.env[twoHostE2eVoicePortEnvironmentKey]);
    const password = process.env[twoHostE2ePasswordEnvironmentKey];
    const owner = process.env[twoHostE2eOwnerUsernameEnvironmentKey];
    if (!owner || !password || !sharedSecret || !Number.isInteger(port)) throw new Error("Run through the two-host runner.");

    await installVoiceDevices(page);
    await page.setExtraHTTPHeaders({ [forwardedForHeaderName]: voiceOwnerIp });
    const clinicOrigin = new URL(defaultClinicOrigin);
    await signInToClinic(page, owner, password, clinicOrigin.origin);
    await context.addCookies([{ name: localeCookieName, value: "fa", url: clinicOrigin.origin }]);
    await page.goto(new URL(Routes.Clinic.Assistant, clinicOrigin).href);

    const bookingDate = today(practiceTimeZone).add({ days: 1 }).toString();
    const serviceTypeId = randomUUID();
    const serviceId = randomUUID();
    const providerId = randomUUID();
    const shiftId = randomUUID();
    const patientName = "بیمار نمونه";
    const serviceName = "ویزیت آزمایشی";
    const providerName = "پزشک نمونه";

    // The enabled runner uses its own disposable store. The fixture never creates a reservation.
    const patient = await post(page, clinicFindOrCreatePatient, {
      firstName: "بیمار", lastName: "نمونه", identificationCode: `E2E-VOICE-${randomUUID()}`, phone: null, email: null, tags: [],
    }) as { id: string };
    expect(Boolean(patient.id)).toBe(true);
    await post(page, appointmentsCreateServiceType, { serviceType: { id: serviceTypeId, name: "نوع ویزیت آزمایشی" } });
    await post(page, appointmentsCreateService, { service: { id: serviceId, name: serviceName, serviceTypeId } });
    await post(page, appointmentsCreateServiceProvider, {
      serviceProvider: { id: providerId, name: providerName, linkedUserIds: [] },
    });
    const shift = await post(page, appointmentsCreateShift, { shift: {
      id: shiftId, serviceId, serviceProviderId: providerId, status: activeShift, visibility: publicShift,
      dayOfWeek: new Date(bookingDate).getUTCDay(), startTime: bookingStartTime, endTime: "11:00:00",
      timeZone: practiceTimeZone, totalSeats: 1,
    } }) as { succeeded: boolean };
    expect(shift.succeeded).toBe(true);

    const listReservations = async () => {
      const reservations = await post(page, appointmentsListReservations, {
        descriptor: { shiftId, dateFrom: bookingDate, dateTo: bookingDate },
      }) as Array<{ id: string; date: string; shiftId: string; reservingPartyId: string; isHold: boolean }>;
      return reservations;
    };
    const baseline = await listReservations();
    expect(baseline.length).toBe(0);

    const messages = clinicMessageCatalogs.fa.clinic;
    const calendar = await context.newPage();
    const runtime = await startVoiceProvider(port, sharedSecret);
    try {
      await calendar.goto(new URL(Routes.Clinic.Appointments.Reservations.Index, clinicOrigin).href);
      await calendar.getByText(messages.appointments.visits.calendarView, { exact: true }).click();
      await calendar.getByText(messages.appointments.agenda.day, { exact: true }).click();
      await calendar.getByRole("button", { name: messages.appointments.agenda.next }).click();
      await expect(calendar.getByText(serviceName, { exact: false }).first()).toBeVisible();
      const calendarBooking = calendar.getByText(patientName, { exact: true });
      await expect(calendarBooking).toHaveCount(0);

      await page.bringToFront();
      const launcher = page.getByRole("button", { name: messages.voice.expand, exact: true })
        .or(page.getByRole("row", { name: messages.voice.expand, exact: true }));
      await launcher.filter({ visible: true }).first().press("Enter");
      const sheet = page.getByRole("dialog", { name: messages.voice.idle });
      const voiceSocket = page.waitForEvent("websocket", socket => new URL(socket.url()).pathname === voicePath);
      await sheet.getByRole("button", { name: messages.voice.start, exact: true }).click();
      const relay = await voiceSocket;
      await expect(sheet.getByText(messages.voice.listening, { exact: true })).toBeVisible();
      const phraseLabel = sheet.getByRole("status").filter({ hasText: approvalPhrasePattern });
      const userTurns = sheet.getByRole("region", { name: messages.voice.transcript })
        .getByRole("group", { name: messages.voice.userSpeaker });
      const bookingRequest = `برای ${patientName} فردا ساعت ده وقت بگیر`;
      const prepare = async () => {
        // The text model's scripted tool call is executed by Clinic. It supplies no claimed booking identity or result.
        const summary = "پیشنهاد رزرو نوبت";
        const script = scriptPrefix + JSON.stringify({
          calls: [{ tool: appointmentTool, arguments: {
            operation: createReservation, payload: { shiftId, date: bookingDate, reservingPartyId: patient.id },
          } }],
          result: {
            messages: [{
              kind: assistantMessageKind,
              content: summary,
            }],
            actions: [],
          },
        });
        await runtime.speak(page, bookingRequest, script);
        await expect.poll(() => sheet.getByText(messages.voice.review, { exact: true }).isVisible()).toBe(true);
        await expect.poll(() => phraseLabel.isVisible()).toBe(true);
        const phrase = (await phraseLabel.textContent())!.trim();
        const readback = await page.evaluate(() => window.voiceProof.reviewText());
        expect(readback).toContain(messages.operationsAssistant.actions.bookAppointment);
        expect(Boolean(readback?.includes(phrase))).toBe(false);
        expect(Boolean(readback?.includes(patientName) && readback.includes(serviceName) && readback.includes(providerName))).toBe(true);
        const reviewDate = formatDate(bookingDate, "fa", { dateStyle: "long", timeZone: "UTC" });
        const reviewTime = formatTimeOfDay(bookingStartTime, "fa");
        expect(Boolean(readback?.includes(reviewDate) && readback.includes(reviewTime))).toBe(true);
        expect((await listReservations()).length).toBe(0);
        await page.evaluate(() => window.voiceProof.finishReview());
        return phrase;
      };

      await prepare();
      await runtime.speak(page, "بله");
      await expect.poll(() => sheet.getByText(messages.voice.rejected, { exact: true }).isVisible()).toBe(true);
      expect((await listReservations()).length).toBe(0);

      const cancelledPhrase = await prepare();
      await sheet.getByRole("button", { name: messages.voice.mute, exact: true }).click();
      await expect.poll(() => sheet.getByText(messages.voice.muted, { exact: true }).isVisible()).toBe(true);
      await sheet.getByRole("button", { name: messages.voice.unmute, exact: true }).click();
      await runtime.speak(page, cancelledPhrase);
      await expect(userTurns.last().getByText(cancelledPhrase, { exact: true })).toBeVisible();
      await expect(phraseLabel).toHaveCount(0);
      expect((await listReservations()).length).toBe(0);

      const phrase = await prepare();
      const earlierAudioProcessed = relay.waitForEvent("framereceived", {
        predicate: ({ payload }) => typeof payload === "string" && JSON.parse(payload).type === VoiceProtocol.Thinking,
      });
      runtime.transcribeEarlierUtterance(phrase);
      await earlierAudioProcessed;
      expect((await listReservations()).length).toBe(0);

      await runtime.speak(page, phrase);
      await expect.poll(() => sheet.getByText(messages.voice.completed, { exact: true }).isVisible()).toBe(true);
      const booked = await listReservations();
      expect(booked.length).toBe(1);
      expect(booked[0].date).toBe(bookingDate);
      expect(booked[0].shiftId === shiftId && booked[0].reservingPartyId === patient.id && !booked[0].isHold).toBe(true);
      await expect(calendarBooking).toBeVisible({ timeout: 10_000 });

      await runtime.speak(page, phrase);
      await expect(userTurns.last().getByText(phrase, { exact: true })).toBeVisible();
      await expect(phraseLabel).toHaveCount(0);
      const afterReplay = await listReservations();
      expect(afterReplay.length === 1 && afterReplay[0].id === booked[0].id).toBe(true);
      const proof = process.env[twoHostE2eProofScreenshotEnvironmentKey];
      if (proof) await calendar.screenshot({ path: proof, mask: [calendarBooking], maskColor: "#e5e7eb" });
    } finally {
      await context.close();
      await runtime.close();
    }
  });

  test("Persian voice confirms a surgery without leaving the voice conversation", async ({ page, context }, testInfo) => {
    const sharedSecret = process.env[twoHostE2eAgentSharedSecretEnvironmentKey];
    const port = Number(process.env[twoHostE2eVoicePortEnvironmentKey]);
    const password = process.env[twoHostE2ePasswordEnvironmentKey];
    const owner = process.env[twoHostE2eOwnerUsernameEnvironmentKey];
    if (!owner || !password || !sharedSecret || !Number.isInteger(port)) throw new Error("Run through the two-host runner.");

    await installVoiceDevices(page);
    await page.setExtraHTTPHeaders({ [forwardedForHeaderName]: voiceOwnerIp });
    await signInToClinic(page, owner, password);
    await context.addCookies([{ name: localeCookieName, value: "fa", url: defaultClinicOrigin }]);
    await page.goto(Routes.Clinic.Assistant);
    const firstName = "بیمار";
    const lastName = "آزمایش جراحی";
    const patientName = `${firstName} ${lastName}`;
    const identificationCode = `E2E-VOICE-${randomUUID()}`;
    const patient = await post(page, clinicFindOrCreatePatient, {
      firstName, lastName, identificationCode, phone: null, email: null, tags: [],
    }) as { id: string };
    for (const search of [patientName, "ازمایش", "جراحي", "آزما‌یش", identificationCode.toLowerCase()]) {
      expect(await post(page, clinicCountPatients, { search })).toBe(1);
      expect(await post(page, clinicListPatients, { search })).toMatchObject([{ id: patient.id, name: patientName }]);
    }
    for (const search of ["آزما%ش", "آزما_ش"]) {
      expect(await post(page, clinicCountPatients, { search })).toBe(0);
      expect(await post(page, clinicListPatients, { search })).toEqual([]);
    }
    const catalog = await post(page, clinicCreateSurgeryCatalog, {
      name: "نوع جراحی نمونه", tools: [], defaultTeamRoles: [], reminderPolicies: [],
    }, 201) as SurgeryCatalogDto;
    const surgeryPath = getClinicListPatientSurgeriesQueryKey(patient.id)[0];
    const listSurgeries = async () => {
      const response = await callApi(page, "GET", surgeryPath);
      expect(response.status).toBe(200);
      return response.body as SurgeryResponse[];
    };
    const tomorrow = today(practiceTimeZone).add({ days: 1 });
    const scheduledAt = parseZonedDateTime(`${tomorrow}T10:00[${practiceTimeZone}]`).toAbsoluteString();
    const surgeryName = "عمل جراحی نمونه";
    const location = "اتاق نمونه";
    const messages = clinicMessageCatalogs.fa.clinic;
    const runtime = await startVoiceProvider(port, sharedSecret);
    try {
      const launcher = page.getByRole("button", { name: messages.voice.expand, exact: true })
        .or(page.getByRole("row", { name: messages.voice.expand, exact: true }));
      await launcher.filter({ visible: true }).first().press("Enter");
      const sheet = page.getByRole("dialog", { name: messages.voice.idle });
      await sheet.getByRole("button", { name: messages.voice.start, exact: true }).click();
      await expect(sheet.getByText(messages.voice.listening, { exact: true })).toBeVisible();
      const request = `برای ${patientName} فردا ساعت ده ${surgeryName} را ثبت کن`;
      const delegation = scriptPrefix + JSON.stringify({
        calls: [
          { tool: searchPatients, arguments: { search: patientName } },
          {
            tool: prepareSurgery,
            arguments: { catalogId: catalog.id, name: surgeryName, scheduledAt, location },
            // The search tool returns the .NET result with its original property casing.
            argumentFromPreviousResult: { name: candidateTokenField, path: ["Candidates", 0, "CandidateToken"] },
          },
        ],
        result: {
          messages: [{
            kind: assistantMessageKind,
            content: "پیشنهاد برنامه‌ریزی جراحی",
          }],
          actions: [],
        },
      });
      const prepare = async () => {
        await runtime.speak(page, request, delegation);
        const approval = sheet.getByRole("status").filter({ hasText: approvalPhrasePattern });
        await expect(approval).toBeVisible();
        const phrase = (await approval.textContent())!.trim();
        const readback = await page.evaluate(() => window.voiceProof.reviewText());
        expect(readback).toContain(messages.surgeries.actions.plan);
        expect(readback).toContain(patientName);
        expect(readback).toContain(surgeryName);
        expect(readback).toContain(catalog.name);
        expect(readback).toContain(formatDateTime(scheduledAt, "fa", { timeZone: practiceTimeZone }));
        expect(readback).toContain(location);
        expect(readback).not.toContain(phrase);
        const transcript = sheet.getByRole("region", { name: messages.voice.transcript });
        await expect(transcript.getByRole("group", { name: messages.voice.assistantSpeaker }).last())
          .toContainText(readback!);
        await expect(transcript.getByRole("group", { name: messages.voice.userSpeaker }).last())
          .toContainText(request);
        expect(await listSurgeries()).toHaveLength(0);
        await page.evaluate(() => window.voiceProof.finishReview());
        return phrase;
      };

      await prepare();
      await runtime.speak(page, "بله");
      await expect(sheet.getByText(messages.voice.rejected, { exact: true })).toBeVisible();
      expect(await listSurgeries()).toHaveLength(0);
      const phrase = await prepare();
      await runtime.speak(page, phrase);
      await expect(sheet.getByText(messages.voice.completed, { exact: true })).toBeVisible();
      const surgeries = await listSurgeries();
      expect(surgeries).toHaveLength(1);
      expect(surgeries[0]).toMatchObject({ name: surgeryName, catalogId: catalog.id, patientId: patient.id, location });
      expect(Date.parse(surgeries[0].scheduledAt)).toBe(Date.parse(scheduledAt));
      await expect(page).toHaveURL(new URL(Routes.Clinic.Assistant, defaultClinicOrigin).href);
      await expect(sheet).toBeVisible();
      await page.screenshot({ path: testInfo.outputPath("saved-surgery.png") });
    } finally {
      await context.close();
      await runtime.close();
    }
  });
});
