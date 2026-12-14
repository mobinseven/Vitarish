"use client";

import { useRef, type ReactNode } from "react";
import {
  appendConfirmedTranscript,
  useLiveDictation,
} from "../hooks/useLiveDictation";
import { LiveDictation } from "./LiveDictation";
import { ChatPromptInput, type ChatPromptInputProps, type ChatTextDirection } from "@vitarish/ui";

export interface AgentConversationComposerProps {
  actions?: ReactNode;
  context?: ReactNode;
  direction?: ChatTextDirection;
  /** Offer voice dictation; off where the person cannot use it yet, so no capability check or notice appears. */
  dictation?: boolean;
  enabled?: boolean;
  footer?: ReactNode;
  helperIcon?: ReactNode;
  helperText?: ReactNode;
  isPending?: boolean;
  label: string;
  onChange: (value: string) => void;
  onSubmit: (value: string) => void | Promise<void>;
  placeholder: string;
  preferredLanguage: string;
  sessionKey: string;
  stop?: ChatPromptInputProps["stop"];
  submitLabel: string;
  toolbarStart?: ReactNode;
  value: string;
}

export function AgentConversationComposer({
  actions,
  context,
  direction,
  dictation: offersDictation = true,
  enabled = true,
  footer,
  helperIcon,
  helperText,
  isPending = false,
  label,
  onChange,
  onSubmit,
  placeholder,
  preferredLanguage,
  sessionKey,
  stop,
  submitLabel,
  toolbarStart,
  value,
}: AgentConversationComposerProps) {
  const valueRef = useRef(value);
  valueRef.current = value;
  const dictation = useLiveDictation({
    enabled: offersDictation && enabled && !isPending,
    onSegment: (segment) => {
      const nextValue = appendConfirmedTranscript(valueRef.current, segment);
      valueRef.current = nextValue;
      onChange(nextValue);
    },
    preferredLanguage,
    sessionKey,
  });

  return (
    <ChatPromptInput
      actions={
        <>
          {offersDictation ? <LiveDictation controller={dictation} /> : null}
          {actions}
        </>
      }
      context={dictation.preview ? (
        <>
          {context}
          <p dir="auto" className="max-h-28 overflow-auto whitespace-pre-wrap text-sm text-muted">
            {dictation.preview}
          </p>
        </>
      ) : context}
      direction={direction}
      footer={footer}
      helperIcon={helperIcon}
      helperText={helperText}
      isPending={isPending}
      isSendDisabled={dictation.isActive}
      label={label}
      placeholder={placeholder}
      stop={stop}
      submitLabel={submitLabel}
      toolbarStart={toolbarStart}
      value={value}
      onChange={onChange}
      onSubmit={onSubmit}
    />
  );
}
