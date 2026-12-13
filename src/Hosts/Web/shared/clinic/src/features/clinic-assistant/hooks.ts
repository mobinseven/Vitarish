"use client";

import { refreshConfirmedAction } from "./actionEffects";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { VoiceWorkspaceContext } from "./voiceContext";
import { useCallback, useContext, useEffect, useRef, useState } from "react";
import {
  emptyGuidedSurface,
  intelligenceRunAgentConversation,
  isConversationNotFound,
  runAgentConversationTurn,
  toGuidedSurface,
  useConversationController,
  type AgentTurnActivityStep,
  type ConversationController,
  type GuidedSurface,
  type GuidedSurfaceActionGroup,
  type GuidedSurfaceSurfaceResponse,
  type ProvisionalAnswer,
} from "@vitarish/intelligence";
import {
  clinicConfirmAssistantAction,
  clinicConfirmPatientAssistantAction,
  clinicDeletePatientAssistantConversation,
  clinicGetAssistantAction,
  clinicGetPatientAssistantAction,
  clinicRejectAssistantAction,
  clinicRejectPatientAssistantAction,
  clinicDeleteOperationsAssistantConversation,
  clinicReviseAssistantAction,
  getClinicGetSetupProgressQueryKey,
} from "../../api/generated/clinic/clinic";
import type {
  ClinicAssistantCandidateResponse,
  ClinicAssistantActionDetailsResponse,
  ClinicAssistantActionResponse,
  ClinicAssistantMessageResponse,
  RunClinicAssistantResponse,
} from "../../api/generated/clinic/model";
import { operationsConversationStorageKey } from "./operationsConversationStorageKey";

/** A delete of a conversation that is already gone answers 404; that counts as deleted. */
const isHttpNotFound = (error: unknown) =>
  typeof error === "object" && error !== null && "status" in error && error.status === 404;

export type AssistantAction = ClinicAssistantActionDetailsResponse;
/** A Clinic assistant reply with its guided-surface blocks. */
export type ClinicAssistantReply = RunClinicAssistantResponse & { guidedSurface?: GuidedSurface };
export type AssistantMessageResult = ClinicAssistantMessageResponse;
const practiceSubject = "practice";
const userMessage = (content: string) => ({ kind: "UserMessage" as const, content });

export type ClinicAssistantChatMessage =
  | AssistantMessageResult
  | { kind: "UserMessage"; content: string; targetLabel?: string }
  /** What an earlier reply presented, kept under that reply once the next message is sent. */
  | { kind: "Presented"; surfaces: readonly GuidedSurfaceSurfaceResponse[] };

/** What one conversation surface shows; kept in memory so the same browser tab can show it again after navigating. */
export interface ClinicAssistantSurfaceSnapshot {
  messages: ClinicAssistantChatMessage[];
  actionIds: string[];
  actionGroups: GuidedSurfaceActionGroup[];
  surface: GuidedSurface;
  lastMessage: string;
}

const emptySnapshot: ClinicAssistantSurfaceSnapshot = {
  messages: [],
  actionIds: [],
  actionGroups: [],
  surface: emptyGuidedSurface,
  lastMessage: "",
};

// In memory only: clinical text never goes to browser storage, and a reload or sign-out (full navigation) clears it.
const surfaceMemory = new Map<string, ClinicAssistantSurfaceSnapshot>();

/** The memory key of the operations conversation's surface for one signed-in user, shared by the side panel and the page. */
/** The composer draft and dictation session of the operations conversation and of one patient's conversation. */
export const operationsComposerSessionKey = "clinic.assistant.operations";
export const patientComposerSessionKey = (patientId: string) => `clinic.assistant.patient:${patientId}`;

export const operationsSurfaceMemoryKey = (userId: string) => `${userId}:clinic.assistant.operations`;

export function readClinicAssistantSurface(memoryKey: string): ClinicAssistantSurfaceSnapshot | undefined {
  return surfaceMemory.get(memoryKey);
}

export function forgetClinicAssistantSurface(memoryKey: string) {
  surfaceMemory.delete(memoryKey);
}

/** Whether this browser session continues an operations conversation, for example after a reload. */
export function hasStoredOperationsConversation() {
  return readOperationsConversationId() !== null;
}

type CandidatePresentation = {
  candidates: ClinicAssistantCandidateResponse[];
  runId: string;
  message: string;
};

export const clinicAssistantActionKey = (patientId: string, actionId: string) =>
  ["clinic", "clinic-assistant", patientId, "actions", actionId] as const;
const operationsAssistantActionKey = (actionId: string) =>
  ["clinic", "operations-agent", "actions", actionId] as const;
/** The query key one operations action is cached under, shared by single and grouped reviews. */
export const operationsAssistantActionQueryKey = operationsAssistantActionKey;

export function useAssistantConversation(patientId: string, isOpen: boolean) {
  const voice = useContext(VoiceWorkspaceContext);
  const previous = voice?.patientConversation.current;
  const remember = useCallback((id: string | null) => {
    if (!voice || !patientId) return;
    if (id) voice.patientConversation.current = { patient: patientId, id };
    else if (voice.patientConversation.current?.patient === patientId) voice.patientConversation.current = null;
  }, [voice, patientId]);
  const runTurn = useCallback(
    async (message: string, conversationId: string | null, signal: AbortSignal) => {
      const response = await intelligenceRunAgentConversation({
        agentKey: "clinic.assistant.patient",
        subjectKind: "patient",
        subjectId: patientId,
        message,
        conversationId,
      }, undefined, signal);
      const result: ClinicAssistantReply = {
        ...(response.result as unknown as RunClinicAssistantResponse),
        guidedSurface: toGuidedSurface(response.blocks),
      };
      return { conversationId: response.conversationId, result };
    },
    [patientId],
  );
  const deleteConversation = useCallback(
    (conversationId: string) =>
      clinicDeletePatientAssistantConversation(patientId, conversationId),
    [patientId],
  );
  return useConversationController({
    ownerKey: patientId,
    initialConversationId: previous?.patient === patientId ? previous.id : null,
    onConversationIdChange: remember,
    resetOnClose: !voice,
    isOpen,
    run: runTurn,
    deleteConversation,
    isNotFound: isHttpNotFound,
    isStaleConversation: isConversationNotFound,
  });
}

export function useOperationsAssistantConversation(isOpen: boolean) {
  const runTurn = useCallback(
    async (
      message: string,
      conversationId: string | null,
      signal: AbortSignal,
      onProvisionalAnswer: (answer: ProvisionalAnswer) => void,
      onActivityStep: (step: AgentTurnActivityStep) => void,
      selectedRecordId?: string,
      selectedRecordDate?: string,
    ) => {
      // The agent profile's streaming capability picks the route; both return the same authoritative reply.
      const response = await runAgentConversationTurn(
        {
          agentKey: "clinic.assistant.operations",
          subjectKind: practiceSubject,
          subjectId: practiceSubject,
          message,
          conversationId,
          ...(selectedRecordId ? { selectedRecordId } : {}),
          ...(selectedRecordDate ? { selectedRecordDate } : {}),
        },
        { signal, onProvisionalAnswer, onActivityStep },
      );
      const result: ClinicAssistantReply = {
        ...(response.result as unknown as RunClinicAssistantResponse),
        guidedSurface: toGuidedSurface(response.blocks),
      };
      return { conversationId: response.conversationId, result };
    },
    [],
  );
  const [initialConversationId] = useState(readOperationsConversationId);
  return useConversationController({
    ownerKey: "clinic.assistant.operations",
    isOpen,
    run: runTurn,
    deleteConversation: clinicDeleteOperationsAssistantConversation,
    // One operations conversation per browser session, shared by the setup home and the side panel; closing a
    // panel keeps it, and "start a new conversation" deletes it everywhere.
    resetOnClose: false,
    initialConversationId,
    onConversationIdChange: writeOperationsConversationId,
    isNotFound: isHttpNotFound,
    isStaleConversation: isConversationNotFound,
  });
}

const voiceListeners = new Map<string, (message: string, result: ClinicAssistantReply) => void>();

export function publishVoiceReply(userId: string, message: string, result: ClinicAssistantReply) {
  const key = operationsSurfaceMemoryKey(userId);
  writeOperationsConversationId(result.conversationId);
  const listener = voiceListeners.get(key);
  if (listener) return listener(message, result);
  const previous = surfaceMemory.get(key) ?? emptySnapshot;
  surfaceMemory.set(key, {
    messages: [...previous.messages, userMessage(message), ...result.messages],
    lastMessage: message,
    actionIds: [...previous.actionIds, ...result.actions.map(action => action.id)],
    actionGroups: [...previous.actionGroups, ...(result.guidedSurface?.actionGroups ?? [])],
    surface: result.guidedSurface ?? emptyGuidedSurface,
  });
}

export function readOperationsConversationId(): string | null {
  try {
    return typeof window === "undefined" ? null : window.sessionStorage.getItem(operationsConversationStorageKey);
  } catch {
    return null;
  }
}

function writeOperationsConversationId(conversationId: string | null) {
  try {
    if (typeof window === "undefined") return;
    if (conversationId) window.sessionStorage.setItem(operationsConversationStorageKey, conversationId);
    else window.sessionStorage.removeItem(operationsConversationStorageKey);
  } catch {
    // Without storage, each surface keeps its own conversation, as before.
  }
}

export function useClinicAssistantConversationSurface(
  conversation: ConversationController<ClinicAssistantReply>,
  scopeKey: string,
  /** Keeps what the surface shows in memory under this key, so another mount in the same tab shows it again. */
  memoryKey?: string,
  voicePatient?: string,
) {
  const voice = useContext(VoiceWorkspaceContext);
  const identity = `${scopeKey}|${memoryKey ?? ""}`;
  const [initial] = useState(() => (memoryKey && surfaceMemory.get(memoryKey)) || emptySnapshot);
  const [messages, setMessages] = useState<ClinicAssistantChatMessage[]>(initial.messages);
  const [actionIds, setActionIds] = useState<string[]>(initial.actionIds);
  const [actionGroups, setActionGroups] = useState<GuidedSurfaceActionGroup[]>(initial.actionGroups);
  const [surface, setSurface] = useState<GuidedSurface>(initial.surface);
  const [lastMessage, setLastMessage] = useState(initial.lastMessage);
  const [candidatePresentation, setCandidatePresentation] = useState<CandidatePresentation | null>(null);
  /** The scope and memory key the shown state belongs to; it trails a change by one render. */
  const [stateIdentity, setStateIdentity] = useState(identity);
  const activeScope = useRef(scopeKey);
  const activeIdentity = useRef(identity);
  const requestSequence = useRef(0);

  useEffect(() => {
    // Mounting keeps what memory restored; a later change of scope or memory key shows what that key remembers.
    if (activeIdentity.current === identity) return;
    activeIdentity.current = identity;
    activeScope.current = scopeKey;
    requestSequence.current += 1;
    const restored = (memoryKey && surfaceMemory.get(memoryKey)) || emptySnapshot;
    setMessages(restored.messages);
    setActionIds(restored.actionIds);
    setActionGroups(restored.actionGroups);
    setSurface(restored.surface);
    setLastMessage(restored.lastMessage);
    setCandidatePresentation(null);
    setStateIdentity(identity);
  }, [identity, memoryKey, scopeKey]);

  useEffect(() => {
    // Never write one scope's state under another scope's key while a change is still being applied.
    if (memoryKey && stateIdentity === identity) {
      surfaceMemory.set(memoryKey, { messages, actionIds, actionGroups, surface, lastMessage });
    }
  }, [actionGroups, actionIds, identity, lastMessage, memoryKey, messages, stateIdentity, surface]);

  const appendResult = useCallback(
    (result: ClinicAssistantReply | undefined, submittedScope: string, submittedMessage: string, requestId: number) => {
      if (!result || activeScope.current !== submittedScope || requestSequence.current !== requestId) return;
      const hasFailure = result.messages.some(({ kind }) => kind === "Failure");
      setMessages((current) => [
        ...current,
        ...(hasFailure
          ? result.messages.filter(({ kind }) => kind === "Failure")
          : result.messages),
      ]);
      setSurface(!hasFailure && result.guidedSurface ? result.guidedSurface : emptyGuidedSurface);
      if (!hasFailure) {
        // Actions grouped by the reply's blocks; any action a block does not group is shown on its own.
        const grouped = new Set(result.guidedSurface?.actionGroups.flatMap(({ actionIds: ids }) => ids) ?? []);
        setActionGroups((current) => [
          ...current,
          ...(result.guidedSurface?.actionGroups ?? []),
          ...result.actions
            .filter(({ id }) => !grouped.has(id))
            .map(({ id }) => ({ agentRunId: result.agentRunId, actionIds: [id] })),
        ]);
        setActionIds((current) => [
          ...current,
          ...result.actions
            .map(({ id }) => id)
            .filter((id) => !current.includes(id)),
        ]);
        setCandidatePresentation(result.candidates?.length
          ? { candidates: result.candidates, runId: result.agentRunId, message: submittedMessage }
          : null);
      }
    },
    [],
  );

  useEffect(() => {
    const receive = (message: string, result: ClinicAssistantReply) => {
      conversation.continueWith?.(result.conversationId);
      setMessages(previous => [...previous, userMessage(message)]);
      setLastMessage(message);
      appendResult(result, scopeKey, message, requestSequence.current);
    };
    if (voicePatient && voice) {
      const receivePatient = (id: string, message: string, result: ClinicAssistantReply) => {
        if (id === voicePatient) receive(message, result);
      };
      voice.patientReply.current = receivePatient;
      return () => { if (voice.patientReply.current === receivePatient) voice.patientReply.current = null; };
    }
    if (!voice || !memoryKey || scopeKey !== practiceSubject) return;
    voiceListeners.set(memoryKey, receive);
    return () => { if (voiceListeners.get(memoryKey) === receive) voiceListeners.delete(memoryKey); };
  }, [appendResult, conversation, memoryKey, scopeKey, voice, voicePatient]);

  const submit = useCallback(
    async (message: string, contextualMessage = message, target?: { id: string; date?: string; label?: string }) => {
      voice?.end();
      const submittedScope = activeScope.current;
      const requestId = requestSequence.current + 1;
      requestSequence.current = requestId;
      setCandidatePresentation(null);
      setLastMessage(message);
      // The reply being answered keeps what it presented in its place; only the newest reply's surfaces stay live,
      // because candidate references belong to the run that produced them.
      const presented = surface.surfaces;
      setSurface((current) => ({ ...current, surfaces: [] }));
      setMessages((current) => [
        ...current,
        ...(presented.length > 0 ? [{ kind: "Presented", surfaces: presented } as const] : []),
        { kind: "UserMessage", content: message, targetLabel: target?.label },
      ]);
      const selection: [string, string?] | [] = target ? target.date ? [target.id, target.date] : [target.id] : [];
      appendResult(await conversation.submit(contextualMessage, ...selection), submittedScope, message, requestId);
    },
    [appendResult, conversation, surface.surfaces, voice],
  );

  const retry = useCallback(async () => {
    const submittedScope = activeScope.current;
    const message = lastMessage;
    const requestId = requestSequence.current + 1;
    requestSequence.current = requestId;
    setCandidatePresentation(null);
    appendResult(await conversation.retry(), submittedScope, message, requestId);
  }, [appendResult, conversation, lastMessage]);
  /** A revised proposal takes the original's place in its group. */
  const replaceAction = useCallback((originalId: string, replacementId: string) => {
    setActionGroups((current) => current.map((group) => ({
      ...group,
      actionIds: group.actionIds.map((id) => (id === originalId ? replacementId : id)),
    })));
    setActionIds((current) => current.map((id) => (id === originalId ? replacementId : id)));
  }, []);
  /** Empties what the surface shows without touching the conversation, for example once it is moved into a timeline. */
  const clearView = useCallback(() => {
    requestSequence.current += 1;
    setMessages([]);
    setActionIds([]);
    setActionGroups([]);
    setSurface(emptyGuidedSurface);
    setLastMessage("");
    setCandidatePresentation(null);
  }, []);
  const deleteCurrent = useCallback(async () => {
    voice?.end();
    requestSequence.current += 1;
    await conversation.deleteCurrent();
    setMessages([]);
    setActionIds([]);
    setActionGroups([]);
    setSurface(emptyGuidedSurface);
    setLastMessage("");
    setCandidatePresentation(null);
  }, [conversation, voice]);

  return {
    messages,
    actionIds,
    actionGroups,
    question: surface.question,
    nextAction: surface.nextAction,
    /** Surfaces the latest reply presented (ADR-0022 decision 8). */
    surfaces: surface.surfaces,
    lastMessage,
    candidates: candidatePresentation?.candidates ?? [],
    candidateRunId: candidatePresentation?.runId ?? null,
    candidateMessage: candidatePresentation?.message ?? null,
    submit,
    retry,
    replaceAction,
    deleteCurrent,
    clearView,
    /** What the surface shows now, for moving it into a timeline. */
    snapshot: { messages, actionIds, actionGroups, surface, lastMessage } satisfies ClinicAssistantSurfaceSnapshot,
  };
}

export function useAssistantAction(patientId: string, actionId: string) {
  return useQuery({
    queryKey: clinicAssistantActionKey(patientId, actionId),
    queryFn: ({ signal }) => clinicGetPatientAssistantAction(patientId, actionId, undefined, signal),
    enabled: Boolean(patientId && actionId),
    staleTime: 0,
  });
}

export function useOperationsAssistantAction(actionId: string) {
  return useQuery({
    queryKey: operationsAssistantActionKey(actionId),
    queryFn: ({ signal }) => clinicGetAssistantAction(actionId, undefined, signal),
    enabled: Boolean(actionId),
    staleTime: 0,
  });
}

export function useConfirmAssistantAction(patientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (actionId: string) =>
      clinicConfirmPatientAssistantAction(patientId, actionId, { actionId }),
    onSuccess: (receipt, id) => refreshConfirmedAction(queryClient, clinicAssistantActionKey(patientId, id), receipt),
    onSettled: (_data, _error, actionId) =>
      queryClient.invalidateQueries({ queryKey: clinicAssistantActionKey(patientId, actionId) }),
  });
}

export function useRejectAssistantAction(patientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (actionId: string) =>
      clinicRejectPatientAssistantAction(patientId, actionId, { actionId }),
    onSettled: (_data, _error, actionId) =>
      queryClient.invalidateQueries({ queryKey: clinicAssistantActionKey(patientId, actionId) }),
  });
}

export function useConfirmOperationsAssistantAction() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (actionId: string) => clinicConfirmAssistantAction(actionId),
    onSuccess: (receipt, id) => refreshConfirmedAction(queryClient, operationsAssistantActionKey(id), receipt),
    onSettled: (_data, _error, actionId) => Promise.all([
      queryClient.invalidateQueries({ queryKey: operationsAssistantActionKey(actionId) }),
      // A confirmed step can complete a setup goal.
      queryClient.invalidateQueries({ queryKey: getClinicGetSetupProgressQueryKey() }),
    ]),
  });
}

/** Replaces a proposal with the owner's edit; resolves with the replacement action. */
export function useReviseOperationsAssistantAction() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ actionId, argumentsJson }: { actionId: string; argumentsJson: Record<string, unknown> }) =>
      clinicReviseAssistantAction(actionId, { actionId, arguments: argumentsJson }),
    onSuccess: (replacement, { actionId }) => {
      queryClient.setQueryData(operationsAssistantActionKey(replacement.actionId), replacement);
      return queryClient.invalidateQueries({ queryKey: operationsAssistantActionKey(actionId) });
    },
  });
}

export function useRejectOperationsAssistantAction() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (actionId: string) => clinicRejectAssistantAction(actionId, { actionId }),
    onSettled: (_data, _error, actionId) =>
      queryClient.invalidateQueries({ queryKey: operationsAssistantActionKey(actionId) }),
  });
}

export type { ClinicAssistantActionResponse, RunClinicAssistantResponse };
