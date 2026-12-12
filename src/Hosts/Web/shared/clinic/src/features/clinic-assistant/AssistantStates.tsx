"use client";

import { Button, Tooltip } from "@heroui/react";
import { AgentProgress, ChatMessage, ChatMessageActions } from "@heroui-pro/react";
import { AgentTurnActivityStep, type ActiveTurnProvisionalAnswer } from "@vitarish/intelligence";
import { FaIcon } from "@vitarish/ui";
import { useLocalizedText } from "../../localization";

export function AssistantActivity() {
  const { t } = useLocalizedText();
  return (
    <p role="status" className="text-sm text-muted">
      <FaIcon icon="spinner" className="me-2" aria-hidden="true" />
      {t("clinic.clinicAssistant.running")}
    </p>
  );
}

export function AssistantTurnActivity({ steps }: { steps: readonly AgentTurnActivityStep[] }) {
  const { t } = useLocalizedText();
  const labels = {
    [AgentTurnActivityStep.Started]: t("clinic.operationsAssistant.activity.started"),
    [AgentTurnActivityStep.ModelRoundStarted]: t("clinic.operationsAssistant.activity.preparing"),
    [AgentTurnActivityStep.ToolStarted]: t("clinic.operationsAssistant.activity.toolStarted"),
    [AgentTurnActivityStep.ToolCompleted]: t("clinic.operationsAssistant.activity.toolCompleted"),
    [AgentTurnActivityStep.ValidatingResult]: t("clinic.operationsAssistant.activity.validating"),
    [AgentTurnActivityStep.SavingConversation]: t("clinic.operationsAssistant.activity.saving"),
  };
  const title = t("clinic.operationsAssistant.activity.title");
  const latest = steps.at(-1);
  const current = t("clinic.operationsAssistant.activity.current");
  const previous = t("clinic.operationsAssistant.activity.previous");
  return (
    <AgentProgress status="running" defaultExpanded={false}>
      {({ isExpanded }) => (
        <>
          <Tooltip>
            <AgentProgress.Header aria-label={title}>
              <AgentProgress.Title>
                <FaIcon icon="list-check" className="me-2" aria-hidden="true" />
                {title}
              </AgentProgress.Title>
              <AgentProgress.Indicator />
            </AgentProgress.Header>
            <Tooltip.Content>{title}</Tooltip.Content>
          </Tooltip>
          {!isExpanded && (
            <p role="status" aria-atomic="true" className="text-sm text-muted">
              {latest === undefined ? null : labels[latest]}
            </p>
          )}
          <AgentProgress.Content>
            <AgentProgress.List statusLabel={({ status }) => status === "active" ? current : previous}>
              {steps.map((step, index) => (
                <AgentProgress.Task key={index} status={index === steps.length - 1 ? "active" : "complete"}>
                  <AgentProgress.TaskIndicator>
                    {({ status }) => status === "active"
                      ? <FaIcon icon="spinner" className="motion-safe:animate-spin" aria-hidden="true" />
                      : <FaIcon icon="check" aria-hidden="true" />}
                  </AgentProgress.TaskIndicator>
                  <AgentProgress.TaskTitle>{labels[step]}</AgentProgress.TaskTitle>
                </AgentProgress.Task>
              ))}
            </AgentProgress.List>
          </AgentProgress.Content>
        </>
      )}
    </AgentProgress>
  );
}

export function AssistantErrorState({ onRetry, scope = "patient" }: { onRetry?: () => void; scope?: "patient" | "operations" }) {
  const { t } = useLocalizedText();
  const title = scope === "operations" ? t("clinic.operationsAssistant.title") : t("clinic.clinicAssistant.title");
  const error = scope === "operations" ? t("clinic.operationsAssistant.error") : t("clinic.clinicAssistant.error");
  const retry = scope === "operations" ? t("clinic.operationsAssistant.retry") : t("clinic.clinicAssistant.retry");
  return (
    <ChatMessage.Assistant data-kind="Failure">
      <ChatMessage.Avatar
        alt={title}
        fallback="AI"
        show
      />
      <ChatMessage.Body>
        <ChatMessage.Content>
          <p role="alert" className="text-danger">
            <FaIcon icon="circle-exclamation" className="me-2" aria-hidden="true" />
            {error}
          </p>
        </ChatMessage.Content>
        {onRetry ? (
          <ChatMessageActions>
            <ChatMessageActions.Regenerate
              aria-label={retry}
              tooltip={retry}
              onPress={onRetry}
            />
          </ChatMessageActions>
        ) : null}
      </ChatMessage.Body>
    </ChatMessage.Assistant>
  );
}

/**
 * The answer a streamed operations turn is writing, as plain text. It is provisional: the reply that follows replaces
 * it, and nothing actionable renders from it. Repaints are batched upstream and the text is not announced until
 * the final reply, so a screen reader is not interrupted mid-sentence.
 */
export function AssistantProvisionalReply({ answer }: { answer: ActiveTurnProvisionalAnswer }) {
  const { t } = useLocalizedText();
  return (
    <ChatMessage.Assistant data-kind="Provisional">
      <ChatMessage.Avatar alt={t("clinic.operationsAssistant.title")} fallback="AI" show />
      <ChatMessage.Body>
        <ChatMessage.Content>
          <p key={`${answer.turnId}:${answer.messageId}`} dir="auto" aria-live="off" aria-busy="true" className="whitespace-pre-wrap">{answer.text}</p>
        </ChatMessage.Content>
      </ChatMessage.Body>
    </ChatMessage.Assistant>
  );
}

/** A turn that was accepted but whose outcome never arrived: no retry is offered, because the answer may be saved. */
export function AssistantOutcomeUnknownState({ scope = "operations" }: { scope?: "operations" | "patient" }) {
  const { t } = useLocalizedText();
  return (
    <ChatMessage.Assistant data-kind="OutcomeUnknown">
      <ChatMessage.Avatar alt={t(scope === "patient" ? "clinic.clinicAssistant.title" : "clinic.operationsAssistant.title")} fallback="AI" show />
      <ChatMessage.Body>
        <ChatMessage.Content>
          <p role="alert" className="text-foreground">
            <FaIcon icon="circle-exclamation" className="me-2" aria-hidden="true" />
            {t(scope === "patient" ? "clinic.clinicAssistant.outcomeUnknown" : "clinic.operationsAssistant.outcomeUnknown")}
          </p>
        </ChatMessage.Content>
      </ChatMessage.Body>
    </ChatMessage.Assistant>
  );
}
