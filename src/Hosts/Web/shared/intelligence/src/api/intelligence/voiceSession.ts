import { audioSocketUrl } from "./audioSocketUrl";
import { VoiceProtocol as wire } from "../voiceProtocol";
import { getIntelligenceGetAgentConversationCapabilitiesQueryKey } from "../generated/intelligence/intelligence";
import { acquireMicrophone, releaseMicrophone, capture, sampleRate } from "./microphone";

export type VoicePhase = "idle" | "connecting" | "listening" | "thinking" | "speaking" | "muted" | "failed" | "review";
const maxBuffer = 96000;

export function voiceUrl() {
  const [route] = getIntelligenceGetAgentConversationCapabilitiesQueryKey();
  return audioSocketUrl(route, wire.RouteSuffix);
}

export type VoiceTurn = {
  conversationId: string;
  actions: { id: string; actionType: string }[];
  requiresChat: boolean;
};

const policyViolation = 1008;

type Events = {
  phase: (phase: VoicePhase) => void;
  stream: (stream: MediaStream | null) => void;
  transcript: (text: string) => void;
  caption: (text: string) => void;
  speechEnded: (reason: "finished" | "interrupted") => void;
  readback: (text: string, phrase: string) => void;
  reviewUnavailable: () => void;
  turn: (turn: VoiceTurn) => void;
  scopeRejected: () => void;
  select: (position: number) => void;
  outcome: (accepted: boolean, actionId: string) => void;
  formatReview: (review: unknown) => string | undefined;
};

export class VoiceSession {
  private socket?: WebSocket;
  private context?: AudioContext;
  private stream?: MediaStream;
  private processor?: AudioWorkletNode;
  private closed = false;
  private muted = false;
  private review?: SpeechSynthesisUtterance;
  private playing = new Set<AudioBufferSourceNode>();
  private nextTime = 0;
  private ready = false;
  private deadline?: number;
  private reviewing = false;
  private reviewDeadline?: number;

  constructor(private events: Events) {}

  async start(patient?: string, deviceId?: string, conversation?: string) {
    this.events.phase("connecting");
    try {
      acquireMicrophone(this);
      this.context = new AudioContext({ sampleRate });
      await this.context.resume();
      if (this.closed) return;
      await this.context.audioWorklet.addModule(`/${capture}.js`);
      if (this.closed) return;
      const socket = this.socket = new WebSocket(voiceUrl(), wire.BrowserVersion);
      socket.onopen = () => socket.send(JSON.stringify({ type: wire.Start, patient, conversation }));
      socket.binaryType = "arraybuffer";
      this.deadline = window.setTimeout(() => this.close(true), 20000);
      socket.onerror = () => this.close(true);
      socket.onclose = ({ code }) => {
        if (this.closed) return;
        if (code === policyViolation) this.events.scopeRejected();
        this.close(true);
      };
      socket.onmessage = ({ data }) => {
        if (this.closed) return;
        try {
          if (data instanceof ArrayBuffer) this.play(data);
          else {
            const frame = JSON.parse(data);
            if (frame.type === wire.Ready && !this.ready) {
              this.ready = true;
              window.clearTimeout(this.deadline);
              void this.captureInput(deviceId).catch(() => this.close(true));
            } else this.control(frame);
          }
        } catch { this.close(true); }
      };
    } catch { this.close(true); }
  }

  private async captureInput(deviceId?: string) {
    const stream = await navigator.mediaDevices.getUserMedia({ audio: {
      deviceId: deviceId ? { exact: deviceId } : undefined,
      echoCancellation: true, noiseSuppression: true, channelCount: 1,
    } });
    if (this.closed || document.hidden) {
      stream.getTracks().forEach(track => track.stop());
      this.close(true);
      return;
    }
    this.stream = stream;
    this.events.stream(stream);
    stream.getAudioTracks()[0].onended = () => this.close(true);
    const context = this.context!;
    const node = this.processor = new AudioWorkletNode(context, capture);
    node.port.onmessage = ({ data }) => {
      if (this.closed || this.muted || this.review || !this.socket) return;
      if (this.socket.bufferedAmount > maxBuffer || this.socket.readyState !== WebSocket.OPEN) return this.close(true);
      this.socket.send(data);
    };
    context.createMediaStreamSource(stream).connect(node).connect(context.destination);
    this.events.phase("listening");
  }

  private control(frame: Record<string, unknown>) {
    if (frame.type === wire.Turn) {
      if (typeof frame.conversationId !== "string" || !frame.conversationId ||
          typeof frame.requiresChat !== "boolean" || !Array.isArray(frame.actions) ||
          frame.actions.some(action => !action || typeof action.id !== "string" || typeof action.actionType !== "string"))
        throw new Error("Invalid Voice turn");
      this.events.turn({ conversationId: frame.conversationId, actions: frame.actions, requiresChat: frame.requiresChat });
    }
    if (this.muted && frame.type !== wire.Outcome) return;
    switch (frame.type) {
      case wire.Selection:
        if (typeof frame.position === "number" && Number.isSafeInteger(frame.position)) this.events.select(frame.position);
        break;
      case wire.Interrupted:
        this.flush();
        this.events.speechEnded("interrupted");
        this.events.phase("listening");
        break;
      case wire.Caption:
        if (typeof frame.text === "string" && !this.reviewing) this.events.caption(frame.text);
        break;
      case wire.Transcript:
        if (typeof frame.text === "string" && !this.reviewing) this.events.transcript(frame.text);
        break;
      case wire.Listening:
        if (!this.reviewing) this.events.speechEnded("finished");
        if (!this.playing.size && !this.reviewing && this.stream) this.events.phase("listening");
        break;
      case wire.Thinking:
        if (!this.reviewing) this.events.phase("thinking");
        break;
      case wire.Challenge: {
        this.flush();
        const unavailable = () => {
          this.mute(true);
          this.events.reviewUnavailable();
        };
        const language = frame.fa ? "fa" : "en";
        const voice = window.speechSynthesis?.getVoices().find(v => v.localService && v.lang.startsWith(language));
        if (!voice || typeof frame.phrase !== "string" || typeof frame.summary !== "string" ||
            typeof frame.review !== "string" || frame.review.length > wire.MaximumReviewCharacters) return unavailable();
        let review: unknown;
        try { review = JSON.parse(frame.review); }
        catch { return unavailable(); }
        // Never play the exact approval phrase into the microphone. The user reads it from the review.
        let text: string | undefined;
        try { text = this.events.formatReview(review); }
        catch { return unavailable(); }
        if (typeof text !== "string" || !text.trim()) return unavailable();
        const utterance = this.review = new SpeechSynthesisUtterance(text);
        this.reviewing = true;
        this.events.phase("review");
        utterance.voice = voice;
        utterance.lang = voice.lang;
        utterance.onend = () => {
          if (this.closed || this.review !== utterance) return;
          this.review = undefined;
          this.events.speechEnded("finished");
          this.socket?.send(JSON.stringify({ type: wire.Played }));
          this.reviewDeadline = window.setTimeout(() => this.mute(true), wire.ConfirmationSeconds * 1000);
        };
        utterance.onerror = () => { if (this.review === utterance) unavailable(); };
        this.events.readback(text, frame.phrase);
        try { window.speechSynthesis.speak(utterance); }
        catch { unavailable(); }
        break;
      }
      case wire.Outcome:
        window.clearTimeout(this.reviewDeadline);
        this.reviewing = false;
        if (typeof frame.actionId === "string") this.events.outcome(frame.accepted === true, frame.actionId);
        this.events.phase(this.muted ? "muted" : wire.Listening);
        break;
    }
  }

  private play(data: ArrayBuffer) {
    if (!this.context || this.muted || this.reviewing) return;
    const context = this.context;
    if (this.nextTime - context.currentTime > 8) return this.close(true);
    const samples = new Int16Array(data);
    const source = context.createBufferSource();
    source.buffer = context.createBuffer(1, samples.length, sampleRate);
    source.buffer.getChannelData(0).set(Float32Array.from(samples, sample => sample / 32768));
    source.connect(context.destination);
    this.playing.add(source);
    this.events.phase("speaking");
    source.onended = () => {
      if (this.playing.delete(source) && !this.playing.size) this.events.phase("listening");
    };
    this.nextTime = Math.max(context.currentTime, this.nextTime);
    source.start(this.nextTime);
    this.nextTime += source.buffer.duration;
  }

  private flush() {
    window.clearTimeout(this.reviewDeadline);
    this.playing.forEach(source => source.stop());
    this.playing.clear();
    this.nextTime = 0;
    this.reviewing = false;
    if (this.review) {
      this.review = undefined;
      window.speechSynthesis.cancel();
    }
  }

  mute(muted: boolean) {
    if (this.closed || !this.stream) return;
    this.muted = muted;
    if (muted) this.events.speechEnded("interrupted");
    this.stream.getAudioTracks().forEach(track => { track.enabled = !muted; });
    this.flush();
    this.socket?.send(JSON.stringify({ type: muted ? wire.Mute : wire.Resume }));
    this.events.phase(muted ? "muted" : wire.Listening);
  }

  close(failed = false) {
    if (this.closed) return;
    this.closed = true;
    window.clearTimeout(this.deadline);
    this.flush();
    this.processor?.disconnect();
    this.processor?.port.close();
    this.stream?.getTracks().forEach(track => track.stop());
    this.socket?.close();
    void this.context?.close();
    releaseMicrophone(this);
    this.events.stream(null);
    this.events.phase(failed ? "failed" : "idle");
  }
}
