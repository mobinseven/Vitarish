"use client";

import { useLayoutEffect, useRef, type CSSProperties, type ReactNode } from "react";
import { Tooltip } from "@heroui/react";
import { PromptInput } from "@heroui-pro/react/prompt-input";
import { FaIcon } from "../icons/FaIcon";
import type { ChatTextDirection } from "./types";

export interface ChatPromptInputProps {
  actions?: ReactNode;
  context?: ReactNode;
  direction?: ChatTextDirection;
  footer?: ReactNode;
  helperIcon?: ReactNode;
  helperText?: ReactNode;
  isPending?: boolean;
  isSendDisabled?: boolean;
  label: string;
  onChange: (value: string) => void;
  onSubmit: (value: string) => void;
  placeholder: string;
  stop?: { label: string; onPress: () => void; isPending?: boolean };
  submitLabel: string;
  toolbarStart?: ReactNode;
  value: string;
}

export function ChatPromptInput({
  actions,
  context,
  direction,
  footer,
  helperIcon,
  helperText,
  isPending = false,
  isSendDisabled = false,
  label,
  onChange,
  onSubmit,
  placeholder,
  stop,
  submitLabel,
  toolbarStart,
  value,
}: ChatPromptInputProps) {
  const canSend = value.trim().length > 0;
  const activeStop = isPending ? stop : undefined;
  const actionLabel = activeStop?.label ?? submitLabel;
  const prompt = useRef<HTMLDivElement>(null);
  const primaryAction = useRef<HTMLButtonElement>(null);
  const restoreDraftFocus = useRef(false);
  const toolbarEndStyle: CSSProperties | undefined =
    direction === "rtl"
      ? { marginInlineStart: "auto", marginLeft: 0 }
      : undefined;

  const handleSubmit = () => {
    if (isPending || isSendDisabled || !canSend) return;
    onSubmit(value);
  };

  const handleStop = () => {
    if (!activeStop || activeStop.isPending) return;
    restoreDraftFocus.current = document.activeElement === primaryAction.current;
    activeStop.onPress();
  };

  useLayoutEffect(() => {
    if (isPending || !restoreDraftFocus.current) return;
    restoreDraftFocus.current = false;
    if (document.activeElement === document.body || document.activeElement === primaryAction.current) {
      prompt.current?.querySelector("textarea")?.focus({ preventScroll: true });
    }
  }, [isPending]);

  return (
    <PromptInput
      ref={prompt}
      layout="compact"
      status={activeStop ? "streaming" : "ready"}
      maxHeight="min(10rem, var(--vitarish-agent-draft-maximum, 24dvh))"
      value={value}
      variant="primary"
      onSubmit={handleSubmit}
      onStop={activeStop ? handleStop : undefined}
      onValueChange={onChange}
    >
      {context}
      <PromptInput.Shell>
        <PromptInput.Content>
          <PromptInput.TextArea
            aria-label={label}
            disabled={isPending}
            placeholder={placeholder}
          />
        </PromptInput.Content>
        <PromptInput.Toolbar>
          <PromptInput.ToolbarStart>
            {toolbarStart}
            {helperText && (
              <span className="flex min-w-0 items-center gap-2 text-xs text-muted">
                {helperIcon}
                <span className="truncate">{helperText}</span>
              </span>
            )}
          </PromptInput.ToolbarStart>
          <PromptInput.ToolbarEnd style={toolbarEndStyle}>
            {actions}
            <Tooltip>
              <PromptInput.Send
                ref={primaryAction}
                aria-label={actionLabel}
                aria-busy={activeStop?.isPending || undefined}
                isDisabled={activeStop ? Boolean(activeStop.isPending) : isPending || isSendDisabled || !canSend}
              >
                {activeStop ? <FaIcon icon="stop" aria-hidden="true" /> : <FaIcon icon="arrow-up" aria-hidden="true" />}
              </PromptInput.Send>
              <Tooltip.Content>{actionLabel}</Tooltip.Content>
            </Tooltip>
          </PromptInput.ToolbarEnd>
        </PromptInput.Toolbar>
      </PromptInput.Shell>
      {footer && <PromptInput.Footer>{footer}</PromptInput.Footer>}
    </PromptInput>
  );
}
