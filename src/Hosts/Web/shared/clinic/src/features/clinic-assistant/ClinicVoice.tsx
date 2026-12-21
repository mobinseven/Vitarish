"use client";

import { refreshActionEffects } from "./actionEffects";
import { MicSelector, VoiceVisualizer, Waveform } from "@heroui-pro/react";
import { Sidebar, useSidebar } from "@heroui-pro/react/sidebar";
import { Button, Sheet, Tooltip } from "@heroui/react";
import { ClinicAssistantMessageResponseKind } from "../../api/generated/clinic/model/clinicAssistantMessageResponseKind";
import { listenLocally, toGuidedSurface, VoiceSession, type GuidedSurfaceBlockResponse, type VoicePhase } from "@vitarish/intelligence";
import { FaIcon, voiceLauncherClassName } from "@vitarish/ui";
import { VoiceWorkspaceContext, type VoiceWorkspace } from "./voiceContext";
import { createContext, useContext, useCallback, useEffect, useLayoutEffect, useMemo, useReducer, useRef, useState, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { usePatientDetail } from "../../hooks/patients/usePatientDetail";
import { clinicAssistantActionKey, operationsAssistantActionQueryKey, readOperationsConversationId, type ClinicAssistantReply } from "./hooks";
import { clinicMessageCatalogs, formatList, formatNumber, getReactAriaLocale, useLocalizedText } from "../../localization";
import { formatClinicVoiceReview } from "./voiceReview";
import { VoiceTranscript, updateVoiceTranscript } from "./VoiceTranscript";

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

export function ClinicVoice({ patient: routePatient, children }: {
  patient?: string;
  children: ReactNode;
}) {
  const [focus, setFocus] = useState<string>();
  const patient = routePatient ?? focus;
  const patientConversation = useRef<VoiceWorkspace["patientConversation"]["current"]>(null);
  const practiceConversation = useRef<string | undefined>(undefined);
  const patientReply = useRef<VoiceWorkspace["patientReply"]["current"]>(null);
  const { locale, t } = useLocalizedText();
  const queryClient = useQueryClient();
  const currentReply = useRef<ClinicAssistantReply | undefined>(undefined);
  const session = useRef<VoiceSession | null>(null);
  const scope = useRef(patient);
  const [phase, setPhase] = useState<VoicePhase>("idle");
  const acknowledged = useRef<{ patient?: string } | null>(null);
  const [expanded, setExpanded] = useState(false);
  const [allowSpeech, setAllowSpeech] = useState(false);
  const [listeningForSwitch, setListeningForSwitch] = useState(false);
  const cancelSwitch = useRef<(() => void) | null>(null);
  const [switching, setSwitching] = useState(false);
  const [stream, setStream] = useState<MediaStream | null>(null);
  const [transcript, dispatchSpeech] = useReducer(updateVoiceTranscript, []);
  const [phrase, setPhrase] = useState<string>();
  const [notice, setNotice] = useState<"completed" | "rejected" | "screenReview" | "turnFailed">();
  const { data: detail } = usePatientDetail(expanded && patient ? patient : "");
  const active = phase !== "idle" && phase !== "failed";
  const label = t(`clinic.voice.${phase}`);
  const closeSession = useCallback(() => {
    cancelSwitch.current?.();
    setAllowSpeech(false);
    session.current?.close();
    session.current = null;
    setPhrase(undefined);
    currentReply.current = undefined;
    setNotice(undefined);
    setExpanded(false);
    setPhase("idle");
    setSwitching(false);
  }, []);
  const stop = useCallback(() => {
    closeSession();
    dispatchSpeech({ type: "reset" });
  }, [closeSession]);
  const workspace = useMemo<VoiceWorkspace>(() => ({
    focus: setFocus, end: stop, patientConversation, patientReply,
  }), [stop]);

  useLayoutEffect(() => {
    if (scope.current === patient) return;
    scope.current = patient;
    if (patientConversation.current?.patient !== patient) patientConversation.current = null;
    const wasOpen = active || switching || expanded;
    const canListen = Boolean(stream && phase !== "review" && phase !== "muted");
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

  const start = (device?: { id: string | null }) => {
    if (device) {
      closeSession();
      dispatchSpeech({ type: "interrupted" });
    } else stop();
    setExpanded(true);
    acknowledged.current = { patient };
    const next = new VoiceSession({
      phase: state => {
        if (state === "failed") {
          dispatchSpeech({ type: "interrupted" });
          setPhrase(undefined);
          currentReply.current = undefined;
        }
        setPhase(state);
        if (state === "review" || state === "failed") setExpanded(true);
      },
      stream: setStream,
      transcript: text => {
        setNotice(undefined);
        dispatchSpeech({ type: "transcript", text });
      },
      caption: text => dispatchSpeech({ type: "caption", text }),
      speechEnded: reason => {
        dispatchSpeech({ type: reason });
        if (reason === "interrupted") setPhrase(undefined);
      },
      readback: (text, requiredPhrase) => {
        dispatchSpeech({ type: "finished" });
        dispatchSpeech({ type: "caption", text });
        setNotice(undefined);
        setPhrase(requiredPhrase);
      },
      reviewUnavailable: () => {
        setNotice("screenReview");
        setExpanded(true);
      },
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
      result: (value, blocks) => {
        const response = value as ClinicAssistantReply;
        if (!Array.isArray(response.actions) || !Array.isArray(response.messages)) throw new Error("Invalid clinic response");
        if (patient) patientConversation.current = { patient, id: response.conversationId };
        else practiceConversation.current = response.conversationId;
        currentReply.current = response;
        const surface = toGuidedSurface(Array.isArray(blocks) ? blocks as GuidedSurfaceBlockResponse[] : []);
        if (response.candidates?.length || response.actions.length || surface.surfaces.length || surface.nextAction) {
          // A server challenge can replace this fallback with an eligible spoken review.
          setNotice("screenReview");
        } else if (response.messages.some(message => message.kind === ClinicAssistantMessageResponseKind.Failure)) {
          setNotice("turnFailed");
        }
      },
      select: () => {
        next.mute(true);
        setNotice("screenReview");
        setExpanded(true);
      },
      outcome: (accepted, actionId) => {
        const action = currentReply.current?.actions.find(item => item.id === actionId);
        if (accepted && action) void refreshActionEffects(queryClient, action.actionType);
        void queryClient.invalidateQueries({ queryKey: patient
          ? clinicAssistantActionKey(patient, actionId)
          : operationsAssistantActionQueryKey(actionId) });
        setPhrase(undefined);
        setNotice(accepted ? "completed" : "rejected");
        if (!accepted) setExpanded(true);
      },
    });
    session.current = next;
    const previous = patientConversation.current;
    const conversation = patient
      ? (previous?.patient === patient ? previous.id : undefined)
      : practiceConversation.current ?? readOperationsConversationId() ?? undefined;
    void next.start(patient, device?.id ?? undefined, conversation);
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
            <Sheet.Header className="shrink-0">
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
            <Sheet.Body className="flex min-h-0 flex-col gap-2 overflow-hidden">
              <div className="flex shrink-0 flex-col items-center gap-2 text-center text-sm">
                {phase !== "idle" && <div className="flex items-center justify-center gap-2">
                  {active && <VoiceVisualizer aria-hidden="true" size="sm" statusLabel={null} state={visual} />}
                  <p className="font-medium" role="status">{label}</p>
                  {stream && visual === "listening" && (
                    <Waveform stream={stream} barCount={16} aria-hidden="true" className="h-4 w-16 motion-reduce:hidden" />
                  )}
                </div>}
                {!active && <>
                  {needsSwitch && <p className="font-medium">{t("clinic.voice.switchContext")}</p>}
                  {listeningForSwitch && <p role="status">{t("clinic.voice.switchPrompt", { phrase: t("clinic.voice.switchPhrase") })}</p>}
                  {!acknowledged.current && <p className="max-w-sm text-muted">{t("clinic.voice.disclosure")}</p>}
                </>}
                {active && !transcript.length && <p className="text-xs text-muted">{t("clinic.voice.background")}</p>}
                {phrase && <p role="status" dir="auto" className="font-medium wrap-anywhere">{phrase}</p>}
                {notice && <p role="status">{t(`clinic.voice.${notice}`)}</p>}
              </div>
              {transcript.length > 0 && <VoiceTranscript messages={transcript} />}
            </Sheet.Body>
            <Sheet.Footer className="flex shrink-0 flex-wrap items-center justify-center gap-3">
              {stream && <MicSelector stream={stream} isMuted={phase === "muted"} aria-label={t("clinic.voice.microphone")}
                deviceId={stream.getAudioTracks()[0]?.getSettings().deviceId ?? null}
                onMuteChange={value => session.current?.mute(value)}
                onDeviceChange={id => { if (id !== stream.getAudioTracks()[0]?.getSettings().deviceId) start({ id }); }}>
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
