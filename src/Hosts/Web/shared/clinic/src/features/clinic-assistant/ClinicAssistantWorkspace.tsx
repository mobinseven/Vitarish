"use client";

import { ChatLoader, ChatMessage, PromptSuggestion } from "@heroui-pro/react";
import { Alert, Button, Card, Separator, Tooltip } from "@heroui/react";
import { useQuery } from "@tanstack/react-query";
import { useAuthSession } from "@vitarish/auth";
import type { ReactNode } from "react";
import { AgentChatWorkspace, ConfirmDialog, FaIcon, HeaderIcon } from "@vitarish/ui";
import { useCallback, useEffect, useRef, useState } from "react";
import { clinicListResearchReports, clinicResolveClinicAssistantCandidate, getClinicListResearchReportsQueryKey } from "../../api/generated/clinic/clinic";
import { formatDate, formatDateTime, useLocalizedText } from "../../localization";
import type { NavigationIntent } from "../../navigation";
import { isSetupGoal, setupGoalIntents } from "../clinic-setup/setupGoals";
import { AssistantActionList } from "./AssistantActions";
import { AssistantCandidateList } from "./AssistantCandidateList";
import { ClinicResearchWorkspace } from "./ClinicResearchWorkspace";
import { ClinicResearchReviewQueue, researchReviewQuery } from "./ClinicResearchReviewQueue";
import { AssistantComposer, AssistantErrorState, AssistantMessage, AssistantMessageList } from "./AssistantPanel";
import { AssistantOutcomeUnknownState, AssistantProvisionalReply, AssistantTurnActivity } from "./AssistantStates";
import { OperationsGuidedReply } from "./OperationsGuidedReply";
import {
  appointmentDateDetailField,
  appointmentDateTimeDetailField,
  appointmentTimeDetailField,
  appointmentIdentityFields,
  occurrenceStartField,
  occurrenceEndField,
} from "./presentedKinds";
import { formatAppointmentTimeOfDay } from "./appointmentPresentation";
import type { PresentedRecord } from "@vitarish/intelligence";
import { AssistantPresentedSurfaces, presentsPatientCandidates, readOccurrenceSelection, type AssistantPresentedSurfacesProps } from "./AssistantPresentedSurfaces";
import {
  forgetClinicAssistantSurface,
  hasStoredOperationsConversation,
  operationsComposerSessionKey,
  patientComposerSessionKey,
  operationsSurfaceMemoryKey,
  readClinicAssistantSurface,
  useAssistantConversation,
  useClinicAssistantConversationSurface,
  useOperationsAssistantConversation,
  type ClinicAssistantSurfaceSnapshot,
} from "./hooks";

type PatientFocus = { patientId: string; name: string };
type SegmentScope = { kind: "practice" } | ({ kind: "patient" } & PatientFocus);
/** A finished stretch of the timeline: what one conversation showed before the page moved to another. */
type TimelineSegment = { id: string; scope: SegmentScope; snapshot: ClinicAssistantSurfaceSnapshot };
type Timeline = { segments: TimelineSegment[]; focus: (PatientFocus & { segmentId: string }) | null };

const emptyTimeline: Timeline = { segments: [], focus: null };
// In memory only, per signed-in user: clinical text never goes to browser storage, and a reload clears it.
const timelineMemory = new Map<string, Timeline>();
const patientSurfaceMemoryKey = (userId: string, segmentId: string) => `${userId}:clinic.assistant.page:${segmentId}`;

/** Conversation starters; each one maps to a tool the operations assistant has. */
const suggestions = [
  { key: "todaySchedule", icon: "calendar-day" },
  { key: "freeSlots", icon: "calendar-plus" },
  { key: "findPatient", icon: "magnifying-glass" },
  { key: "bookAppointment", icon: "calendar-check" },
  { key: "addShift", icon: "clock" },
  { key: "inviteStaff", icon: "user-plus" },
] as const;

const hasContent = (snapshot: ClinicAssistantSurfaceSnapshot) =>
  snapshot.messages.length > 0 || snapshot.actionIds.length > 0 || snapshot.actionGroups.length > 0;

let segmentSequence = 0;
const nextSegmentId = () => `segment-${Date.now().toString(36)}-${(segmentSequence += 1)}`;

export interface ClinicAssistantWorkspaceProps {
  /** The owner shell menu control for the mobile header. */
  navigationControl?: ReactNode;
  /** Opens a clinic screen the assistant suggests, such as a setup step's screen. */
  onNavigate?: (intent: NavigationIntent) => void;
  /** Opens a patient's record. */
  onOpenPatient: (patientId: string) => void;
}

/**
 * The clinic assistant as a page: one timeline that continues the practice operations conversation (shared with the
 * side panel) and moves into a patient's conversation when a patient is chosen from the assistant's search results.
 */
export function ClinicAssistantWorkspace(props: ClinicAssistantWorkspaceProps) {
  const { user } = useAuthSession();
  if (!user?.userId) return null;
  return <WorkspaceEntry key={user.userId} userId={user.userId} {...props} />;
}

function WorkspaceEntry(props: ClinicAssistantWorkspaceProps & { userId: string }) {
  const { t } = useLocalizedText();
  const [research, setResearch] = useState(false);
  const catalog = useQuery({
    queryKey: [...getClinicListResearchReportsQueryKey(), props.userId],
    queryFn: ({ signal }) => clinicListResearchReports(undefined, signal),
    retry: false,
    gcTime: 0,
  });
  const review = useQuery(researchReviewQuery(props.userId));
  const reports = catalog.isError ? [] : catalog.data ?? [];
  const reviewPage = review.isError ? undefined : review.data;
  const researchAvailable = reports.length > 0 || reviewPage !== undefined;
  if (research && researchAvailable) {
    return <ClinicResearchWorkspace navigationControl={props.navigationControl} reports={reports} onBack={() => setResearch(false)}
      review={reviewPage ? <ClinicResearchReviewQueue
        firstPage={reviewPage} userId={props.userId} onOpenPatient={props.onOpenPatient} /> : null} />;
  }

  return <Workspace {...props} researchControl={researchAvailable ? (
    <Tooltip>
      <Button variant="ghost" className="shrink-0" onPress={() => setResearch(true)} aria-label={t("clinic.research.title")}>
        <FaIcon icon="magnifying-glass-chart" aria-hidden="true" />
        <span className="hidden sm:inline">{t("clinic.research.title")}</span>
      </Button>
      <Tooltip.Content>{t("clinic.research.title")}</Tooltip.Content>
    </Tooltip>
  ) : null} />;
}

function Workspace({ userId, navigationControl, onNavigate, onOpenPatient, researchControl }: ClinicAssistantWorkspaceProps & {
  userId: string;
  researchControl?: ReactNode;
}) {
  const { t, locale } = useLocalizedText();
  const operationsMemoryKey = operationsSurfaceMemoryKey(userId);
  const [timeline, setTimeline] = useState<Timeline>(() => timelineMemory.get(userId) ?? emptyTimeline);
  useEffect(() => {
    timelineMemory.set(userId, timeline);
  }, [timeline, userId]);
  const focus = timeline.focus;

  const operationsConversation = useOperationsAssistantConversation(true);
  const operations = useClinicAssistantConversationSurface(operationsConversation, "practice", operationsMemoryKey);
  // Closing keeps the last patient, so the conversation that closes is deleted under its own patient.
  const lastPatientId = useRef("");
  if (focus) lastPatientId.current = focus.patientId;
  const patientConversation = useAssistantConversation(lastPatientId.current, focus !== null);
  const patient = useClinicAssistantConversationSurface(
    patientConversation,
    focus ? `patient:${focus.segmentId}` : "patient:none",
    focus ? patientSurfaceMemoryKey(userId, focus.segmentId) : undefined,
  );
  const active = focus ? patient : operations;
  const activeConversation = focus ? patientConversation : operationsConversation;

  // After a reload the server conversation continues, but its earlier messages cannot be shown yet.
  const [continuesEarlier, setContinuesEarlier] = useState(
    () => hasStoredOperationsConversation()
      && !readClinicAssistantSurface(operationsMemoryKey)?.messages.length
      && !timelineMemory.get(userId)?.segments.length,
  );
  const [selectedRecord, setSelectedRecord] = useState<PresentedRecord | null>(null);
  const selectedOccurrence = selectedRecord ? readOccurrenceSelection(selectedRecord) : undefined;
  const occurrenceStart = formatAppointmentTimeOfDay(selectedRecord?.fields[occurrenceStartField]?.value, locale);
  const occurrenceEnd = formatAppointmentTimeOfDay(selectedRecord?.fields[occurrenceEndField]?.value, locale);
  const occurrenceDate = selectedOccurrence && typeof selectedRecord?.title.value === "string"
    ? selectedRecord.title.value : selectedOccurrence?.originalDate;
  const occurrenceLabel = occurrenceDate ? [
    selectedOccurrence ? t("clinic.assistantWorkspace.occurrenceContext.shift", { reference: selectedOccurrence.shiftId.slice(-8) }) : undefined,
    formatDate(occurrenceDate, locale),
    occurrenceStart && occurrenceEnd ? t("clinic.assistantWorkspace.occurrenceContext.hours", { start: occurrenceStart, end: occurrenceEnd }) : undefined,
    occurrenceDate !== selectedOccurrence?.originalDate && selectedOccurrence
      ? t("clinic.assistantWorkspace.occurrenceContext.originalDate", { date: formatDate(selectedOccurrence.originalDate, locale) })
      : undefined,
  ].filter(Boolean).join(" · ") : "";
  const [selectionError, setSelectionError] = useState(false);
  const [confirmNew, setConfirmNew] = useState(false);
  const [newError, setNewError] = useState(false);
  const [isStartingNew, setStartingNew] = useState(false);
  const composerRegion = useRef<HTMLDivElement>(null);
  const workspaceRegion = useRef<HTMLDivElement>(null);

  // The request that found a patient continues in that patient's conversation once it is open.
  const [handoff, setHandoff] = useState<string | null>(null);
  const patientSubmit = patient.submit;
  useEffect(() => {
    if (!focus || handoff === null) return;
    setHandoff(null);
    void patientSubmit(handoff);
  }, [focus, handoff, patientSubmit]);

  const submit = useCallback(async (message: string) => {
    setContinuesEarlier(false);
    // Review cards stay with the turn that produced them: what this stretch already shows moves into the timeline,
    // so the new turn appears below it.
    const shown = active.snapshot;
    if (shown.actionIds.length > 0 || shown.actionGroups.length > 0) {
      const scope: SegmentScope = focus ? { kind: "patient", patientId: focus.patientId, name: focus.name } : { kind: "practice" };
      setTimeline((current) => ({ ...current, segments: [...current.segments, { id: nextSegmentId(), scope, snapshot: shown }] }));
      active.clearView();
    }
    const context = !focus && selectedRecord && !selectedOccurrence
      ? t("clinic.assistantWorkspace.appointmentContext.request", { reference: selectedRecord.reference, message })
      : message;
    const target = focus || !selectedRecord ? undefined : selectedOccurrence
      ? {
          id: selectedOccurrence.shiftId,
          date: selectedOccurrence.originalDate,
          label: t("clinic.assistantWorkspace.occurrenceContext.target", { occurrence: occurrenceLabel }),
        }
      : { id: selectedRecord.reference };
    await active.submit(message, context, target);
  }, [active, focus, occurrenceLabel, selectedRecord, selectedOccurrence, t]);

  const selectCandidate = async (candidateToken: string) => {
    if (!operations.candidateRunId || !operations.candidateMessage) return;
    setSelectionError(false);
    try {
      const resolved = await clinicResolveClinicAssistantCandidate({
        agentRunId: operations.candidateRunId,
        candidateToken,
      });
      const name = operations.candidates.find((candidate) => candidate.candidateToken === candidateToken)?.displayName ?? "";
      const finished = operations.snapshot;
      setTimeline((current) => ({
        segments: hasContent(finished)
          ? [...current.segments, { id: nextSegmentId(), scope: { kind: "practice" }, snapshot: finished }]
          : current.segments,
        focus: { patientId: resolved.patientId, name, segmentId: nextSegmentId() },
      }));
      setSelectedRecord(null);
      setHandoff(operations.candidateMessage);
      operations.clearView();
    } catch {
      setSelectionError(true);
    }
  };

  const clearFocus = () => {
    if (!focus) return;
    const finished = patient.snapshot;
    forgetClinicAssistantSurface(patientSurfaceMemoryKey(userId, focus.segmentId));
    setTimeline((current) => ({
      segments: hasContent(finished)
        ? [...current.segments, { id: focus.segmentId, scope: { kind: "patient", patientId: focus.patientId, name: focus.name }, snapshot: finished }]
        : current.segments,
      focus: null,
    }));
  };

  const startNew = async () => {
    setNewError(false);
    setStartingNew(true);
    try {
      if (focus) forgetClinicAssistantSurface(patientSurfaceMemoryKey(userId, focus.segmentId));
      await operations.deleteCurrent();
      setTimeline(emptyTimeline);
      setSelectedRecord(null);
      setContinuesEarlier(false);
      setConfirmNew(false);
    } catch {
      setNewError(true);
    } finally {
      setStartingNew(false);
    }
  };

  /** A revised proposal takes the original's place, also in an earlier stretch of the timeline. */
  const replaceInSegment = (segmentId: string) => (originalId: string, replacementId: string) =>
    setTimeline((current) => ({
      ...current,
      segments: current.segments.map((segment) => segment.id !== segmentId ? segment : {
        ...segment,
        snapshot: {
          ...segment.snapshot,
          actionGroups: segment.snapshot.actionGroups.map((group) => ({
            ...group,
            actionIds: group.actionIds.map((id) => (id === originalId ? replacementId : id)),
          })),
          actionIds: segment.snapshot.actionIds.map((id) => (id === originalId ? replacementId : id)),
        },
      }),
    }));

  const recordSelection: AssistantPresentedSurfacesProps["recordSelection"] = !focus && !operationsConversation.isPending
    ? {
        reference: selectedRecord?.reference,
        select: (record) => setSelectedRecord((current) => current?.reference === record.reference ? null : record),
      }
    : undefined;
  const selectedAppointmentTime = formatAppointmentTimeOfDay(selectedRecord?.fields[appointmentTimeDetailField]?.value, locale);
  const selectedAppointmentLabel = selectedRecord ? [
    ...appointmentIdentityFields.map((field) => {
      const value = selectedRecord.fields[field]?.value;
      const labelKey = `clinic.assistantSurface.fields.${field}`;
      const label = t(labelKey as never);
      return `${label === labelKey ? field : label}: ${typeof value === "string" && value.trim() ? value : t("clinic.assistantWorkspace.appointmentContext.unavailable")}`;
    }),
    ...(typeof selectedRecord.title.value === "string" ? [
      `${t(`clinic.assistantSurface.fields.${selectedRecord.title.type === "DateTime" ? appointmentDateTimeDetailField : appointmentDateDetailField}` as never)}: ${selectedRecord.title.type === "DateTime" ? formatDateTime(selectedRecord.title.value, locale) : formatDate(selectedRecord.title.value, locale)}`,
    ] : []),
    ...(selectedAppointmentTime ? [
      `${t(`clinic.assistantSurface.fields.${appointmentTimeDetailField}`)}: ${selectedAppointmentTime}`,
    ] : []),
  ].join(" · ") : "";
  const clearContextLabel = t(focus ? "clinic.assistantWorkspace.focus.clear" : selectedOccurrence
    ? "clinic.assistantWorkspace.occurrenceContext.clear" : "clinic.assistantWorkspace.appointmentContext.clear");
  const openGoal = onNavigate ? (goal: string) => { if (isSetupGoal(goal)) onNavigate(setupGoalIntents[goal]); } : undefined;
  const isEmpty = !timeline.segments.length && !hasContent(active.snapshot) && !activeConversation.isPending;
  const canStartNew = !isEmpty || continuesEarlier || focus !== null;
  const title = t("clinic.assistantWorkspace.title");

  const scopeDivider = (scope: SegmentScope, previous: SegmentScope | undefined) => {
    if (previous && previous.kind === scope.kind && (scope.kind === "practice" || (previous.kind === "patient" && previous.patientId === scope.patientId))) return null;
    if (scope.kind === "patient") return <TimelineDivider icon="user" label={t("clinic.assistantWorkspace.focus.patient", { patient: scope.name })} />;
    if (previous?.kind === "patient") return <TimelineDivider icon="house-medical" label={t("clinic.assistantWorkspace.backToClinic")} />;
    return null;
  };

  return (
    <div ref={workspaceRegion} dir={locale === "fa" ? "rtl" : "ltr"} className="flex min-h-0 flex-1 flex-col">
      <AgentChatWorkspace
        header={
          <header className="flex min-w-0 items-center gap-2">
            {navigationControl}
            <HeaderIcon icon="sparkles" level="page" className="hidden size-9! rounded-xl! text-base! shadow-none! md:flex" />
            <h1 className="min-w-0 flex-1 truncate text-lg font-semibold" dir="auto" title={title}>{title}</h1>
            {researchControl}
            <Tooltip>
              <Button
                variant="ghost"
                className="shrink-0"
                aria-label={t("clinic.assistantWorkspace.newConversation")}
                isDisabled={!canStartNew || activeConversation.isPending}
                onPress={() => { setNewError(false); setConfirmNew(true); }}
              >
                <FaIcon icon="pen-to-square" aria-hidden="true" />
                <span className="hidden sm:inline">{t("clinic.assistantWorkspace.newConversation")}</span>
              </Button>
              <Tooltip.Content>{t("clinic.assistantWorkspace.newConversation")}</Tooltip.Content>
            </Tooltip>
          </header>
        }
        notice={continuesEarlier ? (
          <Alert status="accent">
            <Alert.Indicator />
            <Alert.Content>
              <Alert.Title>{t("clinic.assistantWorkspace.continuing.title")}</Alert.Title>
              <Alert.Description>{t("clinic.assistantWorkspace.continuing.description")}</Alert.Description>
            </Alert.Content>
          </Alert>
        ) : null}
        composer={
          <div ref={composerRegion}>
            <AssistantComposer
              scope={focus ? "patient" : "operations"}
              disabled={activeConversation.isPending}
              onSubmit={submit}
              sessionKey={focus ? patientComposerSessionKey(focus.patientId) : operationsComposerSessionKey}
              stop={{
                label: t(activeConversation.isStopping ? "clinic.assistantWorkspace.stopping" : "clinic.assistantWorkspace.stop"),
                onPress: activeConversation.cancel,
                isPending: activeConversation.isStopping,
              }}
              context={focus || selectedRecord ? (
                <Card className="mb-2 [@media(max-height:23rem)]:mb-1 [@media(max-height:23rem)]:p-0" role="group" aria-label={t("clinic.assistantWorkspace.context")}>
                  <Card.Content className="grid min-w-0 grid-cols-[minmax(0,1fr)_auto] items-start gap-2 [@media(max-height:23rem)]:p-1">
                    <div className="min-w-0 [overflow-wrap:anywhere]" role="status">
                      <div className="flex items-center gap-2 text-sm font-medium [@media(max-height:23rem)]:sr-only">
                        {focus ? <FaIcon icon="user" aria-hidden="true" /> : <FaIcon icon="calendar-check" aria-hidden="true" />}
                        {t(focus ? "clinic.assistantWorkspace.focus.label" : selectedOccurrence
                          ? "clinic.assistantWorkspace.occurrenceContext.selected" : "clinic.assistantWorkspace.appointmentContext.selected")}
                      </div>
                      <p className="text-sm [@media(max-height:23rem)]:leading-tight" dir="auto">{focus?.name ?? (selectedOccurrence ? occurrenceLabel : selectedAppointmentLabel)}</p>
                    </div>
                    <div className="flex items-center gap-1">
                      {focus ? (
                        <Tooltip>
                          <Button isIconOnly size="sm" variant="tertiary" aria-label={t("clinic.assistantWorkspace.focus.openRecord")} onPress={() => onOpenPatient(focus.patientId)}>
                            <FaIcon icon="folder-open" aria-hidden="true" />
                          </Button>
                          <Tooltip.Content>{t("clinic.assistantWorkspace.focus.openRecord")}</Tooltip.Content>
                        </Tooltip>
                      ) : null}
                      {selectedOccurrence ? (
                        <Tooltip>
                          <Button
                            isIconOnly size="sm" variant="tertiary"
                            aria-label={t("clinic.assistantWorkspace.occurrenceContext.change")}
                            isDisabled={activeConversation.isPending}
                            onPress={() => Array.from(workspaceRegion.current?.querySelectorAll<HTMLButtonElement>("button[data-selected-record]") ?? [])
                              .findLast((button) => button.dataset.selectedRecord === selectedRecord?.reference)?.focus()}
                          >
                            <FaIcon icon="calendar-day" aria-hidden="true" />
                          </Button>
                          <Tooltip.Content>{t("clinic.assistantWorkspace.occurrenceContext.change")}</Tooltip.Content>
                        </Tooltip>
                      ) : null}
                      <Tooltip>
                        <Button
                          isIconOnly
                          size="sm"
                          variant="tertiary"
                          aria-label={clearContextLabel}
                          isDisabled={activeConversation.isPending}
                          onPress={({ pointerType }) => {
                            if (focus) clearFocus();
                            else setSelectedRecord(null);
                            if (pointerType === "keyboard" || pointerType === "virtual") {
                              composerRegion.current?.querySelector("textarea")?.focus({ preventScroll: true });
                            }
                          }}
                        >
                          <FaIcon icon="xmark" aria-hidden="true" />
                        </Button>
                        <Tooltip.Content>{clearContextLabel}</Tooltip.Content>
                      </Tooltip>
                    </div>
                  </Card.Content>
                </Card>
              ) : null}
            />
          </div>
        }
      >
        <AssistantMessageList scope="operations" messages={[]}>
          {isEmpty ? <Suggestions onPick={(message) => void submit(message)} /> : null}
          {timeline.segments.map((segment, index) => (
            <div key={segment.id} className="flex flex-col gap-6">
              {scopeDivider(segment.scope, timeline.segments[index - 1]?.scope)}
              <MessageRun recordSelection={segment.scope.kind === "practice" ? recordSelection : undefined} snapshot={segment.snapshot} scope={segment.scope.kind === "patient" ? "patient" : "operations"} />
              {segment.scope.kind === "patient" ? (
                <>
                  <AssistantPresentedSurfaces surfaces={segment.snapshot.surface.surfaces} />
                  <AssistantActionList patientId={segment.scope.patientId} actionIds={segment.snapshot.actionIds} />
                </>
              ) : (
                <OperationsGuidedReply
                  actionGroups={segment.snapshot.actionGroups}
                  surfaces={segment.snapshot.surface.surfaces}
                  recordSelection={recordSelection}
                  question={null}
                  nextAction={null}
                  turnKey={segment.id}
                  isPending={false}
                  submit={(message) => void submit(message)}
                  replaceAction={replaceInSegment(segment.id)}
                />
              )}
            </div>
          ))}
          {!focus ? scopeDivider({ kind: "practice" }, timeline.segments.at(-1)?.scope) : null}
          <MessageRun recordSelection={recordSelection} snapshot={active.snapshot} scope={focus ? "patient" : "operations"} onRetry={active.lastMessage ? () => void active.retry() : undefined} />
          {activeConversation.isStopping ? (
            <p role="status" className="text-sm text-muted">{t("clinic.assistantWorkspace.stopping")}</p>
          ) : !focus && operationsConversation.activity ? (
            <AssistantTurnActivity key={operationsConversation.activity.turnId} steps={operationsConversation.activity.steps} />
          ) : activeConversation.isPending ? (
            <ChatMessage.Assistant>
              <ChatMessage.Avatar show alt={title} fallback="AI" />
              <ChatMessage.Body><ChatLoader.Dots label={t("clinic.assistantWorkspace.running")} /></ChatMessage.Body>
            </ChatMessage.Assistant>
          ) : null}
          {!focus && operationsConversation.provisional ? <AssistantProvisionalReply answer={operationsConversation.provisional} /> : null}
          {activeConversation.isOutcomeUnknown ? <AssistantOutcomeUnknownState scope={focus ? "patient" : "operations"} /> : null}
          {activeConversation.isCanceled ? (
            <p role="status" className="text-sm text-muted">{t("clinic.assistantWorkspace.stopped")}</p>
          ) : null}
          {activeConversation.isError ? <AssistantErrorState scope={focus ? "patient" : "operations"} onRetry={active.lastMessage ? () => void active.retry() : undefined} /> : null}
          {focus ? (
            <>
              <AssistantPresentedSurfaces surfaces={patient.surfaces} />
              <AssistantActionList patientId={focus.patientId} actionIds={patient.actionIds} />
            </>
          ) : (
            <>
              {!presentsPatientCandidates(operations.surfaces) ? (
                <AssistantCandidateList candidates={operations.candidates} hasError={selectionError} onSelect={(token) => void selectCandidate(token)} />
              ) : null}
              <OperationsGuidedReply
                actionGroups={operations.actionGroups}
                surfaces={operations.surfaces}
                onSelectCandidate={(token) => void selectCandidate(token)}
                recordSelection={recordSelection}
                question={operations.question}
                nextAction={operations.nextAction}
                turnKey={operations.lastMessage}
                isPending={operationsConversation.isPending}
                submit={(message) => void submit(message)}
                replaceAction={operations.replaceAction}
                onOpenGoal={openGoal}
                showDismissedSetupGoals
              />
            </>
          )}
        </AssistantMessageList>
      </AgentChatWorkspace>
      <ConfirmDialog
        isOpen={confirmNew}
        isPending={isStartingNew}
        title={t("clinic.assistantWorkspace.newConversationTitle")}
        message={<>
          <span>{t("clinic.assistantWorkspace.newConversationDescription")}</span>
          {newError ? <span role="alert" className="mt-1 block text-sm text-danger">{t("clinic.assistantWorkspace.newConversationError")}</span> : null}
        </>}
        confirmLabel={t("clinic.assistantWorkspace.newConversation")}
        confirmIcon="pen-to-square"
        cancelLabel={t("common.actions.cancel")}
        onCancel={() => setConfirmNew(false)}
        onConfirm={() => void startNew()}
      />
    </div>
  );
}

function MessageRun({ snapshot, scope, onRetry, recordSelection }: {
  snapshot: ClinicAssistantSurfaceSnapshot;
  scope: "patient" | "operations";
  onRetry?: () => void;
  recordSelection?: AssistantPresentedSurfacesProps["recordSelection"];
}) {
  return (
    <>
      {snapshot.messages.map((message, index) => (
        <AssistantMessage
          key={`${message.kind}-${index}`}
          message={message}
          scope={scope}
          copyable
          recordSelection={recordSelection}
          onRetry={message.kind === "Failure" ? onRetry : undefined}
        />
      ))}
    </>
  );
}

function TimelineDivider({ icon, label }: { icon: string; label: string }) {
  return (
    <div className="flex items-center gap-3 text-sm text-muted" role="separator" aria-label={label}>
      <Separator className="flex-1" />
      <span className="flex items-center gap-2"><FaIcon icon={icon} aria-hidden="true" />{label}</span>
      <Separator className="flex-1" />
    </div>
  );
}

function Suggestions({ onPick }: { onPick: (message: string) => void }) {
  const { t } = useLocalizedText();
  const once = useRef(false);
  return (
    <PromptSuggestion>
      <PromptSuggestion.Header>
        <PromptSuggestion.Title>{t("clinic.assistantWorkspace.suggestions.title")}</PromptSuggestion.Title>
        <PromptSuggestion.Description>{t("clinic.assistantWorkspace.suggestions.description")}</PromptSuggestion.Description>
      </PromptSuggestion.Header>
      <PromptSuggestion.Items>
        {suggestions.map(({ key, icon }) => (
          <PromptSuggestion.Item
            key={key}
            onPress={() => {
              if (once.current) return;
              once.current = true;
              onPick(t(`clinic.assistantWorkspace.suggestions.items.${key}.prompt`));
            }}
          >
            <FaIcon icon={icon} aria-hidden="true" className="shrink-0 text-muted" />
            <span className="flex min-w-0 flex-col items-start gap-0.5 text-start">
              <span className="font-medium">{t(`clinic.assistantWorkspace.suggestions.items.${key}.title`)}</span>
              <span className="text-sm text-muted">{t(`clinic.assistantWorkspace.suggestions.items.${key}.description`)}</span>
            </span>
          </PromptSuggestion.Item>
        ))}
      </PromptSuggestion.Items>
    </PromptSuggestion>
  );
}
