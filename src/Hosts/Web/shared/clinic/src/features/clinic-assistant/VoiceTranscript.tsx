import { ChatConversation, ChatMessage } from "@heroui-pro/react";
import { Tooltip } from "@heroui/react";
import { useLocalizedText } from "../../localization";

type SpeechState = "streaming" | "finished" | "interrupted";
type VoiceMessage = {
  id: number;
  speaker: "user" | "assistant";
  text: string;
  state: SpeechState;
};

type SpeechEvent =
  | { type: "transcript" | "caption"; text: string }
  | { type: "finished" | "interrupted" | "reset" };

export function updateVoiceTranscript(messages: VoiceMessage[], event: SpeechEvent): VoiceMessage[] {
  const last = messages.at(-1);
  switch (event.type) {
    case "reset":
      return [];
    case "finished":
    case "interrupted":
      return last?.state === "streaming"
        ? [...messages.slice(0, -1), { ...last, state: event.type }]
        : messages;
    case "transcript":
      if (!event.text.trim()) return messages;
      return [
        ...updateVoiceTranscript(messages, { type: "finished" }),
        { id: messages.length, speaker: "user", text: event.text, state: "finished" },
      ];
    case "caption":
      if (!event.text) return messages;
      return last?.state === "streaming"
        ? [...messages.slice(0, -1), { ...last, text: last.text + event.text }]
        : [...messages, { id: messages.length, speaker: "assistant", text: event.text, state: "streaming" }];
  }
}

export function VoiceTranscript({ messages }: { messages: VoiceMessage[] }) {
  const { t } = useLocalizedText();
  const label = (message: VoiceMessage) => t(message.speaker === "user" ? "clinic.voice.userSpeaker" : "clinic.voice.assistantSpeaker");
  return <>
    <ChatConversation className="min-h-0 flex-1 overscroll-y-contain" initial="instant" resize="instant"
      role="region" aria-label={t("clinic.voice.transcript")} tabIndex={0}>
      <ChatConversation.Content className="flex w-full min-w-0 flex-col gap-3 px-1 py-2">
        {messages.map(message => {
          const content = <ChatMessage.Content className="min-w-0">
            <p className="text-xs font-medium">{label(message)}</p>
            <p dir="auto" className="whitespace-pre-wrap wrap-anywhere">{message.text}</p>
            {message.state === "interrupted" && <p className="text-xs text-muted">{t("clinic.voice.interrupted")}</p>}
          </ChatMessage.Content>;
          return message.speaker === "user"
            ? <ChatMessage.User className="rtl:items-start!" key={message.id} role="group" aria-label={label(message)}>
                <ChatMessage.Bubble className="min-w-0 border border-border">{content}</ChatMessage.Bubble>
              </ChatMessage.User>
            : <ChatMessage.Assistant key={message.id} role="group" aria-label={label(message)}>
                <ChatMessage.Body className="min-w-0">{content}</ChatMessage.Body>
              </ChatMessage.Assistant>;
        })}
        <ChatConversation.ScrollAnchor />
      </ChatConversation.Content>
      <Tooltip>
        <ChatConversation.ScrollButton aria-label={t("clinic.assistantWorkspace.latest")} />
        <Tooltip.Content>{t("clinic.assistantWorkspace.latest")}</Tooltip.Content>
      </Tooltip>
    </ChatConversation>
    <div role="log" aria-live="polite" aria-relevant="additions" className="sr-only">
      {messages.filter(message => message.state !== "streaming").map(message => (
        <div key={message.id}>{label(message)}. {message.text}
          {message.state === "interrupted" && ` ${t("clinic.voice.interrupted")}`}
        </div>
      ))}
    </div>
  </>;
}
