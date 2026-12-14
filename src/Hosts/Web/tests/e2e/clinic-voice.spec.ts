import { expect, test, type Page } from "@playwright/test";
import { randomUUID } from "node:crypto";
import { today } from "@internationalized/date";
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
import { clinicFindOrCreatePatient } from "../../shared/clinic/src/api/generated/clinic/clinic";
import { ClinicAssistantMessageResponseKind } from "../../shared/clinic/src/api/generated/clinic/model/clinicAssistantMessageResponseKind";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { formatDate, formatTimeOfDay } from "../../shared/clinic/src/localization";
import { intelligenceRunAgentConversation } from "../../shared/intelligence/src/api/generated/intelligence/intelligence";
import { VoiceProtocol } from "../../shared/intelligence/src/api/voiceProtocol";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { defaultClinicOrigin, forwardedForHeaderName, signInToClinic } from "./signInHost";
import { generatedOperationPath } from "./generatedOperationPath";
import { callApi, sourceEnumOrdinal, sourceStringConstant } from "./clinicProofApi";
import { installVoiceDevices, startVoiceProvider } from "./voiceProvider";

const voiceOwnerIp = "198.51.100.217";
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
const createReservation = sourceStringConstant(appointmentPayload, "CreateReservationOperation");
const scriptPrefix = sourceStringConstant("src/Hosts/E2e/Infrastructure/Events/E2eScriptedAgentRunner.cs", "ScriptPrefix");
const activeShift = sourceEnumOrdinal("src/Modules/Appointments/Contracts/Enums/ShiftStatus.cs", "ShiftStatus", "Active");
const publicShift = sourceEnumOrdinal("src/Modules/Appointments/Contracts/Enums/ShiftVisibility.cs", "ShiftVisibility", "Public");
const bookingStartTime = "10:00:00";
const practiceTimeZone = sourceStringConstant("src/Modules/Parties/Domain/Profiles/TenantBusinessProfile.cs", "DefaultTimeZoneId");

async function post<T>(page: Page, operation: (request: T) => unknown, body: T): Promise<unknown> {
  const reply = await callApi(page, "POST", generatedOperationPath(operation), body);
  expect(reply.status).toBe(200);
  return reply.body;
}

test.use({ trace: "off", screenshot: "off", video: "off" });

test.describe("enabled clinic voice", () => {
  test.skip(!voiceEnabled, "Run this case in a separate two-host invocation with the isolated pilot enabled.");
  test.use({ locale: "fa-IR", timezoneId: practiceTimeZone });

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
      const phraseLabel = sheet.getByText(/^تأیید درخواست [0-9]{4}$/u);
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
              kind: ClinicAssistantMessageResponseKind.AssistantMessage.replace(/^./u, first => first.toLowerCase()),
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
      await expect.poll(() => phraseLabel.isVisible()).toBe(true);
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
      await expect.poll(() => phraseLabel.isVisible()).toBe(true);
      const afterReplay = await listReservations();
      expect(afterReplay.length === 1 && afterReplay[0].id === booked[0].id).toBe(true);
      const proof = process.env[twoHostE2eProofScreenshotEnvironmentKey];
      if (proof) await calendar.screenshot({ path: proof, mask: [calendarBooking], maskColor: "#e5e7eb" });
    } finally {
      await context.close();
      await runtime.close();
    }
  });
});
