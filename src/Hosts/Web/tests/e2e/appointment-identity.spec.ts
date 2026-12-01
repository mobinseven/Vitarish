import { expect, test, type Page } from "@playwright/test";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { Routes as ClinicRoutes } from "../../apps/private-practice-owner/src/app/routes";
import {
  twoHostE2eAgentSharedSecretEnvironmentKey,
  twoHostE2eApiOriginEnvironmentKey,
  twoHostE2eLocaleEnvironmentKey,
  twoHostE2ePasswordEnvironmentKey,
} from "../../scripts/two-host-e2e-artifacts.mjs";
import { REQUEST_ID_HEADER, TENANT_HOST_HEADER } from "../../shared/api-client/src/apiFetch";
import {
  appointmentsCreateReservation,
  appointmentsCreateService,
  appointmentsCreateServiceProvider,
  appointmentsCreateServiceType,
  appointmentsCreateShift,
  appointmentsDeleteReservation,
  appointmentsDeleteService,
  appointmentsDeleteServiceProvider,
  appointmentsDeleteServiceType,
  appointmentsDeleteShift,
  appointmentsGetReservation,
  appointmentsReservationStatus,
} from "../../shared/clinic/src/api/generated/appointments/appointments";
import {
  clinicFindOrCreatePatient,
  clinicGetAssistantAction,
  clinicRejectAssistantAction,
} from "../../shared/clinic/src/api/generated/clinic/clinic";
import {
  authenticationAntiforgeryGet,
  authenticationSessionGet,
} from "../../shared/auth/src/api/generated/authentication/authentication";
import {
  intelligenceRunAgentConversation,
  intelligenceStreamAgentConversation,
} from "../../shared/intelligence/src/api/generated/intelligence/intelligence";
import { seaDeleteProject } from "../../shared/sea/src/api/generated/sea/sea";
import {
  appointmentIdentityFields,
} from "../../shared/clinic/src/features/clinic-assistant/presentedKinds";
import {
  appointmentManagementOperationIds,
  appointmentReviewProjectionKey,
  operationsActionTypes,
  operationsReviewActionTypes,
} from "../../shared/clinic/src/features/clinic-assistant/operationsActionTypes";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { formatDate, formatNumber, formatTimeOfDay } from "../../shared/clinic/src/localization";
import { localeCookieName } from "../../shared/localization/src/localeCookie";
import { getLocaleDirection, type SupportedLocale } from "../../shared/localization/src/locales";
import { agentToolCallbackPath, signAgentCallback } from "./agentCallback";
import { generatedOperationPath } from "./generatedOperationPath";
import { defaultClinicOrigin, forwardedForHeaderName, signInToClinic } from "./signInHost";

const repositoryRoot = resolve(process.cwd(), "../../..");
const locale: SupportedLocale = process.env[twoHostE2eLocaleEnvironmentKey] === "fa" ? "fa" : "en";
const clinicMessages = clinicMessageCatalogs[locale].clinic;
const operationsMessages = clinicMessages.operationsAssistant;
const fixtureSeeder = "src/Hosts/E2e/Infrastructure/Fixtures/E2eFixtureSeeder.cs";
const ownerUsername = sourceStringConstant(fixtureSeeder, "AppointmentProofOwnerUserName");
const appointmentProofHost = sourceStringConstant(fixtureSeeder, "AppointmentProofHost");
const appointmentProofOrigin = new URL(defaultClinicOrigin);
appointmentProofOrigin.hostname = appointmentProofHost;
const password = process.env[twoHostE2ePasswordEnvironmentKey];
const apiOrigin = process.env[twoHostE2eApiOriginEnvironmentKey];
const agentSharedSecret = process.env[twoHostE2eAgentSharedSecretEnvironmentKey];

const scriptPrefix = sourceStringConstant(
  "src/Hosts/E2e/Infrastructure/Events/E2eScriptedAgentRunner.cs",
  "ScriptPrefix",
);
const operationsAgentKey = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/AssistantSubjects.cs",
  "OperationsAgentKey",
);
const practiceSubjectKind = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/AssistantSubjects.cs",
  "PracticeKind",
);
const tenantOwnerRole = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/Operations/AssistantOperationsBoundaries.cs",
  "TenantOwnerRole",
);
const listOperationsAppointmentsTool = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/Presentation/ClinicAssistantPresentations.cs",
  "ListOperationsAppointments",
);
const presentSurfaceTool = sourceStringConstant(
  "src/Modules/Intelligence/Application/GuidedSurfaces/PresentedSurfaces.cs",
  "Name",
);
const appointmentManagementTool = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/Operations/AppointmentAdministrationPayload.cs",
  "AppointmentAdministrationToolName",
);
const prepareCancelAppointmentTool = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/Operations/OperationsActionReview.cs",
  "PrepareCancelAppointmentToolName",
);
const credentialHeaderName = sourceStringConstant(
  "src/Modules/Base/Core/Endpoints/InternalServiceEndpointConventions.cs",
  "CredentialHeaderName",
);
const agentEnvelopeVersion = sourceIntegerConstant(
  "src/Modules/Intelligence/Application/Agents/AgentRuntimeExecutionEnvelope.cs",
  "CurrentVersion",
);
const agentCredentialVersion = sourceIntegerConstant(
  "src/Modules/Intelligence/Application/Agents/AgentRuntimeExecutionEnvelope.cs",
  "CurrentCredentialVersion",
);
const tenantAId = sourceGuid(
  "src/Hosts/E2e/Infrastructure/Fixtures/E2eFixtureSeeder.cs",
  "TenantAId",
);
const appointmentProofTenantId = sourceGuid(fixtureSeeder, "AppointmentProofTenantId");
const activeShiftStatus = sourceEnumOrdinal(
  "src/Modules/Appointments/Contracts/Enums/ShiftStatus.cs",
  "ShiftStatus",
  "Active",
);
const publicShiftVisibility = sourceEnumOrdinal(
  "src/Modules/Appointments/Contracts/Enums/ShiftVisibility.cs",
  "ShiftVisibility",
  "Public",
);
const confirmedReservationStatus = sourceEnumOrdinal(
  "src/Modules/Appointments/Contracts/Enums/ReservationStatus.cs",
  "ReservationStatus",
  "Confirmed",
);

const cancelledReservationStatus = sourceEnumOrdinal(
  "src/Modules/Appointments/Contracts/Enums/ReservationStatus.cs",
  "ReservationStatus",
  "Cancelled",
);

const antiforgeryPath = generatedOperationPath(authenticationAntiforgeryGet);
const sessionPath = generatedOperationPath(authenticationSessionGet);
const runPath = generatedOperationPath(intelligenceRunAgentConversation);
const streamPath = generatedOperationPath(intelligenceStreamAgentConversation);
const getOperationsAppointmentTool = sourceStringConstant(
  "src/Apps/Clinic/Application/Assistant/Presentation/ClinicAssistantPresentations.cs",
  "GetOperationsAppointment",
);
const operationsCapability = sourceStringProperty(
  "src/Apps/Clinic/Infrastructure/Assistant/Capabilities/Operations/OperationsAgentCapability.cs",
  "Name",
);
const appointmentRequestFields = appointmentIdentityFields;

type ApiReply = { status: number; body: unknown };
type TurnRequest = { agentKey: string; subjectKind: string; subjectId: string; message: string; conversationId?: string; selectedRecordId?: string };
type CallbackEnvelope = Record<string, unknown> & {
  executionId: string;
  toolCallId: string;
  toolName: string;
  tenantId: string;
  practiceId: string;
  subjectId: string;
};

function sourceStringConstant(relativePath: string, memberName: string): string {
  const source = readFileSync(resolve(repositoryRoot, relativePath), "utf8");
  const expression = new RegExp(`\\bconst\\s+string\\s+${memberName}\\s*=\\s*"([^"]+)"\\s*;`, "g");
  const values = [...source.matchAll(expression)].map((match) => match[1]);
  if (values.length !== 1 || !values[0])
    throw new Error(`Expected one source-owned C# string constant named ${memberName} in ${relativePath}.`);
  return values[0];
}

function sourceIntegerConstant(relativePath: string, memberName: string): number {
  const source = readFileSync(resolve(repositoryRoot, relativePath), "utf8");
  const expression = new RegExp(`\\bconst\\s+int\\s+${memberName}\\s*=\\s*(\\d+)\\s*;`, "g");
  const values = [...source.matchAll(expression)].map((match) => Number(match[1]));
  if (values.length !== 1 || !Number.isInteger(values[0]))
    throw new Error(`Expected one source-owned C# integer constant named ${memberName} in ${relativePath}.`);
  return values[0];
}

function sourceGuid(relativePath: string, memberName: string): string {
  const source = readFileSync(resolve(repositoryRoot, relativePath), "utf8");
  const expression = new RegExp(`\\b${memberName}\\s*=\\s*Guid\\.Parse\\("([^"]+)"\\)`, "g");
  const values = [...source.matchAll(expression)].map((match) => match[1]);
  if (values.length !== 1 || !values[0])
    throw new Error(`Expected one source-owned E2E GUID named ${memberName} in ${relativePath}.`);
  return values[0];
}

function sourceEnumOrdinal(relativePath: string, enumName: string, memberName: string): number {
  const source = readFileSync(resolve(repositoryRoot, relativePath), "utf8");
  const body = new RegExp(`\\benum\\s+${enumName}\\s*\\{([^}]+)\\}`).exec(source)?.[1];
  if (!body) throw new Error(`Expected C# enum ${enumName} in ${relativePath}.`);
  let nextValue = 0;
  for (const entry of body.split(",").map((item) => item.replace(/\/\/.*$/u, "").trim()).filter(Boolean)) {
    const [rawName, rawValue] = entry.split("=", 2).map((value) => value.trim());
    if (rawName === memberName) return rawValue ? Number(rawValue) : nextValue;
    nextValue = rawValue ? Number(rawValue) + 1 : nextValue + 1;
  }
  throw new Error(`Expected enum member ${enumName}.${memberName} in ${relativePath}.`);
}

function operationPath(operation: { toString(): string }, values: Record<string, string> = {}): string {
  return generatedOperationPath(operation).replace(/\$\{([^}]+)\}/g, (_match, name: string) => {
    const value = values[name];
    if (!value) throw new Error(`No generated route value was supplied for ${name}.`);
    return encodeURIComponent(value);
  });
}

function script(value: Record<string, unknown>): string {
  return `${scriptPrefix}${JSON.stringify(value)}`;
}

function messageResult(content: string, actions: unknown[] = []) {
  return { messages: [{ kind: "assistantMessage", content }], actions };
}

async function callApi(page: Page, method: string, path: string, body?: unknown): Promise<ApiReply> {
  return page.evaluate(async ({ method: requestMethod, path: requestPath, body: requestBody, antiforgery, tenantHeader, requestIdHeader }) => {
    const headers: Record<string, string> = { [tenantHeader]: window.location.host };
    if (requestMethod !== "GET") {
      const token = await (await fetch(antiforgery, { credentials: "include", headers })).json() as { headerName: string; requestToken: string };
      headers[token.headerName] = token.requestToken;
      headers[requestIdHeader] = `e2e-${crypto.randomUUID()}`;
      headers["Content-Type"] = "application/json";
    }
    const response = await fetch(requestPath, {
      method: requestMethod,
      credentials: "include",
      headers,
      body: requestBody === undefined ? undefined : JSON.stringify(requestBody),
    });
    let responseBody: unknown = null;
    try { responseBody = await response.json(); } catch { /* Empty responses still report their status. */ }
    return { status: response.status, body: responseBody };
  }, { method, path, body, antiforgery: antiforgeryPath, tenantHeader: TENANT_HOST_HEADER, requestIdHeader: REQUEST_ID_HEADER });
}

async function sendFromComposer(page: Page, message: string) {
  const send = page.getByRole("button", { name: operationsMessages.composer.send, exact: true });
  await expect(async () => {
    await page.getByRole("textbox", { name: operationsMessages.composer.label }).fill(message);
    await expect(send).toBeEnabled({ timeout: 1_000 });
  }).toPass({ timeout: 60_000 });
  await send.click();
}

function newCallbackEnvelope(input: {
  executionId: string;
  toolCallId: string;
  toolName: string;
  tenantId: string;
  practiceId: string;
  subjectId: string;
  authenticatedUserId: string;
}): CallbackEnvelope {
  const now = new Date();
  return {
    version: agentEnvelopeVersion,
    executionId: input.executionId,
    agentKey: operationsAgentKey,
    tenantId: input.tenantId,
    practiceId: input.practiceId,
    subjectKind: practiceSubjectKind,
    subjectId: input.subjectId,
    authenticatedUserId: input.authenticatedUserId,
    conversationId: randomUUID(),
    toolCallId: input.toolCallId,
    toolName: input.toolName,
    credentialVersion: agentCredentialVersion,
    expiresAt: new Date(now.getTime() + 300_000).toISOString(),
    correlationId: randomUUID(),
    role: tenantOwnerRole,
    locale,
    timeZone: "UTC",
    calendar: "gregory",
    currentUtc: now.toISOString(),
    currentLocal: now.toISOString(),
    permissions: [],
  };
}

async function executeSignedCallback(
  page: Page,
  envelope: CallbackEnvelope,
  args: unknown,
  surfaceValidated = false,
  tenantHost = appointmentProofHost,
) {
  expect(apiOrigin, `${twoHostE2eApiOriginEnvironmentKey} must be supplied by the two-host runner`).toBeTruthy();
  expect(agentSharedSecret, `${twoHostE2eAgentSharedSecretEnvironmentKey} must be supplied by the two-host runner`).toBeTruthy();
  const credential = signAgentCallback(agentSharedSecret!, envelope);
  return page.request.post(`${apiOrigin}${agentToolCallbackPath}`, {
    data: { executionEnvelope: envelope, argumentsJson: JSON.stringify(args), surfaceValidated },
    headers: {
      [TENANT_HOST_HEADER]: tenantHost,
      [credentialHeaderName]: credential,
      [REQUEST_ID_HEADER]: `e2e-${randomUUID()}`,
    },
    ignoreHTTPSErrors: true,
  });
}

function errorMessage(reply: ApiReply): string {
  return `${reply.status}: ${JSON.stringify(reply.body)}`;
}

test(`signed appointment callbacks and browser review preserve appointment identity in ${locale}`, async ({ page }, testInfo) => {
  expect(password, `${twoHostE2ePasswordEnvironmentKey} must be supplied by the two-host runner`).toBeTruthy();
  expect(apiOrigin, `${twoHostE2eApiOriginEnvironmentKey} must be supplied by the two-host runner`).toBeTruthy();
  expect(agentSharedSecret, `${twoHostE2eAgentSharedSecretEnvironmentKey} must be supplied by the two-host runner`).toBeTruthy();

  const suffix = randomUUID().slice(0, 8);
  const dateValue = new Date();
  dateValue.setUTCDate(dateValue.getUTCDate() + 21);
  const appointmentDate = dateValue.toISOString().slice(0, 10);
  const dayOfWeek = dateValue.getUTCDay();
  const patientNames = [
    `E2E Patient ${suffix} A`,
    `E2E Patient ${suffix} B`,
    `E2E Patient ${suffix} C`,
  ];
  const serviceNames = [`E2E Service ${suffix} A`, `E2E Service ${suffix} B`];
  const providerNames = [`E2E Provider ${suffix} A`, `E2E Provider ${suffix} B`];
  const patientIds: string[] = [];
  const serviceTypeId = randomUUID();
  const serviceIds = [randomUUID(), randomUUID()];
  const providerIds = [randomUUID(), randomUUID()];
  const shiftIds = [randomUUID(), randomUUID(), randomUUID()];
  const reservationIds: string[] = [];
  const cleanupFailures: string[] = [];
  let assistantActionId: string | undefined;
  let confirmed = false;

  await page.setExtraHTTPHeaders({ [forwardedForHeaderName]: "198.51.100.63" });
  await signInToClinic(page, ownerUsername, password!, appointmentProofOrigin.origin);
  await page.context().addCookies([{ name: localeCookieName, value: locale, url: appointmentProofOrigin.origin }]);
  await page.goto(new URL(ClinicRoutes.Clinic.Assistant, appointmentProofOrigin.origin).href, { waitUntil: "domcontentloaded" });
  await expect(page.getByRole("textbox", { name: operationsMessages.composer.label })).toBeVisible({ timeout: 120_000 });

  const getAssistantActionTemplate = generatedOperationPath(clinicGetAssistantAction);
  const actionDetailPrefix = getAssistantActionTemplate.slice(0, getAssistantActionTemplate.indexOf("${"));
  page.on("request", (request) => {
    const pathname = new URL(request.url()).pathname;
    if (!pathname.startsWith(actionDetailPrefix)) return;
    const actionId = pathname.slice(actionDetailPrefix.length);
    if (/^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/iu.test(actionId)) assistantActionId = actionId;
  });

  const contextMessages: string[] = [];
  const listAnswer = locale === "fa" ? "فهرست نوبت‌ها آماده است." : "The appointment list is ready.";
  const followUp = locale === "fa" ? "وضعیت این نوبت چیست؟" : "What is this appointment's status?";
  const followUpAnswer = locale === "fa" ? "این نوبت تأیید شده است." : "This appointment is confirmed.";
  const cancellationMessage = locale === "fa" ? "این نوبت رو کنسل کن" : "Cancel this appointment.";
  const cancellationSummary = locale === "fa" ? "پیش‌نویس لغو نوبت" : "Appointment cancellation review";

  await page.route((url) => url.pathname === runPath || url.pathname === streamPath, async (route) => {
    const body = route.request().postDataJSON() as TurnRequest;
    if (body.message.startsWith(scriptPrefix)) {
      await route.continue();
      return;
    }
    contextMessages.push(body.message);
    if (contextMessages.length > 1)
      expect(body.selectedRecordId).toBe(reservationIds[1]);
    const nextScript = contextMessages.length === 1
      ? script({
          calls: [{ tool: listOperationsAppointmentsTool, arguments: { dateFrom: appointmentDate, dateTo: appointmentDate } }],
          presentListFields: appointmentRequestFields,
          result: messageResult(listAnswer),
        })
      : contextMessages.length === 2
          ? script({
            calls: [{ tool: getOperationsAppointmentTool, arguments: { id: reservationIds[1] } }],
            result: messageResult(followUpAnswer),
          })
        : contextMessages.length <= 4
          ? script({
              calls: contextMessages.length === 3
                ? [{
                  tool: appointmentManagementTool,
                  arguments: { operation: appointmentManagementOperationIds.cancelReservation, payload: { id: reservationIds[0] } },
                }]
                : [{ tool: prepareCancelAppointmentTool, arguments: { id: reservationIds[1] } }],
              result: messageResult(cancellationSummary, [{
                capability: operationsCapability,
                actionType: contextMessages.length === 3
                  ? operationsActionTypes.appointmentManage
                  : operationsReviewActionTypes.cancelAppointment,
                summary: cancellationSummary,
              }]),
            })
          : (() => { throw new Error("Unexpected additional assistant request in appointment identity proof."); })();
    await route.continue({ postData: JSON.stringify({ ...body, message: nextScript }) });
  });

  try {
    for (let index = 0; index < patientNames.length; index++) {
      const identificationCode = `E2E-APPOINTMENT-${suffix}-${index}`;
      const patientRequest: Parameters<typeof clinicFindOrCreatePatient>[0] = {
        identificationCode,
        firstName: "E2E",
        lastName: `Patient ${suffix} ${String.fromCharCode(65 + index)}`,
        tags: [],
      };
      const created = await callApi(page, "POST", generatedOperationPath(clinicFindOrCreatePatient), patientRequest);
      expect(created.status, errorMessage(created)).toBe(200);
      const patient = created.body as { id: string; name: string };
      expect(patient.name).toBe(patientNames[index]);
      patientIds.push(patient.id);
    }

    const serviceTypeRequest: Parameters<typeof appointmentsCreateServiceType>[0] = {
      serviceType: { id: serviceTypeId, name: `E2E Appointment Type ${suffix}` },
    };
    const serviceTypeCreated = await callApi(page, "POST", generatedOperationPath(appointmentsCreateServiceType), serviceTypeRequest);
    expect(serviceTypeCreated.status, errorMessage(serviceTypeCreated)).toBe(200);

    for (let index = 0; index < serviceIds.length; index++) {
      const serviceRequest: Parameters<typeof appointmentsCreateService>[0] = {
        service: { id: serviceIds[index], name: serviceNames[index], serviceTypeId },
      };
      const serviceCreated = await callApi(page, "POST", generatedOperationPath(appointmentsCreateService), serviceRequest);
      expect(serviceCreated.status, errorMessage(serviceCreated)).toBe(200);

      const providerRequest: Parameters<typeof appointmentsCreateServiceProvider>[0] = {
        serviceProvider: { id: providerIds[index], name: providerNames[index], linkedUserIds: [] },
      };
      const providerCreated = await callApi(page, "POST", generatedOperationPath(appointmentsCreateServiceProvider), providerRequest);
      expect(providerCreated.status, errorMessage(providerCreated)).toBe(200);
    }

    const starts = ["09:00", "10:00", "11:00"];
    for (let index = 0; index < shiftIds.length; index++) {
      const nextHour = String(Number(starts[index].slice(0, 2)) + 1).padStart(2, "0");
      const shiftRequest: Parameters<typeof appointmentsCreateShift>[0] = {
        shift: {
          id: shiftIds[index],
          status: activeShiftStatus,
          visibility: publicShiftVisibility,
          dayOfWeek,
          startTime: `${starts[index]}:00`,
          endTime: `${nextHour}:00`,
          timeZone: "UTC",
          totalSeats: 5,
          ...(index < 2 ? { serviceId: serviceIds[index], serviceProviderId: providerIds[index] } : {}),
        },
      };
      const shiftCreated = await callApi(page, "POST", generatedOperationPath(appointmentsCreateShift), shiftRequest);
      expect(shiftCreated.status, errorMessage(shiftCreated)).toBe(200);

      const reservationRequest: Parameters<typeof appointmentsCreateReservation>[0] = {
        shiftId: shiftIds[index],
        date: appointmentDate,
        userId: patientIds[index],
        estimatedSessionLengthOverride: "01:00:00",
      };
      const reservationCreated = await callApi(page, "POST", generatedOperationPath(appointmentsCreateReservation), reservationRequest);
      expect(reservationCreated.status, errorMessage(reservationCreated)).toBe(200);
      const reservation = reservationCreated.body as { succeeded: boolean; entityId: string | null };
      expect(reservation.succeeded, errorMessage(reservationCreated)).toBe(true);
      expect(reservation.entityId).toBeTruthy();
      reservationIds.push(reservation.entityId!);

      const confirmed = await callApi(page, "POST", operationPath(appointmentsReservationStatus, { id: reservation.entityId! }), {
        reservationId: reservation.entityId,
        status: confirmedReservationStatus,
      });
      expect(confirmed.status, errorMessage(confirmed)).toBe(200);
    }

    const ownerSession = await callApi(page, "GET", sessionPath);
    expect(ownerSession.status, errorMessage(ownerSession)).toBe(200);
    const authenticatedUserId = (ownerSession.body as { user: { userId: string } }).user.userId;

    const executionId = randomUUID();
    const callbackEnvelope = newCallbackEnvelope({
      executionId,
      toolCallId: randomUUID(),
      toolName: listOperationsAppointmentsTool,
      tenantId: appointmentProofTenantId,
      practiceId: appointmentProofTenantId,
      subjectId: appointmentProofTenantId,
      authenticatedUserId,
    });
    const directList = await executeSignedCallback(page, callbackEnvelope, {
      dateFrom: appointmentDate,
      dateTo: appointmentDate,
    });
    const directListBody = await directList.json() as { output: string; isError: boolean };
    expect(directList.status(), JSON.stringify(directListBody)).toBe(200);
    expect(directListBody.isError).toBe(false);
    const modelOutput = JSON.parse(directListBody.output) as {
      presentation: { handle: string; fields: string[]; isList: boolean; records: number };
    };
    expect(modelOutput.presentation).toMatchObject({ isList: true, records: 3 });
    expect(modelOutput.presentation.fields).toEqual(expect.arrayContaining(appointmentIdentityFields));
    for (const name of [...patientNames, ...serviceNames, ...providerNames])
      expect(directListBody.output).not.toContain(name);

    const surfaceEnvelope = { ...callbackEnvelope, toolCallId: randomUUID(), toolName: presentSurfaceTool };
    const presentedSurface = await executeSignedCallback(page, surfaceEnvelope, {
      surface: {
        components: [{
          id: "appointment-records",
          component: "RecordList",
          result: { path: `/${modelOutput.presentation.handle}` },
          fields: appointmentRequestFields,
        }],
      },
    }, true);
    const presentedSurfaceBody = await presentedSurface.json() as { output: string; isError: boolean };
    expect(presentedSurface.status(), JSON.stringify(presentedSurfaceBody)).toBe(200);
    expect(presentedSurfaceBody.isError).toBe(false);
    expect(JSON.parse(presentedSurfaceBody.output)).toMatchObject({ status: "shown" });

    const deniedEnvelope = newCallbackEnvelope({
      executionId: randomUUID(),
      toolCallId: randomUUID(),
      toolName: listOperationsAppointmentsTool,
      tenantId: tenantAId,
      practiceId: tenantAId,
      subjectId: tenantAId,
      authenticatedUserId,
    });
    const tenantDenied = await executeSignedCallback(page, deniedEnvelope, {
      dateFrom: appointmentDate,
      dateTo: appointmentDate,
    }, false, new URL(defaultClinicOrigin).hostname);
    expect(tenantDenied.status()).toBe(403);

    await sendFromComposer(page, clinicMessages.assistantWorkspace.suggestions.items.todaySchedule.prompt);
    await expect(page.getByText(listAnswer, { exact: true })).toBeVisible({ timeout: 60_000 });
    await expect(page.locator("html")).toHaveAttribute("dir", getLocaleDirection(locale));

    const serviceLabel = clinicMessages.assistantSurface.fields[appointmentIdentityFields[1]];
    const providerLabel = clinicMessages.assistantSurface.fields[appointmentIdentityFields[2]];
    const unavailable = clinicMessages.assistantWorkspace.appointmentContext.unavailable;
    const rows = patientNames.map((name) => page.getByRole("button", { name: new RegExp(escapeRegExp(name)) }));
    for (let index = 0; index < rows.length; index++) {
      await expect(rows[index]).toBeVisible();
      await expect(rows[index].getByText(patientNames[index], { exact: true })).toBeVisible();
    }
    await expect(rows[0].getByText(`${serviceLabel}: ${serviceNames[0]}`)).toBeVisible();
    await expect(rows[0].getByText(`${providerLabel}: ${providerNames[0]}`)).toBeVisible();
    await expect(rows[1].getByText(`${serviceLabel}: ${serviceNames[1]}`)).toBeVisible();
    await expect(rows[1].getByText(`${providerLabel}: ${providerNames[1]}`)).toBeVisible();
    await expect(rows[2]).toContainText(new RegExp(`${escapeRegExp(serviceLabel)}: ${escapeRegExp(unavailable)}.*${escapeRegExp(providerLabel)}: ${escapeRegExp(unavailable)}`));
    await page.screenshot({ path: testInfo.outputPath("appointment-context-list.png"), animations: "disabled" });

    await rows[0].focus();
    await rows[0].press("Enter");
    await expect(rows[0]).toHaveAttribute("aria-pressed", "true");
    await rows[1].click();
    await expect(rows[0]).toHaveAttribute("aria-pressed", "false");
    await expect(rows[1]).toHaveAttribute("aria-pressed", "true");
    const selectedAppointment = page.getByRole("status").filter({ hasText: patientNames[1] });
    await expect(selectedAppointment).toContainText(patientNames[1]);
    await expect(selectedAppointment).toContainText(serviceNames[1]);
    await expect(selectedAppointment).toContainText(providerNames[1]);
    await page.screenshot({ path: testInfo.outputPath("appointment-context-selected.png"), animations: "disabled" });

    const appointmentContext = clinicMessages.assistantWorkspace.appointmentContext;
    await sendFromComposer(page, followUp);
    await expect(page.getByText(followUpAnswer, { exact: true })).toBeVisible({ timeout: 60_000 });
    expect(contextMessages[1]).toBe(appointmentContext.request
      .replace("{reference}", reservationIds[1])
      .replace("{message}", followUp));

    await sendFromComposer(page, cancellationMessage);
    await expect(page.getByText(locale === "fa" ? /پیشنهاد لغو قابل تأیید نیست/ : /This cancellation cannot be confirmed/)).toBeVisible({ timeout: 60_000 });
    await expect(page.getByRole("button", { name: operationsMessages.confirm, exact: true })).toHaveCount(0);

    await sendFromComposer(page, cancellationMessage);
    const cancellationGroup = page.getByRole("group", { name: operationsMessages.appointmentReview.title, exact: true });
    await expect(cancellationGroup).toBeVisible({ timeout: 60_000 });
    await expect(cancellationGroup.getByText(patientNames[1], { exact: true })).toBeVisible();
    await expect(cancellationGroup.getByText(patientNames[0], { exact: true })).toHaveCount(0);
    await expect(cancellationGroup.getByText(serviceNames[1], { exact: true })).toBeVisible();
    await expect(cancellationGroup.getByText(providerNames[1], { exact: true })).toBeVisible();
    await expect(cancellationGroup.getByText(formatDate(appointmentDate, locale), { exact: true })).toBeVisible();
    await expect(cancellationGroup.getByText(formatTimeOfDay("10:00", locale) ?? "10:00", { exact: true })).toBeVisible();
    await expect(cancellationGroup.getByText("UTC", { exact: true })).toBeVisible();
    await expect(cancellationGroup.getByText(operationsMessages.states.confirmed, { exact: true })).toBeVisible();
    await expect(cancellationGroup.getByText(formatNumber(60, locale), { exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: operationsMessages.confirm, exact: true })).toBeVisible();
    expect(contextMessages[2]).toBe(appointmentContext.request
      .replace("{reference}", reservationIds[1])
      .replace("{message}", cancellationMessage));
    await cancellationGroup.screenshot({ path: testInfo.outputPath("appointment-cancellation-review.png"), animations: "disabled" });

    expect(assistantActionId).toBeTruthy();
    const actionDetails = await callApi(page, "GET", operationPath(clinicGetAssistantAction, { actionId: assistantActionId! }));
    expect(actionDetails.status, errorMessage(actionDetails)).toBe(200);
    const reviewPayload = (actionDetails.body as { reviewPayload: Record<string, unknown> }).reviewPayload;
    expect(reviewPayload.actionType).toBe(operationsReviewActionTypes.cancelAppointment);
    expect(reviewPayload[appointmentReviewProjectionKey]).toMatchObject({
      patientName: patientNames[1],
      serviceName: serviceNames[1],
      providerName: providerNames[1],
      date: appointmentDate,
      shiftStartTime: "10:00",
      timeZone: "UTC",
      status: "Confirmed",
      estimatedSessionMinutes: 60,
    });
    expect(JSON.stringify(reviewPayload[appointmentReviewProjectionKey])).not.toContain(reservationIds[1]);

    const appointmentAfterReview = await callApi(page, "GET", operationPath(appointmentsGetReservation, { id: reservationIds[1] }));
    expect(appointmentAfterReview.status, errorMessage(appointmentAfterReview)).toBe(200);
    expect(appointmentAfterReview.body).toMatchObject({ status: confirmedReservationStatus, cancelledAt: null });
    await page.getByRole("button", { name: operationsMessages.confirm, exact: true }).click();
    await expect.poll(async () => {
      const updated = await callApi(page, "GET", operationPath(appointmentsGetReservation, { id: reservationIds[1] }));
      return updated.body;
    }).toMatchObject({ status: cancelledReservationStatus });
    confirmed = true;
    const differentAppointment = await callApi(page, "GET", operationPath(appointmentsGetReservation, { id: reservationIds[0] }));
    expect(differentAppointment.body).toMatchObject({ status: confirmedReservationStatus, cancelledAt: null });
    expect(contextMessages).toHaveLength(4);
  } finally {
    if (assistantActionId && !confirmed) {
      await cleanup("POST", operationPath(clinicRejectAssistantAction, { actionId: assistantActionId }), {
        actionId: assistantActionId,
        reason: "E2E appointment review cleanup",
      });
    }
    for (const id of [...reservationIds].reverse()) await cleanup("DELETE", operationPath(appointmentsDeleteReservation, { id }));
    for (const id of [...shiftIds].reverse()) await cleanup("DELETE", operationPath(appointmentsDeleteShift, { id }));
    for (const id of [...serviceIds].reverse()) await cleanup("DELETE", operationPath(appointmentsDeleteService, { id }));
    for (const id of [...providerIds].reverse()) await cleanup("DELETE", operationPath(appointmentsDeleteServiceProvider, { id }));
    await cleanup("DELETE", operationPath(appointmentsDeleteServiceType, { id: serviceTypeId }));
    for (const id of [...patientIds].reverse()) await cleanup("DELETE", operationPath(seaDeleteProject, { id }));
    expect(cleanupFailures, `E2E appointment fixture cleanup failed: ${cleanupFailures.join("; ")}`).toEqual([]);
  }

  async function cleanup(method: string, path: string, body?: unknown) {
    try {
      const reply = await callApi(page, method, path, body);
      if (![200, 204, 404].includes(reply.status)) cleanupFailures.push(`${method} ${path}: ${errorMessage(reply)}`);
    } catch (error) {
      cleanupFailures.push(`${method} ${path}: ${error instanceof Error ? error.message : String(error)}`);
    }
  }
});

function sourceStringProperty(relativePath: string, propertyName: string): string {
  const source = readFileSync(resolve(repositoryRoot, relativePath), "utf8");
  const expression = new RegExp(`\\b${propertyName}\\s*=>\\s*"([^"]+)"`, "g");
  const values = [...source.matchAll(expression)].map((match) => match[1]);
  if (values.length !== 1)
    throw new Error(`Expected one source-owned ${propertyName} property in ${relativePath}.`);
  return values[0];
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}
