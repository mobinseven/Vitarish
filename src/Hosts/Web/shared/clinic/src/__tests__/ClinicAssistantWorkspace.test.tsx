import type { ReactNode } from "react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { intelligenceRunAgentConversation, UnknownTurnOutcomeError } from "@vitarish/intelligence";
import {
  clinicAdjudicateResearchCase,
  clinicDeleteOperationsAssistantConversation,
  clinicDeletePatientAssistantConversation,
  clinicGetResearchCitation,
  clinicListResearchReports,
  clinicListResearchReviewCases,
  clinicResolveClinicAssistantCandidate,
} from "../api/generated/clinic/clinic";
import { GuidedSurfaceBlockKindResponse } from "../../../intelligence/src/api/generated/intelligence/model";
import { presentedSurfaceCatalogId } from "../../../intelligence/src/surfaces/surfaceCatalog";
import { appointmentDetailFields, appointmentIdentityFields, appointmentStatusField, clinicPresentedKinds } from "../features/clinic-assistant/presentedKinds";
import { AssistantPresentedSurfaces } from "../features/clinic-assistant/AssistantPresentedSurfaces";
import { ClinicAssistantWorkspace } from "../features/clinic-assistant/ClinicAssistantWorkspace";
import { operationsConversationStorageKey } from "../features/clinic-assistant/operationsConversationStorageKey";
import { formatDate, formatTimeOfDay, LocalizationProvider, clinicMessageCatalogs } from "../localization";

let userId = "user-1";
vi.mock("@vitarish/auth", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@vitarish/auth")>()),
  useAuthSession: () => ({ user: { userId } }),
}));
vi.mock("../api/generated/clinic/clinic", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/generated/clinic/clinic")>()),
  clinicAdjudicateResearchCase: vi.fn(),
  clinicGetResearchCitation: vi.fn(),
  clinicListResearchReports: vi.fn().mockResolvedValue([]),
  clinicListResearchReviewCases: vi.fn().mockRejectedValue({ status: 404 }),
  clinicResolveClinicAssistantCandidate: vi.fn(),
  clinicDeleteOperationsAssistantConversation: vi.fn(),
  clinicDeletePatientAssistantConversation: vi.fn(),
  useClinicGetSetupProgress: () => ({ data: undefined }),
}));
vi.mock("@vitarish/intelligence", async (importOriginal) => {
  const buffered = vi.fn();
  return {
    ...(await importOriginal<typeof import("@vitarish/intelligence")>()),
    intelligenceRunAgentConversation: buffered,
    // The capability-selected route is exercised on its own; here it resolves like the buffered one.
    runAgentConversationTurn: (request: unknown, options?: { signal?: AbortSignal; onProvisionalAnswer?: unknown }) =>
      buffered(request, undefined, options?.signal, options?.onProvisionalAnswer),
  };
});

const text = clinicMessageCatalogs.en.clinic.assistantWorkspace;
const run = vi.mocked(intelligenceRunAgentConversation);

function reply(conversationId: string, content: string, extra: Record<string, unknown> = {}) {
  return {
    runId: "run",
    conversationId,
    result: { agentRunId: `run-${conversationId}`, messages: [{ kind: "AssistantMessage", content }], actions: [], ...extra },
  } as unknown as Awaited<ReturnType<typeof intelligenceRunAgentConversation>>;
}

function Wrapper({ children, locale = "en" }: { children: ReactNode; locale?: keyof typeof clinicMessageCatalogs }) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return (
    <QueryClientProvider client={client}>
      <LocalizationProvider locale={locale} messages={clinicMessageCatalogs[locale]}>{children}</LocalizationProvider>
    </QueryClientProvider>
  );
}

const renderWorkspace = (locale: keyof typeof clinicMessageCatalogs = "en") =>
  render(<ClinicAssistantWorkspace onOpenPatient={vi.fn()} />, { wrapper: ({ children }) => <Wrapper locale={locale}>{children}</Wrapper> });

describe("ClinicAssistantWorkspace", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.sessionStorage.clear();
  });
  afterEach(cleanup);

  it("allows an authorized reviewer to open the existing patient record without published reports", async () => {
    const research = clinicMessageCatalogs.en.clinic.research;
    const patientId = "9077b71f-6136-47b6-bfcb-89f2ac178803";
    const caseId = "583d103d-a1c0-427a-a40b-5c6555d8ca45";
    const onOpenPatient = vi.fn();
    vi.mocked(clinicListResearchReviewCases).mockResolvedValueOnce({
      cases: [{
        caseId,
        patientId,
        version: 1,
        definitionId: "ef6aae09-a5c1-411b-a66d-48c89c9a5b34",
        definitionVersion: 1,
        periodStart: "2026-01-01",
        periodEndExclusive: "2026-04-01",
        outcomeCells: ["observed"],
      }],
      nextAfter: null,
    });

    render(<ClinicAssistantWorkspace onOpenPatient={onOpenPatient} />, { wrapper: Wrapper });
    fireEvent.click(await screen.findByRole("button", { name: research.title }));
    fireEvent.click(screen.getByRole("button", { name: /583d103d/ }));
    fireEvent.click(screen.getByRole("button", { name: research.review.openRecord }));

    expect(onOpenPatient).toHaveBeenCalledWith(patientId);
    expect(screen.getByRole("button", { name: research.review.record })).toBeDisabled();
    vi.mocked(clinicAdjudicateResearchCase).mockResolvedValueOnce(undefined);
    fireEvent.click(screen.getByRole("button", { name: name => name.includes(research.review.choice) }));
    fireEvent.click(await screen.findByRole("option", { name: research.review.choices.Defer }));
    fireEvent.click(screen.getByRole("button", { name: name => name.includes(research.review.reason) }));
    fireEvent.click(await screen.findByRole("option", { name: research.review.reasons.FurtherEvidenceRequired }));
    fireEvent.click(screen.getByRole("button", { name: research.review.record }));
    await waitFor(() => expect(clinicAdjudicateResearchCase).toHaveBeenCalledWith(caseId, {
      commandId: expect.any(String),
      choice: "Defer",
      reason: "FurtherEvidenceRequired",
      expectedVersion: 1,
      outcomeCell: null,
    }));
    expect(run).not.toHaveBeenCalled();
  });

  it("opens Research only for an available catalog and rechecks citations through Clinic", async () => {
    const research = clinicMessageCatalogs.en.clinic.research;
    const citationId = "537a8c18-0556-4c96-8445-cfb18b1f1461";
    const report = {
      definitionId: "ef6aae09-a5c1-411b-a66d-48c89c9a5b34",
      definitionVersion: 1,
      title: "Fixture report",
      periodStart: "2026-01-01",
      periodEndExclusive: "2026-04-01",
    };
    vi.mocked(clinicListResearchReports).mockResolvedValueOnce([report]);
    vi.mocked(clinicGetResearchCitation).mockResolvedValueOnce({
      ...report, citationId, sourceCutoff: "2026-04-10T00:00:00Z",
      measures: [{ key: "observed", percentage: 84.4 }],
    });
    run.mockResolvedValueOnce(reply("research-1", "The documented percentage was 84.4%.", {
      researchCitationIds: [citationId],
    }));

    renderWorkspace();
    fireEvent.click(await screen.findByRole("button", { name: research.title }));
    fireEvent.click(screen.getByRole("button", { name: report.title }));
    fireEvent.click(await screen.findByRole("button", { name: research.openCitation }));

    expect(run).toHaveBeenCalledWith(expect.objectContaining({ agentKey: "clinic.assistant.research", subjectKind: "practice" }),
      undefined, expect.any(AbortSignal), undefined);
    expect(await screen.findByText("observed")).toBeInTheDocument();
    expect(clinicGetResearchCitation).toHaveBeenCalledWith(citationId, undefined, expect.any(AbortSignal));
  });

  it("sends a starter to the operations assistant and shows its reply", async () => {
    userId = "starter";
    run.mockResolvedValueOnce(reply("ops-1", "You have three appointments today."));
    renderWorkspace();

    fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.todaySchedule.title) }));

    expect(await screen.findByText("You have three appointments today.")).toBeInTheDocument();
    expect(run.mock.calls[0][0]).toMatchObject({
      agentKey: "clinic.assistant.operations",
      message: text.suggestions.items.todaySchedule.prompt,
    });
    expect(screen.queryByRole("button", { name: new RegExp(text.suggestions.items.findPatient.title) })).toBeNull();
  });

  it("changes appointment context between two reservations on the same day and keeps the question readable", async () => {
    userId = "appointment-context";
    const first = "11111111-1111-1111-1111-111111111111";
    const second = "22222222-2222-2222-2222-222222222222";
    const kind = clinicPresentedKinds.appointment;
    const record = (reference: string, names: readonly (string | null)[], details: readonly (string | null)[], status: string) => ({
      kind,
      reference,
      title: { type: "Date", value: "2030-01-02" },
      fields: Object.fromEntries([
        ...appointmentIdentityFields.map((key, index) => [key, { type: "Text", value: names[index] }] as const),
        ...appointmentDetailFields.map((key, index) => [key, { type: "Text", value: details[index] }] as const),
        [appointmentStatusField, { type: "Status", value: status }],
      ]),
    });
    const initialReply = reply("ops-appointment", "Here are the appointments.");
    run.mockResolvedValueOnce({
      ...initialReply,
      blocks: [{
        kind: GuidedSurfaceBlockKindResponse.Surface,
        surface: {
          surfaceId: "appointments",
          protocol: "a2ui",
          protocolVersion: "1.0",
          catalogId: presentedSurfaceCatalogId,
          components: [{ id: "root", component: "RecordList", result: { path: "/appointments" }, fields: [] }],
          dataModel: { appointments: { kind, isList: true, hasMore: false, records: [
            record(first, ["First patient", "Exam", "First provider"], ["09:30", "Asia/Tehran"], "Pending"),
            record(second, ["Second patient", "Follow-up", null], [null, null], "Confirmed"),
          ] } },
        },
      }],
    } as typeof initialReply);
    run.mockResolvedValueOnce(reply("ops-appointment", "The second appointment is confirmed."));
    renderWorkspace();

    fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.todaySchedule.title) }));
    const firstRow = await screen.findByRole("button", { name: /First patient.*Exam.*First provider/ });
    const secondRow = screen.getByRole("button", { name: new RegExp(`Second patient.*Follow-up.*${text.appointmentContext.unavailable}`) });
    expect(firstRow).toHaveTextContent(clinicMessageCatalogs.en.clinic.assistantSurface.statuses.Pending);
    expect(firstRow.querySelector(".fa-bell")).toBeTruthy();
    expect(secondRow).toHaveTextContent(clinicMessageCatalogs.en.clinic.assistantSurface.statuses.Confirmed);
    expect(secondRow.querySelector(".fa-shield-check")).toBeTruthy();
    fireEvent.click(firstRow);
    expect(firstRow).toHaveAttribute("aria-pressed", "true");
    const activeContext = screen.getByRole("group", { name: text.context });
    expect(activeContext).toHaveTextContent("First patient");
    expect(activeContext).not.toHaveTextContent("Asia/Tehran");
    fireEvent.click(secondRow);
    expect(firstRow).toHaveAttribute("aria-pressed", "false");
    expect(secondRow).toHaveAttribute("aria-pressed", "true");
    const selectedContext = screen.getByText(/Patient: Second patient/);
    expect(selectedContext).toHaveTextContent("Patient: Second patient");
    expect(selectedContext).toHaveTextContent("Service: Follow-up");
    expect(selectedContext).toHaveTextContent(`Provider: ${text.appointmentContext.unavailable}`);
    expect(selectedContext).toHaveTextContent(`Date: ${formatDate("2030-01-02", "en")}`);

    const followUp = "Is it confirmed?";
    const composer = clinicMessageCatalogs.en.clinic.operationsAssistant.composer;
    fireEvent.change(screen.getByRole("textbox", { name: composer.label }), { target: { value: followUp } });
    fireEvent.click(screen.getByRole("button", { name: composer.send }));
    await screen.findByText("The second appointment is confirmed.");
    expect(run.mock.calls[1][0]).toMatchObject({
      conversationId: "ops-appointment",
      selectedRecordId: second,
      message: text.appointmentContext.request.replace("{reference}", second).replace("{message}", followUp),
    });
    expect(screen.getByText(followUp, { exact: true })).toBeVisible();
    expect(screen.queryByText(new RegExp(second))).toBeNull();
  });

  it("uses the localized date as the title of an unenriched patient appointment", async () => {
    const kind = clinicPresentedKinds.appointment;
    const date = "2030-01-02";
    render(<AssistantPresentedSurfaces surfaces={[{
      surfaceId: "patient-appointment",
      protocol: "a2ui",
      protocolVersion: "1.0",
      catalogId: presentedSurfaceCatalogId,
      components: [{ id: "root", component: "RecordList", result: { path: "/appointments" }, fields: [] }],
      dataModel: { appointments: { kind, isList: true, hasMore: false, records: [{
        kind,
        reference: "patient-reservation",
        title: { type: "Date", value: date },
        fields: {},
      }] } },
    }]} />, { wrapper: Wrapper });

    expect(await screen.findByText(formatDate(date, "en"), { exact: true })).toBeVisible();
    expect(screen.getByText(clinicMessageCatalogs.en.clinic.assistantSurface.unknownStatus)).toBeVisible();
    expect(screen.queryByText(new RegExp(text.appointmentContext.unavailable))).toBeNull();
  });

  it("shows localized appointment identity and clinic clock times in the Persian right-to-left workspace", async () => {
    userId = "persian-appointment-context";
    const reservation = "33333333-3333-3333-3333-333333333333";
    const kind = clinicPresentedKinds.appointment;
    const initialReply = reply("ops-persian-appointment", "نوبت‌های امروز را بررسی کردم.");
    run.mockResolvedValueOnce({
      ...initialReply,
      blocks: [{
        kind: GuidedSurfaceBlockKindResponse.Surface,
        surface: {
          surfaceId: "appointments-fa",
          protocol: "a2ui",
          protocolVersion: "1.0",
          catalogId: presentedSurfaceCatalogId,
          components: [{ id: "root", component: "RecordList", result: { path: "/appointments" }, fields: [] }],
          dataModel: { appointments: { kind, isList: true, hasMore: false, records: [{
            kind,
            reference: reservation,
            title: { type: "Date", value: "2030-01-02" },
            fields: Object.fromEntries([
              ...appointmentIdentityFields.map((key, index) => [key, { type: "Text", value: ["مینا رضایی", "معاینه", "دکتر احمدی"][index] }] as const),
              ...appointmentDetailFields.map((key, index) => [key, { type: "Text", value: ["09:30", "Asia/Tehran"][index] }] as const),
            ]),
          }] } },
        },
      }],
    } as typeof initialReply);
    const { container } = renderWorkspace("fa");
    const textFa = clinicMessageCatalogs.fa.clinic.assistantWorkspace;

    const scheduleSuggestion = textFa.suggestions.items.todaySchedule;
    fireEvent.click(screen.getByRole("button", { name: new RegExp(`${scheduleSuggestion.title}.*${scheduleSuggestion.description}`) }));
    const appointmentRow = await screen.findByRole("button", { name: /مینا رضایی.*خدمت.*معاینه.*ارائه‌دهنده.*دکتر احمدی/ });
    expect(appointmentRow).toHaveTextContent(`تاریخ: ${formatDate("2030-01-02", "fa")}`);
    expect(appointmentRow).toHaveTextContent(`شروع شیفت: ${formatTimeOfDay("09:30", "fa")}`);
    expect(container.querySelector("[dir='rtl']")).not.toBeNull();

    fireEvent.click(appointmentRow);
    expect(appointmentRow).toHaveAttribute("aria-pressed", "true");
    const selectedContext = screen.getByText(/بیمار: مینا رضایی/);
    expect(selectedContext).toHaveTextContent("خدمت: معاینه");
    expect(selectedContext).toHaveTextContent(`شروع شیفت: ${formatTimeOfDay("09:30", "fa")}`);
    expect(screen.queryByText(reservation)).toBeNull();
  });

  it("continues a request about a chosen patient in the same timeline and returns to the clinic", async () => {
    userId = "focus";
    run
      .mockResolvedValueOnce(reply("ops-1", "Which patient?", {
        candidates: [{ candidateToken: "token-1", displayName: "Sara Ahmadi", maskedIdentification: "***12" }],
      }))
      .mockResolvedValueOnce(reply("patient-1", "Sara's last visit was in May."));
    vi.mocked(clinicResolveClinicAssistantCandidate).mockResolvedValueOnce({ patientId: "patient-id-1" } as never);
    vi.mocked(clinicDeletePatientAssistantConversation).mockResolvedValue(undefined as never);
    renderWorkspace();

    fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.findPatient.title) }));
    fireEvent.click(await screen.findByRole("button", { name: clinicMessageCatalogs.en.clinic.operationsAssistant.candidates.select }));

    expect(await screen.findByText("Sara's last visit was in May.")).toBeInTheDocument();
    expect(run.mock.calls[1][0]).toMatchObject({
      agentKey: "clinic.assistant.patient",
      subjectKind: "patient",
      subjectId: "patient-id-1",
      message: text.suggestions.items.findPatient.prompt,
    });
    expect(screen.getByText("Which patient?")).toBeInTheDocument();
    expect(within(screen.getByRole("group", { name: text.context })).getByText("Sara Ahmadi")).toBeInTheDocument();
    expect(screen.getByRole("log")).not.toHaveTextContent("Now about Sara Ahmadi");

    fireEvent.click(screen.getByRole("button", { name: text.focus.clear }));

    expect(await screen.findByRole("separator", { name: text.backToClinic })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: text.context })).toBeNull();
    expect(screen.getByRole("separator", { name: "Patient: Sara Ahmadi" })).toBeInTheDocument();
    expect(screen.getByText("Sara's last visit was in May.")).toBeInTheDocument();
    await waitFor(() => expect(clinicDeletePatientAssistantConversation).toHaveBeenCalledWith("patient-id-1", "patient-1"));
  });

  it("stops waiting with an empty draft, reports uncertainty, and keeps the conversation", async () => {
    userId = "stop";
    run.mockImplementationOnce((_request, _options, signal) => new Promise((_resolve, reject) => {
      signal?.addEventListener("abort", () => reject(new DOMException("Aborted", "AbortError")));
    }));
    renderWorkspace();

    fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.addShift.title) }));
    fireEvent.click(await screen.findByRole("button", { name: text.stop }));

    expect(await screen.findByRole("alert")).toHaveTextContent(clinicMessageCatalogs.en.clinic.operationsAssistant.outcomeUnknown);
    expect(screen.getByRole("button", { name: clinicMessageCatalogs.en.clinic.operationsAssistant.composer.send })).toBeDisabled();
    expect(clinicDeleteOperationsAssistantConversation).not.toHaveBeenCalled();
  });

  it("keeps the active patient and names the patient record when a stopped reply has no outcome", async () => {
    userId = "stop-patient";
    const clinic = clinicMessageCatalogs.en.clinic;
    run
      .mockResolvedValueOnce(reply("ops-stop-patient", "Which patient?", {
        candidates: [{ candidateToken: "token-1", displayName: "Sara Ahmadi", maskedIdentification: "***12" }],
      }))
      .mockImplementationOnce((_request, _options, signal) => new Promise((_resolve, reject) => {
        signal?.addEventListener("abort", () => reject(new DOMException("Aborted", "AbortError")));
      }));
    vi.mocked(clinicResolveClinicAssistantCandidate).mockResolvedValueOnce({ patientId: "patient-id-1" } as never);
    renderWorkspace();

    fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.findPatient.title) }));
    fireEvent.click(await screen.findByRole("button", { name: clinic.operationsAssistant.candidates.select }));
    fireEvent.click(await screen.findByRole("button", { name: text.stop }));

    expect(await screen.findByRole("alert")).toHaveTextContent(clinic.clinicAssistant.outcomeUnknown);
    expect(screen.getByRole("group", { name: text.context })).toHaveTextContent("Sara Ahmadi");
    expect(screen.getByRole("textbox", { name: clinic.clinicAssistant.composer.label })).toBeEnabled();
    expect(clinicDeletePatientAssistantConversation).not.toHaveBeenCalled();
  });

  it("asks before starting a new conversation, then deletes the current one", async () => {
    userId = "new";
    run.mockResolvedValueOnce(reply("ops-9", "Shift added."));
    vi.mocked(clinicDeleteOperationsAssistantConversation).mockResolvedValueOnce(undefined as never);
    renderWorkspace();

    fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.addShift.title) }));
    await screen.findByText("Shift added.");
    fireEvent.click(screen.getByRole("button", { name: text.newConversation }));
    const dialog = await screen.findByRole("dialog");
    expect(clinicDeleteOperationsAssistantConversation).not.toHaveBeenCalled();
    fireEvent.click(within(dialog).getByRole("button", { name: text.newConversation }));

    await waitFor(() => expect(clinicDeleteOperationsAssistantConversation).toHaveBeenCalledWith("ops-9"));
    await waitFor(() => expect(screen.queryByText("Shift added.")).toBeNull());
    expect(screen.getByRole("button", { name: new RegExp(text.suggestions.items.addShift.title) })).toBeInTheDocument();
  });

  it("shows the thread again after navigating away and back", async () => {
    userId = "remount";
    run.mockResolvedValueOnce(reply("ops-5", "Two free slots on Monday."));
    const first = renderWorkspace();
    fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.freeSlots.title) }));
    await screen.findByText("Two free slots on Monday.");
    first.unmount();

    renderWorkspace();

    expect(screen.getByText("Two free slots on Monday.")).toBeInTheDocument();
    expect(screen.queryByText(text.continuing.title)).toBeNull();
    expect(run).toHaveBeenCalledTimes(1);
  });

  it("says when it continues an earlier conversation it cannot show", () => {
    userId = "reload";
    window.sessionStorage.setItem(operationsConversationStorageKey, "ops-earlier");
    renderWorkspace();

    expect(screen.getByText(text.continuing.title)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: text.newConversation })).toBeEnabled();
  });

  describe("streamed turns", () => {
    it("shows provisional text as plain text, then only the completed reply", async () => {
      userId = "streamed";
      let report: (answer: { messageId: string; text: string }) => void = () => undefined;
      let finish: (value: ReturnType<typeof reply>) => void = () => undefined;
      run.mockImplementationOnce(((_request: unknown, _unused: unknown, _signal: unknown, onProvisional: typeof report) => {
        report = onProvisional;
        return new Promise((resolve) => { finish = resolve; });
      }) as never);
      renderWorkspace();

      fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.todaySchedule.title) }));
      await waitFor(() => expect(run).toHaveBeenCalled());
      act(() => report({ messageId: "m1", text: "<b>Three</b> appointments" }));

      const provisional = await screen.findByText("<b>Three</b> appointments");
      expect(provisional.tagName).toBe("P");
      expect(provisional).toHaveAttribute("aria-live", "off");
      expect(provisional.querySelector("b")).toBeNull();

      await act(async () => { finish(reply("ops-1", "You have three appointments today.")); });

      expect(await screen.findByText("You have three appointments today.")).toBeInTheDocument();
      expect(screen.queryByText("<b>Three</b> appointments")).toBeNull();
    });

    it("tells the person to check the conversation after an unknown outcome and offers no retry", async () => {
      userId = "unknown";
      run.mockRejectedValueOnce(new UnknownTurnOutcomeError());
      renderWorkspace();

      fireEvent.click(screen.getByRole("button", { name: new RegExp(text.suggestions.items.todaySchedule.title) }));

      expect(await screen.findByText(clinicMessageCatalogs.en.clinic.operationsAssistant.outcomeUnknown)).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: clinicMessageCatalogs.en.clinic.operationsAssistant.retry })).toBeNull();
      expect(run).toHaveBeenCalledTimes(1);
    });
  });
});
