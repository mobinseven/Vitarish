import { once } from "node:events";
import { randomUUID } from "node:crypto";
import { OpenAIRealtimeWebSocket } from "@openai/agents/realtime";
import type { Page } from "@playwright/test";
import { WebSocket, WebSocketServer } from "ws";
import { authorized, connectVoice, providerSessionUpdated } from "../../apps/agent-runtime/src/voice";
import { VoiceProtocol } from "../../shared/intelligence/src/api/voiceProtocol";

declare global {
  interface Window {
    voiceProof: {
      speak: () => Promise<void>;
      reviewText: () => string | undefined;
      finishReview: () => void;
    };
  }
}

/** Replaces the OpenAI transport. Browser PCM must traverse the real relay and runtime before a turn is emitted. */
export async function startVoiceProvider(port: number, sharedSecret: string) {
  const provider = new WebSocketServer({ host: "127.0.0.1", port: 0 });
  await once(provider, "listening");
  const address = provider.address();
  if (!address || typeof address === "string") throw new Error("Missing stub provider address.");

  const runtime = new WebSocketServer({
    host: "127.0.0.1", port, maxPayload: 65536, perMessageDeflate: false,
    verifyClient: ({ req }: { req: import("node:http").IncomingMessage }) =>
      !req.headers.origin && req.headers["sec-websocket-protocol"] === VoiceProtocol.Version &&
      authorized(req.headers.authorization, sharedSecret),
  });
  const close = async () => {
    for (const server of [runtime, provider]) {
      for (const socket of server.clients) socket.terminate();
      await new Promise<void>(resolve => server.close(() => resolve()));
    }
  };
  let utterance: { transcript: string; delegation?: string; sent: () => void } | undefined;
  let delayedTranscript: ((text: string) => void) | undefined;
  provider.on("connection", (socket) => {
    const emit = (event: object) => socket.send(JSON.stringify({ event_id: randomUUID(), ...event }));
    let clinicTool: string | undefined;
    socket.on("message", bytes => {
      const event = JSON.parse(bytes.toString());
      if (event.type === "input_audio_buffer.clear") emit({ type: "input_audio_buffer.cleared" });
      if (event.type === "session.update") {
        clinicTool = event.session.tools?.find((tool: { parameters?: { properties?: { message?: unknown } } }) =>
          tool.parameters?.properties?.message)?.name;
        emit({ type: providerSessionUpdated, session: event.session });
      }
      if (event.type !== "input_audio_buffer.append" || !utterance ||
          !Buffer.from(event.audio, "base64").some(byte => byte !== 0)) return;
      const { transcript, delegation, sent } = utterance;
      utterance = undefined;
      const itemId = randomUUID();
      delayedTranscript = text => {
        emit({ type: "conversation.item.input_audio_transcription.completed", item_id: itemId, content_index: 0, transcript: text });
        emit({ type: "input_audio_buffer.speech_stopped", item_id: itemId, audio_end_ms: 120 });
      };
      emit({ type: "input_audio_buffer.speech_started", item_id: itemId, audio_start_ms: 0 });
      emit({ type: "input_audio_buffer.speech_stopped", item_id: itemId, audio_end_ms: 120 });
      emit({ type: "conversation.item.input_audio_transcription.completed", item_id: itemId, content_index: 0, transcript });
      if (delegation) {
        if (!clinicTool) {
          socket.terminate();
          return;
        }
        emit({ type: "response.output_item.done", response_id: randomUUID(), output_index: 0, item: {
          type: "function_call", id: randomUUID(), call_id: randomUUID(), name: clinicTool,
          status: "completed", arguments: JSON.stringify({ message: delegation }),
        } });
      }
      sent();
    });
  });
  runtime.on("connection", socket => {
    const transport = new OpenAIRealtimeWebSocket({
      createWebSocket: async () => new WebSocket(`ws://127.0.0.1:${address.port}`),
    });
    void connectVoice(socket, "e2e-provider", "e2e-model", transport).catch(() => socket.terminate());
  });
  try {
    await once(runtime, "listening");
  } catch (error) {
    await close();
    throw error;
  }
  return {
    close,
    dropRelay() {
      for (const socket of runtime.clients) socket.terminate();
    },
    transcribeEarlierUtterance(text: string) {
      if (!delayedTranscript) throw new Error("No earlier audio item was captured.");
      delayedTranscript(text);
    },
    async speak(page: Page, transcript: string, delegation?: string) {
      if (utterance) throw new Error("The previous PCM turn is still pending.");
      const sent = new Promise<void>(resolve => { utterance = { transcript, delegation, sent: resolve }; });
      const timer = AbortSignal.timeout(6000);
      const timeout = once(timer, "abort").then(() => { throw new Error("Provider received no microphone PCM."); });
      try {
        await Promise.all([
          page.evaluate(() => window.voiceProof.speak()),
          Promise.race([sent, timeout]),
        ]);
      } finally {
        utterance = undefined;
      }
    },
  };
}

/** Supplies a real MediaStream/AudioWorklet input and a controllable local-device read-back boundary. */
export function installVoiceDevices(page: Page) {
  return page.addInitScript(() => {
    let audio: AudioContext;
    let microphone: MediaStreamAudioDestinationNode;
    let review: SpeechSynthesisUtterance | undefined;
    Object.defineProperty(navigator.mediaDevices, "getUserMedia", { value: async () => {
      audio = new AudioContext();
      await audio.resume();
      microphone = audio.createMediaStreamDestination();
      return microphone.stream;
    } });
    const voice = { localService: true, lang: "fa-IR" } as SpeechSynthesisVoice;
    const NativeUtterance = window.SpeechSynthesisUtterance;
    window.SpeechSynthesisUtterance = class extends NativeUtterance {
      constructor(text?: string) {
        super(text);
        // The native setter only accepts an OS voice. Keep native events and replace the device property.
        Object.defineProperty(this, "voice", { writable: true });
      }
    };
    Object.defineProperties(window.speechSynthesis, {
      getVoices: { value: () => [voice] },
      speak: { value: (utterance: SpeechSynthesisUtterance) => { review = utterance; } },
      cancel: { value: () => { review = undefined; } },
    });
    Object.assign(window, {
      voiceProof: {
        speak: async () => {
          const tone = audio.createOscillator();
          tone.connect(microphone);
          const ended = new Promise<void>(resolve => { tone.onended = () => resolve(); });
          tone.start();
          tone.stop(audio.currentTime + 0.12);
          await ended;
        },
        reviewText: () => review?.text,
        finishReview: () => {
          if (!review) throw new Error("The local review did not start.");
          const finished = review;
          review = undefined;
          finished.dispatchEvent(new SpeechSynthesisEvent("end", { utterance: finished }));
        },
      },
    });
  });
}
