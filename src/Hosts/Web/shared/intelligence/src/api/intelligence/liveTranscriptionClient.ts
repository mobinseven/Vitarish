import { audioSocketUrl } from "./audioSocketUrl";
import { DictationProtocol as wire } from "../voiceProtocol";
import { acquireMicrophone, releaseMicrophone, capture, sampleRate } from "./microphone";
import { getIntelligenceGetLiveTranscriptionCapabilitiesQueryKey } from "../generated/intelligence/intelligence";

export const liveTranscriptionSubprotocol = wire.Subprotocol;

export type LiveDictationLifecycle =
  | "idle"
  | "connecting"
  | "recording"
  | "completing"
  | "failed";

export type LiveDictationFailureCode =
  | "CapabilityUnavailable"
  | "InsecureContext"
  | "BrowserUnsupported"
  | "MicrophoneUnavailable"
  | "PermissionDenied"
  | "CodecUnavailable"
  | "NetworkUnavailable"
  | "InvalidStart"
  | "ProtocolViolation"
  | "UnsupportedLanguage"
  | "UnsupportedMediaType"
  | "FrameTooLarge"
  | "PayloadTooLarge"
  | "DurationLimitExceeded"
  | "IdleTimeout"
  | "ProviderUnavailable"
  | "ProviderTimeout"
  | "InvalidAudio"
  | "Cancellation"
  | "UnexpectedFailure";

export interface LiveTranscriptionClientLimits {
  idleTimeoutSeconds: number;
  maxFrameBytes: number;
  maxTotalBytes: number;
}

export interface LiveTranscriptionClientConfiguration {
  language: string;
  limits: LiveTranscriptionClientLimits;
  mimeType: string;
  socketUrl: string;
}

export interface LiveTranscriptionClientCallbacks {
  onFailure: (code: LiveDictationFailureCode) => void;
  onPreview?: (delta: string) => void;
  onSegment: (text: string) => void;
  onStateChange: (state: LiveDictationLifecycle) => void;
}

interface MediaStreamTrackLike {
  stop: () => void;
}

interface MediaStreamLike {
  getTracks: () => MediaStreamTrackLike[];
}

interface MediaRecorderLike {
  ondataavailable: ((event: BlobEvent) => void) | null;
  onerror: ((event: ErrorEvent) => void) | null;
  onstop: ((event: Event) => void) | null;
  state: RecordingState;
  start: (timeslice?: number) => void;
  stop: () => void;
}

interface WebSocketLike {
  onclose: ((event: CloseEvent) => void) | null;
  onerror: ((event: Event) => void) | null;
  onmessage: ((event: MessageEvent<unknown>) => void) | null;
  onopen: ((event: Event) => void) | null;
  bufferedAmount?: number;
  readyState: number;
  close: (code?: number, reason?: string) => void;
  send: (data: string | ArrayBuffer | ArrayBufferView | Blob) => void;
}

export interface LiveTranscriptionBrowserDependencies {
  clearTimer: (timer: number) => void;
  createMediaRecorder: (stream: MediaStreamLike, mimeType: string) => MediaRecorderLike;
  createWebSocket: (url: string, protocol: string) => WebSocketLike;
  getUserMedia: () => Promise<MediaStreamLike>;
  setTimer: (callback: () => void, milliseconds: number) => number;
}

interface RealtimeServerMessage {
  error?: { code?: unknown };
  sequence?: unknown;
  sessionId?: unknown;
  text?: unknown;
  type?: unknown;
}

const webSocketConnecting = 0;
const webSocketOpen = 1;
const knownServerFailureCodes = new Set<LiveDictationFailureCode>([
  "InvalidStart",
  "ProtocolViolation",
  "UnsupportedLanguage",
  "UnsupportedMediaType",
  "FrameTooLarge",
  "PayloadTooLarge",
  "DurationLimitExceeded",
  "IdleTimeout",
  "ProviderUnavailable",
  "ProviderTimeout",
  "InvalidAudio",
  "Cancellation",
  "UnexpectedFailure",
]);

export function getDefaultLiveTranscriptionBrowserDependencies(): LiveTranscriptionBrowserDependencies {
  return {
    clearTimer: (timer) => window.clearTimeout(timer),
    createMediaRecorder: (stream, mimeType) =>
      new MediaRecorder(stream as MediaStream, { audioBitsPerSecond: 32_000, mimeType }),
    createWebSocket: (url, protocol) => new WebSocket(url, protocol),
    getUserMedia: () =>
      navigator.mediaDevices.getUserMedia({
        audio: {
          autoGainControl: true,
          echoCancellation: true,
          noiseSuppression: true,
        },
        video: false,
      }),
    setTimer: (callback, milliseconds) => window.setTimeout(callback, milliseconds),
  };
}

export function getDictationBrowserFailureCode(): LiveDictationFailureCode | null {
  if (typeof window === "undefined" || typeof navigator === "undefined") {
    return "BrowserUnsupported";
  }

  if (!window.isSecureContext) return "InsecureContext";
  if (!navigator.mediaDevices?.getUserMedia || (!supportsPcm() && typeof MediaRecorder === "undefined")) {
    return "BrowserUnsupported";
  }

  if (typeof WebSocket === "undefined") return "BrowserUnsupported";
  return null;
}

function supportsPcm() {
  return typeof AudioContext !== "undefined" && typeof AudioWorkletNode !== "undefined";
}

export function selectSupportedLiveTranscriptionMimeType(
  mimeTypes: readonly string[],
): string | null {
  if (supportsPcm() && mimeTypes.includes(wire.PcmMediaType)) return wire.PcmMediaType;
  if (typeof MediaRecorder === "undefined" || typeof MediaRecorder.isTypeSupported !== "function") {
    return null;
  }

  return mimeTypes.find((mimeType) => mimeType !== wire.PcmMediaType && MediaRecorder.isTypeSupported(mimeType)) ?? null;
}

export function buildLiveTranscriptionSocketUrl(
  apiBaseUrl = process.env.NEXT_PUBLIC_API_BASE_URL ?? "",
  locationOrigin = typeof window === "undefined" ? "" : window.location.origin,
): string {
  const [path] = getIntelligenceGetLiveTranscriptionCapabilitiesQueryKey();
  return audioSocketUrl(path, "", apiBaseUrl, locationOrigin);
}

export class LiveTranscriptionClient {
  private readonly started: Promise<void>;
  private resolveStarted: (() => void) | undefined;
  private rejectStarted: ((error: Error) => void) | undefined;
  private context?: AudioContext;
  private processor?: AudioWorkletNode;
  private recorder: MediaRecorderLike | undefined;
  private socket: WebSocketLike | undefined;
  private stream: MediaStreamLike | undefined;
  private timer: number | undefined;
  private stopPromise: Promise<void> | undefined;
  private resolveRecorderStop: (() => void) | undefined;
  private sendChain: Promise<void> = Promise.resolve();
  private lifecycle: LiveDictationLifecycle = "idle";
  private sessionId: string | undefined;
  private nextSequence = 0;
  private sentBytes = 0;
  private startedOnce = false;
  private terminal = false;

  constructor(
    private readonly configuration: LiveTranscriptionClientConfiguration,
    private readonly callbacks: LiveTranscriptionClientCallbacks,
    private readonly browser: LiveTranscriptionBrowserDependencies =
      getDefaultLiveTranscriptionBrowserDependencies(),
  ) {
    this.started = new Promise<void>((resolve, reject) => {
      this.resolveStarted = resolve;
      this.rejectStarted = reject;
    });
  }

  async start(): Promise<void> {
    if (this.startedOnce) throw new Error("A dictation client can only be started once.");
    this.startedOnce = true;
    this.setLifecycle("connecting");

    try {
      acquireMicrophone(this);
      if (this.configuration.mimeType === wire.PcmMediaType) {
        const context = this.context = new AudioContext({ sampleRate });
        await context.resume();
        if (this.terminal) return await this.started;
        await context.audioWorklet.addModule(`/${capture}.js`);
        if (this.terminal) return await this.started;
      }
      this.stream = await this.browser.getUserMedia();
      if (this.terminal) {
        this.stopTracks();
        return await this.started;
      }

      if (this.context) {
        const stream = this.stream as MediaStream;
        stream.getAudioTracks()[0].onended = () => this.fail("MicrophoneUnavailable");
        this.processor = new AudioWorkletNode(this.context, capture);
        this.processor.onprocessorerror = () => this.fail("InvalidAudio");
        this.processor.port.onmessage = ({ data }: MessageEvent<ArrayBuffer>) => {
          if (this.lifecycle !== "recording" || this.terminal) return;
          if (!this.socket || (this.socket.bufferedAmount ?? 0) > sampleRate * 4) {
            this.fail("NetworkUnavailable");
            return;
          }
          this.enqueueAudio(data);
        };
      } else {
        // Older Main deployments advertise WebM until the release switches over.
        this.recorder = this.browser.createMediaRecorder(this.stream, this.configuration.mimeType);
        this.recorder.ondataavailable = (event) => this.enqueueAudio(event.data);
        this.recorder.onerror = () => this.fail("InvalidAudio");
      }

      this.socket = this.browser.createWebSocket(
        this.configuration.socketUrl,
        liveTranscriptionSubprotocol,
      );
      this.socket.onopen = () => this.sendStart();
      this.socket.onmessage = (event) => this.handleMessage(event.data);
      this.socket.onerror = () => this.fail("NetworkUnavailable");
      this.socket.onclose = () => {
        if (!this.terminal) this.fail("NetworkUnavailable");
      };
      this.armTimer(
        "NetworkUnavailable",
        Math.max(5, this.configuration.limits.idleTimeoutSeconds + 2),
      );
    } catch (error: unknown) {
      this.fail(toBrowserFailureCode(error));
    }

    return await this.started;
  }

  stop(): Promise<void> {
    if (this.stopPromise) return this.stopPromise;
    if (this.lifecycle !== "recording" || this.terminal) return Promise.resolve();

    this.setLifecycle("completing");
    this.armTimer(
      "NetworkUnavailable",
      Math.max(5, this.configuration.limits.idleTimeoutSeconds + 2),
    );
    this.stopPromise = this.stopAndFlushAsync();
    return this.stopPromise;
  }

  dispose(): void {
    if (this.terminal) {
      this.cleanup();
      return;
    }

    this.terminal = true;
    this.rejectStarted?.(new Error("Live transcription was canceled."));
    this.resolveRecorderStop?.();
    this.cleanup();
  }

  private sendStart(): void {
    if (this.terminal || this.lifecycle !== "connecting" || !this.socket) return;
    try {
      this.socket.send(JSON.stringify({
        language: this.configuration.language,
        mimeType: this.configuration.mimeType,
        type: wire.Start,
      }));
    } catch {
      this.fail("NetworkUnavailable");
    }
  }

  private handleMessage(data: unknown): void {
    if (this.terminal || typeof data !== "string") {
      if (!this.terminal) this.fail("ProtocolViolation");
      return;
    }

    let message: RealtimeServerMessage;
    try {
      const parsed: unknown = JSON.parse(data);
      if (!parsed || typeof parsed !== "object") throw new Error("Invalid message.");
      message = parsed as RealtimeServerMessage;
    } catch {
      this.fail("ProtocolViolation");
      return;
    }

    if (typeof message.type !== "string" || typeof message.sessionId !== "string") {
      this.fail("ProtocolViolation");
      return;
    }

    if (message.type === wire.Started) {
      this.handleStarted(message.sessionId);
      return;
    }

    if (this.sessionId && message.sessionId !== this.sessionId) {
      this.fail("ProtocolViolation");
      return;
    }

    if (message.type === wire.Segment || message.type === wire.Preview) {
      this.handleSegment(message);
    } else if (message.type === wire.Completed) {
      this.handleCompleted();
    } else if (message.type === wire.Failed || message.type === wire.Canceled) {
      this.fail(readServerFailureCode(message));
    } else {
      this.fail("ProtocolViolation");
    }
  }

  private handleStarted(sessionId: string): void {
    if (this.lifecycle !== "connecting" || this.sessionId || !sessionId || (!this.recorder && !this.processor)) {
      this.fail("ProtocolViolation");
      return;
    }

    this.sessionId = sessionId;
    this.clearTimer();
    try {
      if (this.context && this.processor) {
        this.context.createMediaStreamSource(this.stream as MediaStream)
          .connect(this.processor).connect(this.context.destination);
      } else this.recorder?.start(1_000);
    } catch {
      this.fail("CodecUnavailable");
      return;
    }

    this.setLifecycle("recording");
    this.resolveStarted?.();
  }

  private handleSegment(message: RealtimeServerMessage): void {
    if (
      (this.lifecycle !== "recording" && this.lifecycle !== "completing")
      || typeof message.sequence !== "number"
      || !Number.isSafeInteger(message.sequence)
      || message.sequence !== this.nextSequence
      || typeof message.text !== "string"
      || !(message.type === wire.Preview ? message.text : message.text.trim())
    ) {
      this.fail("ProtocolViolation");
      return;
    }

    try {
      if (message.type === wire.Preview) {
        this.callbacks.onPreview?.(message.text);
        return;
      }
      this.nextSequence += 1;
      this.callbacks.onSegment(message.text.trim());
    } catch {
      this.fail("UnexpectedFailure");
    }
  }

  private handleCompleted(): void {
    if (this.lifecycle !== "completing") {
      this.fail("ProtocolViolation");
      return;
    }

    this.terminal = true;
    this.clearTimer();
    this.cleanup();
    this.setLifecycle("idle");
  }

  private enqueueAudio(frame: Blob | ArrayBuffer): void {
    if (this.terminal) return;

    this.sendChain = this.sendChain
      .then(async () => {
        const audio = frame instanceof ArrayBuffer ? frame : await frame.arrayBuffer();
        if (this.terminal || audio.byteLength === 0) return;
        if (this.sentBytes + audio.byteLength > this.configuration.limits.maxTotalBytes) {
          this.fail("PayloadTooLarge");
          return;
        }

        this.sentBytes += audio.byteLength;
        for (
          let offset = 0;
          offset < audio.byteLength;
          offset += this.configuration.limits.maxFrameBytes
        ) {
          if (this.terminal) return;
          if (!this.socket || this.socket.readyState !== webSocketOpen) {
            throw new Error("The dictation socket is unavailable.");
          }

          this.socket.send(audio.slice(
            offset,
            Math.min(offset + this.configuration.limits.maxFrameBytes, audio.byteLength),
          ));
        }
      })
      .catch(() => this.fail("NetworkUnavailable"));
  }

  private async stopAndFlushAsync(): Promise<void> {
    if (this.context) this.stopTracks();
    const recorder = this.recorder;
    if (recorder && recorder.state !== "inactive") {
      await new Promise<void>((resolve) => {
        this.resolveRecorderStop = resolve;
        recorder.onstop = () => {
          this.resolveRecorderStop = undefined;
          resolve();
        };
        try {
          recorder.stop();
        } catch {
          this.resolveRecorderStop = undefined;
          resolve();
          this.fail("InvalidAudio");
        }
      });
    }

    await this.sendChain;
    if (this.terminal) return;
    if (!this.socket || this.socket.readyState !== webSocketOpen) {
      this.fail("NetworkUnavailable");
      return;
    }

    try {
      this.socket.send(JSON.stringify({ type: wire.Stop }));
    } catch {
      this.fail("NetworkUnavailable");
    }
  }

  private fail(code: LiveDictationFailureCode): void {
    if (this.terminal) return;
    this.terminal = true;
    this.clearTimer();
    this.rejectStarted?.(new Error(`Live transcription failed: ${code}`));
    this.resolveRecorderStop?.();
    this.callbacks.onFailure(code);
    this.cleanup();
    this.setLifecycle("failed");
  }

  private setLifecycle(lifecycle: LiveDictationLifecycle): void {
    this.lifecycle = lifecycle;
    this.callbacks.onStateChange(lifecycle);
  }

  private armTimer(code: LiveDictationFailureCode, seconds: number): void {
    this.clearTimer();
    this.timer = this.browser.setTimer(() => this.fail(code), seconds * 1_000);
  }

  private clearTimer(): void {
    if (this.timer === undefined) return;
    this.browser.clearTimer(this.timer);
    this.timer = undefined;
  }

  private stopTracks(): void {
    this.processor?.port.close();
    this.processor?.disconnect();
    this.processor = undefined;
    if (this.context) {
      void this.context.close().catch(() => this.fail("InvalidAudio"));
      this.context = undefined;
    }
    releaseMicrophone(this);
    for (const track of this.stream?.getTracks() ?? []) track.stop();
    this.stream = undefined;
  }

  private cleanup(): void {
    this.clearTimer();
    if (this.recorder) {
      this.recorder.ondataavailable = null;
      this.recorder.onerror = null;
      this.recorder.onstop = null;
      if (this.recorder.state !== "inactive") {
        try {
          this.recorder.stop();
        } catch {
          // The recorder may already be stopping; tracks are still released below.
        }
      }
    }

    this.resolveRecorderStop?.();
    this.resolveRecorderStop = undefined;
    this.stopTracks();
    if (this.socket) {
      this.socket.onopen = null;
      this.socket.onmessage = null;
      this.socket.onerror = null;
      this.socket.onclose = null;
      if (
        this.socket.readyState === webSocketConnecting
        || this.socket.readyState === webSocketOpen
      ) {
        try {
          this.socket.close(1_000, "Live transcription ended.");
        } catch {
          // Closing is best-effort after the terminal client state is already stable.
        }
      }
    }
  }
}

function readServerFailureCode(message: RealtimeServerMessage): LiveDictationFailureCode {
  const code = message.error?.code;
  return typeof code === "string"
    && knownServerFailureCodes.has(code as LiveDictationFailureCode)
    ? code as LiveDictationFailureCode
    : "UnexpectedFailure";
}

function toBrowserFailureCode(error: unknown): LiveDictationFailureCode {
  const name = typeof error === "object" && error !== null && "name" in error
    ? String((error as { name: unknown }).name)
    : "";
  if (name === "NotAllowedError" || name === "SecurityError") return "PermissionDenied";
  if (
    name === "NotFoundError"
    || name === "NotReadableError"
    || name === "OverconstrainedError"
    || name === "AbortError"
  ) {
    return "MicrophoneUnavailable";
  }

  if (name === "NotSupportedError") return "CodecUnavailable";
  return "BrowserUnsupported";
}
