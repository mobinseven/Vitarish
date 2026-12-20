"use client";

import { refreshActionEffects } from "./actionEffects";
import { MicSelector, VoiceVisualizer, Waveform } from "@heroui-pro/react";
import { Sidebar, useSidebar } from "@heroui-pro/react/sidebar";
import { Button, Sheet, Tooltip } from "@heroui/react";
import { ClinicAssistantMessageResponseKind } from "../../api/generated/clinic/model/clinicAssistantMessageResponseKind";
import { listenLocally, VoiceSession, toGuidedSurface, type GuidedSurfaceBlockResponse, type VoicePhase } from "@vitarish/intelligence";
import { FaIcon, voiceLauncherClassName } from "@vitarish/ui";
import { VoiceWorkspaceContext, type VoiceWorkspace } from "./voiceContext";
import { createContext, useContext, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { clinicGetAssistantAction, clinicGetPatientAssistantAction, clinicResolveClinicAssistantCandidate } from "../../api/generated/clinic/clinic";
import { ClinicAssistantActionStatus } from "../../api/generated/clinic/model/clinicAssistantActionStatus";
import type { ConfirmClinicAssistantActionResponse } from "../../api/generated/clinic/model/confirmClinicAssistantActionResponse";
import { useAuthSession } from "@vitarish/auth";
import { AssistantPresentedSurfaces, presentsPatientCandidates } from "./AssistantPresentedSurfaces";
import { useQueryClient } from "@tanstack/react-query";
import { usePatientDetail } from "../../hooks/patients/usePatientDetail";
import { clinicAssistantActionKey, operationsAssistantActionQueryKey, publishVoiceReply, readOperationsConversationId, type ClinicAssistantReply } from "./hooks";
import { clinicMessageCatalogs, formatList, formatNumber, getReactAriaLocale, useLocalizedText } from "../../localization";
import { AssistantActionList, OperationsAssistantActionList } from "./AssistantActions";
import { AssistantCandidateList } from "./AssistantCandidateList";
import { asRecord, asText } from "./actionPayload";
import { isSurgeryCreationAction } from "./surgeryActionTypes";
import { formatClinicVoiceReview } from "./voiceReview";

interface VoiceControls {
  launchLabel: string;
  open: () => void;
  expanded: boolean;
  status?: string;
  muteLabel: string;
  muted: boolean;
  toggleMute?: () => void;
}

const VoiceControlsContext = createContext<VoiceControls | null>(null);

export function useClinicVoiceAvailable() {
  return useContext(VoiceWorkspaceContext) !== null;
}

export function ClinicVoiceMenuItem() {
  const controls = useContext(VoiceControlsContext);
  const { t } = useLocalizedText();
  if (!controls) return null;
  const title = t("clinic.voice.idle");
  return (
    <Sidebar.MenuItem textValue={title} aria-label={controls.launchLabel} tooltip={controls.launchLabel}
      onAction={controls.open}
      className={voiceLauncherClassName}>
      <Sidebar.MenuIcon><FaIcon icon="microphone" aria-hidden="true" size="1x" /></Sidebar.MenuIcon>
      <Sidebar.MenuLabel>{title}</Sidebar.MenuLabel>
    </Sidebar.MenuItem>
  );
}

export function ClinicVoiceToolbar() {
  const controls = useContext(VoiceControlsContext);
  const { isMobile } = useSidebar();
  if (!controls) return null;
  return <>
    {controls.status && !controls.expanded && <Tooltip>
      <Button variant="secondary" aria-label={controls.muteLabel} isDisabled={!controls.toggleMute}
        aria-pressed={controls.muted} onPress={controls.toggleMute}>
        <FaIcon icon={controls.muted ? "microphone" : "microphone-slash"} aria-hidden="true" />
        <span role="status" className="max-w-28 truncate">{controls.status}</span>
      </Button>
      <Tooltip.Content>{controls.muteLabel}</Tooltip.Content>
    </Tooltip>}
    {isMobile && <Tooltip>
      <Button isIconOnly variant="secondary" aria-label={controls.launchLabel} aria-haspopup="dialog"
        className={voiceLauncherClassName} onPress={controls.open}>
        <FaIcon icon="microphone" size="lg" aria-hidden="true" />
      </Button>
      <Tooltip.Content>{controls.launchLabel}</Tooltip.Content>
    </Tooltip>}
  </>;
}

export function ClinicVoice({ patient: routePatient, openPatient, openSurgery, children }: {
  patient?: string;
  openPatient: (id: string) => void;
  openSurgery: (id: string) => void;
  children: ReactNode;
}) {
  const [focus, setFocus] = useState<string>();
  const patient = routePatient ?? focus;
  const patientConversation = useRef<VoiceWorkspace["patientConversation"]["current"]>(null);
  const patientReply = useRef<VoiceWorkspace["patientReply"]["current"]>(null);
  const { locale, t } = useLocalizedText();
  const { user } = useAuthSession();
  const queryClient = useQueryClient();
  const currentReply = useRef<ClinicAssistantReply | undefined>(undefined);
  const session = useRef<VoiceSession | null>(null);
  const scope = useRef(patient);
  const voiceSelection = useRef<string | null>(null);
  const [phase, setPhase] = useState<VoicePhase>("idle");
  const acknowledged = useRef<{ patient?: string } | null>(null);
  const [expanded, setExpanded] = useState(false);
  const [allowSpeech, setAllowSpeech] = useState(false);
  const [listeningForSwitch, setListeningForSwitch] = useState(false);
  const cancelSwitch = useRef<(() => void) | null>(null);
  const [switching, setSwitching] = useState(false);
  const [stream, setStream] = useState<MediaStream | null>(null);
  const [caption, setCaption] = useState("");
  const [reply, setReply] = useState<ClinicAssistantReply>();
  const [selectionError, setSelectionError] = useState(false);
  const [surgeryNavigationError, setSurgeryNavigationError] = useState(false);
  const { data: detail } = usePatientDetail(expanded && patient ? patient : "");
  const active = phase !== "idle" && phase !== "failed";
  const label = t(`clinic.voice.${phase}`);
  const stop = useCallback(() => {
    cancelSwitch.current?.();
    setAllowSpeech(false);
    session.current?.close();
    session.current = null;
    voiceSelection.current = null;
    setCaption("");
    currentReply.current = undefined;
    setReply(undefined);
    setExpanded(false);
    setPhase("idle");
    setSelectionError(false);
    setSurgeryNavigationError(false);
    setSwitching(false);
  }, []);
  const workspace = useMemo<VoiceWorkspace>(() => ({
    focus: setFocus, end: stop, patientConversation, patientReply,
  }), [stop]);

  useLayoutEffect(() => {
    if (scope.current === patient) return;
    scope.current = patient;
    if (patientConversation.current?.patient !== patient) patientConversation.current = null;
    const wasOpen = active || switching || expanded;
    const canListen = Boolean(stream && phase !== "review" &&
      (phase !== "muted" || voiceSelection.current === patient));
    stop();
    if (wasOpen) {
      setAllowSpeech(canListen);
      setSwitching(true);
      setExpanded(true);
    }
  }, [active, expanded, patient, phase, stop, stream, switching]);

  useEffect(() => {
    const hide = () => {
      if (!document.hidden) return;
      voiceSelection.current = null;
      session.current?.mute(true);
    };
    const close = () => stop();
    document.addEventListener("visibilitychange", hide);
    window.addEventListener("pagehide", close);
    return () => {
      document.removeEventListener("visibilitychange", hide);
      window.removeEventListener("pagehide", close);
      close();
    };
  }, [stop]);

  useEffect(() => {
    if (selectionError) setExpanded(true);
  }, [selectionError]);

  const openCompletedSurgery = (voice: VoiceSession, actionId: string, receipt: ConfirmClinicAssistantActionResponse) => {
    if (session.current !== voice || scope.current !== patient) return;
    const id = asText(asRecord(receipt.completionPayload).entityId);
    if (receipt.actionId !== actionId || receipt.status !== ClinicAssistantActionStatus.Completed ||
        !id || !/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/iu.test(id)) {
      setSurgeryNavigationError(true);
      setExpanded(true);
      return;
    }
    stop();
    openSurgery(id);
  };

  const start = (device?: string) => {
    stop();
    setExpanded(true);
    acknowledged.current = { patient };
    const next = new VoiceSession({
      phase: state => {
        if (state === "failed") {
          setCaption("");
          currentReply.current = undefined;
        }
        setPhase(state);
        if (state === "review" || state === "failed") setExpanded(true);
      },
      stream: setStream,
      caption: (text, append) => setCaption(previous => (append ? previous + text : text).slice(-2000)),
      formatReview: value => formatClinicVoiceReview(value, locale, {
        booking: t("clinic.operationsAssistant.actions.bookAppointment"),
        move: t("clinic.operationsAssistant.actions.rescheduleAppointment"),
        cancellation: t("clinic.operationsAssistant.actions.cancelAppointment"),
        surgeryPlan: t("clinic.surgeries.actions.plan"),
        surgeryTimeChange: t("clinic.voice.surgeryTimeChange"),
        previousTime: t("clinic.voice.previousTime"),
        newTime: t("clinic.voice.newTime"),
        practiceTimeZone: timeZone => t("clinic.voice.practiceTimeZone", { zone: timeZone }),
        location: location => `${t("clinic.surgeries.fields.location")}: ${location}`,
        duration: minutes => t("clinic.surgeries.durationValue", { minutes: formatNumber(minutes, locale) }),
        team: members => `${t("clinic.surgeries.fields.team")}: ${formatList(members, locale)}`,
        tools: tools => `${t("clinic.surgeries.fields.tools")}: ${formatList(tools, locale)}`,
        reminders: reminders => `${t("clinic.surgeries.fields.reminders")}: ${formatList(reminders, locale)}`,
        teamMember: (name, role) => t("clinic.surgeries.assistant.teamMember", { name, role }),
        reminder: (minutesBefore, subject) => t("clinic.surgeries.assistant.reminder", {
          offset: `${formatNumber(minutesBefore, locale)} ${t("clinic.surgeries.fields.minutesBefore")}`,
          subject,
        }),
      }, detail?.name),
      result: (value, message, blocks) => {
        const response = value as ClinicAssistantReply;
        if (!Array.isArray(response.actions) || !Array.isArray(response.messages)) throw new Error("Invalid clinic response");
        if (Array.isArray(blocks)) response.guidedSurface = toGuidedSurface(blocks as GuidedSurfaceBlockResponse[]);
        if (patient) {
          patientConversation.current = { patient, id: response.conversationId };
          patientReply.current?.(patient, message, response);
        } else if (user?.userId) publishVoiceReply(user.userId, message, response);
        currentReply.current = response;
        setSurgeryNavigationError(false);
        setReply(response);
        if (response.actions.length || response.messages.some(message => message.kind === ClinicAssistantMessageResponseKind.Failure)) setExpanded(true);
      },
      select: position => {
        const candidate = currentReply.current?.candidates?.[position - 1];
        if (!patient && candidate) void select(candidate.candidateToken);
        else setSelectionError(true);
      },
      outcome: (accepted, actionId) => {
        const action = currentReply.current?.actions.find(item => item.id === actionId);
        if (accepted && action) void refreshActionEffects(queryClient, action.actionType);
        void queryClient.invalidateQueries({ queryKey: patient
          ? clinicAssistantActionKey(patient, actionId)
          : operationsAssistantActionQueryKey(actionId) });
        setCaption(t(accepted ? "clinic.voice.completed" : "clinic.voice.rejected"));
        if (!accepted) setExpanded(true);
        if (accepted && action && isSurgeryCreationAction(action.actionType)) {
          const receipt = patient ? clinicGetPatientAssistantAction(patient, actionId) : clinicGetAssistantAction(actionId);
          void receipt.then(
            saved => openCompletedSurgery(next, actionId, saved),
            () => {
              if (session.current !== next || scope.current !== patient) return;
              setSurgeryNavigationError(true);
              setExpanded(true);
            },
          );
        } else if (accepted) setReply(previous => previous && ({
          ...previous, actions: previous.actions.filter(action => action.id !== actionId),
        }));
      },
    });
    session.current = next;
    const previous = patientConversation.current;
    const conversation = patient ? (previous?.patient === patient ? previous.id : undefined) : readOperationsConversationId() ?? undefined;
    void next.start(patient, device, conversation);
  };

  const startRef = useRef(start);
  useLayoutEffect(() => { startRef.current = start; });
  useLayoutEffect(() => {
    if (!expanded || !switching || !allowSpeech || !patient || !detail?.name || scope.current !== patient) return;
    const cancel = listenLocally(new Intl.Locale(getReactAriaLocale(locale)).baseName, setListeningForSwitch, text => {
      const phrase = text.trim().replace(/[.!،。]+$/u, "").toLowerCase();
      if (scope.current === patient && Object.values(clinicMessageCatalogs).some(
        messages => phrase === messages.clinic.voice.switchPhrase.toLowerCase()
      )) startRef.current();
    });
    cancelSwitch.current = cancel;
    return () => {
      cancel();
      cancelSwitch.current = null;
    };
  }, [allowSpeech, detail?.name, expanded, locale, patient, switching]);

  const select = async (candidateToken: string) => {
    const current = session.current;
    const source = currentReply.current;
    if (!source || !current) return;
    // Pause provider audio while resolving the candidate. A manual mute must stay muted.
    const mayListen = current.isCapturing;
    current.mute(true);
    try {
      const resolved = await clinicResolveClinicAssistantCandidate({ agentRunId: source.agentRunId, candidateToken });
      if (current === session.current && currentReply.current === source) {
        if (mayListen && !document.hidden) voiceSelection.current = resolved.patientId;
        openPatient(resolved.patientId);
      }
    } catch { if (current === session.current) setSelectionError(true); }
  };
  const actions = reply?.actions.map(action => action.id) ?? [];
  const onConfirmed = (action: { actionId: string; actionType: string }, receipt: ConfirmClinicAssistantActionResponse) => {
    const voice = session.current;
    if (!voice || currentReply.current !== reply || !isSurgeryCreationAction(action.actionType) ||
        receipt.status !== ClinicAssistantActionStatus.Completed) return;
    openCompletedSurgery(voice, action.actionId, receipt);
  };
  const visual = phase === "muted" || phase === "failed" || phase === "review" ? "idle" : phase;
  const muted = phase === "muted";
  const muteLabel = t(muted ? "clinic.voice.unmute" : "clinic.voice.mute");
  const needsSwitch = switching || (acknowledged.current !== null && acknowledged.current.patient !== patient);
  const canStart = phase === "idle" && acknowledged.current !== null && !needsSwitch;
  const launchLabel = t(canStart ? "clinic.voice.start" : "clinic.voice.expand");
  const dismissLabel = t(active ? "clinic.voice.minimize" : "common.actions.close");
  const open = () => {
    if (canStart) start();
    else setExpanded(true);
  };

  return <VoiceWorkspaceContext.Provider value={workspace}>
    <VoiceControlsContext.Provider value={{
      launchLabel, open, expanded, status: active ? label : undefined, muteLabel, muted,
      toggleMute: stream ? () => session.current?.mute(!muted) : undefined,
    }}>
      {children}
    </VoiceControlsContext.Provider>
    <Sheet isOpen={expanded} placement="bottom" onOpenChange={setExpanded}>
      <Sheet.Backdrop>
        <Sheet.Content className="mx-auto max-h-[90dvh] max-w-lg">
          <Sheet.Dialog className="flex max-h-[90dvh] flex-col">
            <Sheet.Handle />
            <Sheet.Header>
              <Sheet.Heading>{t("clinic.voice.idle")}</Sheet.Heading>
              <p className="text-sm text-muted">{patient ? detail?.name ?? t("clinic.voice.patient") : t("clinic.voice.practice")}</p>
              <Tooltip>
                <Button isIconOnly variant="ghost" aria-label={dismissLabel}
                  className="absolute end-3 top-4" onPress={() => setExpanded(false)}>
                  <FaIcon icon={active ? "minus" : "xmark"} aria-hidden="true" />
                </Button>
                <Tooltip.Content>{dismissLabel}</Tooltip.Content>
              </Tooltip>
            </Sheet.Header>
            <Sheet.Body className="min-h-0 overflow-y-auto">
              <div dir={locale === "fa" ? "rtl" : "ltr"} className="flex flex-col gap-4 text-sm">
                <div className="flex flex-col items-center gap-3 py-3 text-center">
                  {stream && visual === "listening" ? (
                    <div className="flex w-full max-w-xs flex-col items-center gap-2">
                      <VoiceVisualizer aria-hidden="true" size="lg" statusLabel={null} stream={stream} state={visual} />
                      <Waveform stream={stream} barCount={48} aria-label={t("clinic.voice.microphone")} className="h-8 w-full motion-reduce:hidden" />
                    </div>
                  ) : active ? (
                    <VoiceVisualizer aria-hidden="true" size="lg" statusLabel={null} state={visual} />
                  ) : (
                    <FaIcon icon="microphone" size="2x" className="text-accent" aria-hidden="true" />
                  )}
                  {phase !== "idle" && <p className="font-medium" role="status">{label}</p>}
                  {!active && <>
                    {needsSwitch && <p className="font-medium">{t("clinic.voice.switchContext")}</p>}
                    {listeningForSwitch && <p role="status">{t("clinic.voice.switchPrompt", { phrase: t("clinic.voice.switchPhrase") })}</p>}
                    {!acknowledged.current && <p className="max-w-sm text-muted">{t("clinic.voice.disclosure")}</p>}
                  </>}
                  {active && <p className="text-xs text-muted">{t("clinic.voice.background")}</p>}
                  {caption && <p dir="auto" className="max-w-full text-base wrap-anywhere">{caption}</p>}
                </div>
                {muted && actions.length > 0 && <p role="status">{t("clinic.voice.screenReview")}</p>}
                {selectionError && !reply?.candidates?.length && <p role="alert">{t("clinic.operationsAssistant.candidates.expired")}</p>}
                {reply?.guidedSurface && <AssistantPresentedSurfaces surfaces={reply.guidedSurface.surfaces} onSelectCandidate={select} />}
                {reply?.candidates && !presentsPatientCandidates(reply.guidedSurface?.surfaces ?? []) && <AssistantCandidateList candidates={reply.candidates} hasError={selectionError} onSelect={select} />}
                {surgeryNavigationError && <p role="alert">{t("clinic.voice.surgeryNavigationError")}</p>}
                {actions.length > 0 && (patient ? <AssistantActionList patientId={patient} actionIds={actions} onConfirmed={onConfirmed} /> :
                  <OperationsAssistantActionList actionIds={actions} onConfirmed={onConfirmed} />)}
              </div>
            </Sheet.Body>
            <Sheet.Footer className="flex items-center justify-center gap-3">
              {stream && <MicSelector stream={stream} isMuted={phase === "muted"} aria-label={t("clinic.voice.microphone")}
                onMuteChange={value => session.current?.mute(value)}
                onDeviceChange={id => { if (id !== stream.getAudioTracks()[0]?.getSettings().deviceId) start(id ?? undefined); }}>
                <MicSelector.MuteButton aria-label={muteLabel} tooltip={muteLabel} />
                <MicSelector.Trigger aria-label={t("clinic.voice.microphone")} className="max-w-20" placeholder={t("clinic.voice.microphone")}>
                  <FaIcon icon="chevron-down" aria-hidden="true" />
                </MicSelector.Trigger>
                <MicSelector.Popover><MicSelector.List /><MicSelector.Footer><MicSelector.LevelMeter /></MicSelector.Footer></MicSelector.Popover>
              </MicSelector>}
              {active ? <Tooltip>
                <Button variant="danger" onPress={stop}>
                  <FaIcon icon="stop" aria-hidden="true" />{t("clinic.voice.stop")}
                </Button>
                <Tooltip.Content>{t("clinic.voice.stop")}</Tooltip.Content>
              </Tooltip> : <Tooltip>
                <Button className="w-full" isDisabled={Boolean(patient && !detail?.name)} onPress={() => start()}>
                  <FaIcon icon="microphone" aria-hidden="true" />{t("clinic.voice.start")}
                </Button>
                <Tooltip.Content>{t("clinic.voice.start")}</Tooltip.Content>
              </Tooltip>}
            </Sheet.Footer>
          </Sheet.Dialog>
        </Sheet.Content>
      </Sheet.Backdrop>
    </Sheet>
  </VoiceWorkspaceContext.Provider>;
}
