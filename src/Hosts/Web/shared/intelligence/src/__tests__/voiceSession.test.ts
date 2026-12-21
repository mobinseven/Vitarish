import { afterEach, expect, it, vi } from "vitest";
import { listenLocally } from "../api/intelligence/localSpeech";
import { VoiceSession } from "../api/intelligence/voiceSession";
import { VoiceProtocol as wire } from "../api/voiceProtocol";
import { acquireMicrophone, releaseMicrophone } from "../api/intelligence/microphone";

const sessions: VoiceSession[] = [];
afterEach(() => {
  sessions.splice(0).forEach(session => session.close());
  vi.unstubAllGlobals();
});

async function setup(formatReview: (review: unknown) => string | undefined = () => undefined) {
  const events = { phase: vi.fn(), stream: vi.fn(), caption: vi.fn(), transcript: vi.fn(), speechEnded: vi.fn(), readback: vi.fn(), reviewUnavailable: vi.fn(), turn: vi.fn(), scopeRejected: vi.fn(), outcome: vi.fn(), select: vi.fn(), formatReview };
  const track = { enabled: true, stop: vi.fn() };
  const stream = { getTracks: () => [track], getAudioTracks: () => [track] };
  const capture = vi.fn(async () => stream);
  vi.stubGlobal("navigator", { mediaDevices: { getUserMedia: capture } });
  const halt = vi.fn();
  const close = vi.fn();
  vi.stubGlobal("AudioContext", class {
    resume = vi.fn();
    close = close;
    audioWorklet = { addModule: vi.fn() };
    createMediaStreamSource = () => ({ connect: () => ({ connect: vi.fn() }) });
    createBufferSource = () => ({ connect: vi.fn(), start: vi.fn(), stop: halt });
    createBuffer = () => ({ duration: 0.1, getChannelData: () => new Float32Array(2) });
    currentTime = 0;
  });
  const port = { onmessage: (_: { data: ArrayBuffer }) => {}, close: vi.fn() };
  vi.stubGlobal("AudioWorkletNode", class { port = port; disconnect = vi.fn(); });
  let socket!: Socket;
  class Socket {
    static OPEN = 1;
    readyState = 1;
    bufferedAmount = 0;
    send = vi.fn();
    close = vi.fn();
    onopen = vi.fn();
    onclose?: (event: { code: number }) => void;
    onmessage = (_event: { data: string | ArrayBuffer }) => {};
    constructor(public url: string) { socket = this; }
  }
  vi.stubGlobal("WebSocket", Socket);
  const session = new VoiceSession(events);
  sessions.push(session);
  await session.start("sample-patient");
  socket.onopen();
  const receive = (type: string, extra = {}) => socket.onmessage({ data: JSON.stringify({ type, ...extra }) });
  return { session, track, port, halt, close, socket, receive, capture, events };
}

it("only captures after authorization, discards buffered speech on interruption and stops hardware on close", async () => {
  const { session, track, port, halt, close, socket, receive, capture } = await setup();
  expect(socket.url).not.toContain("sample-patient");
  expect(capture).not.toHaveBeenCalled();
  receive(wire.Ready);
  await vi.waitFor(() => expect(track).toHaveProperty("onended"));
  const data = new ArrayBuffer(4);
  port.onmessage({ data });
  expect(socket.send).toHaveBeenLastCalledWith(data);
  socket.onmessage({ data });
  receive(wire.Interrupted);
  expect(halt).toHaveBeenCalledOnce();
  session.mute(true);
  expect(track.enabled).toBe(false);
  socket.send.mockClear();
  port.onmessage({ data });
  expect(socket.send).not.toHaveBeenCalled();
  session.close();
  session.close();
  expect(track.stop).toHaveBeenCalledOnce();
  expect(close).toHaveBeenCalledOnce();
  expect(socket.close).toHaveBeenCalledOnce();
});

it("delivers completed input and output chunks independently without replaying tool text", async () => {
  const { events, receive } = await setup();
  const question = "چه روزی وقت خالی داریم؟";
  const followup = "ساعت چند؟";
  const chunks = ["دوشنبه ", "ساعت ۱۰:۳۰"];
  const turn = { conversationId: "voice-test-conversation", actions: [], requiresChat: false };
  receive(wire.Transcript, { text: question });
  receive(wire.Result, { message: "Rewritten request", display: { types: ["legacy"] } });
  receive(wire.Turn, turn);
  for (const text of chunks) receive(wire.Caption, { text });
  receive(wire.Interrupted);
  receive(wire.Transcript, { text: followup });
  receive(wire.Caption, { text: "ساعت ۱۱" });
  receive(wire.Listening);

  expect(events.transcript.mock.calls).toEqual([[question], [followup]]);
  expect(events.caption.mock.calls).toEqual([...chunks.map(text => [text]), ["ساعت ۱۱"]]);
  expect(events.speechEnded.mock.calls).toEqual([["interrupted"], ["finished"]]);
  expect(events.turn).toHaveBeenCalledExactlyOnceWith(turn);
});

it("reports a rejected scope and ignores frames from the closed socket", async () => {
  const { events, receive, socket } = await setup();
  socket.onclose?.({ code: 1008 });
  receive(wire.Transcript, { text: "late speech" });
  expect(events.scopeRejected).toHaveBeenCalledOnce();
  expect(events.phase).toHaveBeenLastCalledWith("failed");
  expect(events.transcript).not.toHaveBeenCalled();
});

it("keeps the confirmation code out of audio and admits speech only after local read-back", async () => {
  const { session, track, port, receive, socket, events } = await setup(review =>
    typeof review === "object" && review !== null && "duration" in review ? `Appointment duration ${String(review.duration)} minutes.` : undefined,
  );
  receive(wire.Ready);
  await vi.waitFor(() => expect(track).toHaveProperty("onended"));
  const speak = vi.fn();
  vi.stubGlobal("speechSynthesis", { getVoices: () => [{ lang: "en", localService: true }], speak });
  vi.stubGlobal("SpeechSynthesisUtterance", class { constructor(public text: string) {} });
  const phrase = "confirm request 1234";
  socket.send.mockClear();
  receive(wire.Challenge, { summary: "Review appointment", review: JSON.stringify({ duration: 30 }), phrase });
  const [utterance] = speak.mock.calls[0];
  expect(utterance.text).toContain("30");
  expect(utterance.text).not.toContain(phrase);
  expect(events.readback).toHaveBeenCalledExactlyOnceWith(utterance.text, phrase);
  const data = new ArrayBuffer(4);
  port.onmessage({ data });
  expect(socket.send).not.toHaveBeenCalled();
  utterance.onend();
  expect(socket.send).toHaveBeenLastCalledWith(JSON.stringify({ type: wire.Played }));
  port.onmessage({ data });
  expect(socket.send).toHaveBeenLastCalledWith(data);
  receive(wire.Outcome, { accepted: true, actionId: "reviewed" });
  expect(events.outcome).toHaveBeenCalledWith(true, "reviewed");
  session.close();
});

it.each([
  { name: "missing safe formatter output", review: JSON.stringify({ patientName: "REDACTED-VOICE-SENTINEL" }), formatter: () => undefined },
  { name: "malformed review JSON", review: "{malformed", formatter: () => "Should not be spoken." },
  { name: "formatter failure", review: "{}", formatter: () => { throw new Error("local formatting failed"); } },
  { name: "review over the protocol limit", review: JSON.stringify({ text: "x".repeat(wire.MaximumReviewCharacters) }), formatter: () => "Should not be spoken." },
])("fails closed for $name without sending Played", async ({ review, formatter }) => {
  const { session, track, receive, socket, events } = await setup(formatter);
  receive(wire.Ready);
  await vi.waitFor(() => expect(track).toHaveProperty("onended"));
  const speak = vi.fn();
  vi.stubGlobal("speechSynthesis", { getVoices: () => [{ lang: "en", localService: true }], speak });
  receive(wire.Challenge, { summary: "Untrusted summary", review, phrase: "display-only phrase" });

  expect(speak).not.toHaveBeenCalled();
  expect(socket.send).not.toHaveBeenCalledWith(JSON.stringify({ type: wire.Played }));
  expect(socket.send).toHaveBeenLastCalledWith(JSON.stringify({ type: wire.Mute }));
  expect(events.readback).not.toHaveBeenCalled();
  expect(events.reviewUnavailable).toHaveBeenCalledOnce();
  session.close();
});

it("plays both sides of a Persian move review larger than the previous limit", async () => {
  const { session, track, receive, socket } = await setup(review => {
    const move = review as { previous: { time: string }; destination: { time: string } };
    return `${move.previous.time} to ${move.destination.time}`;
  });
  receive(wire.Ready);
  await vi.waitFor(() => expect(track).toHaveProperty("onended"));
  const speak = vi.fn();
  vi.stubGlobal("speechSynthesis", { getVoices: () => [{ lang: "en", localService: true }], speak });
  vi.stubGlobal("SpeechSynthesisUtterance", class { onend?: () => void; constructor(public text: string) {} });
  const persianName = "سارا احمدی".repeat(16);
  const review = JSON.stringify({
    previous: { time: "09:30", patient: persianName }, destination: { time: "11:30", patient: persianName },
  }).replace(/[\u0600-\u06ff]/gu, character => `\\u${character.charCodeAt(0).toString(16).padStart(4, "0")}`);
  expect(review.length).toBeGreaterThan(1500);
  expect(review.length).toBeLessThanOrEqual(wire.MaximumReviewCharacters);

  receive(wire.Challenge, { summary: "Move appointment", review, phrase: "display-only phrase" });
  const [utterance] = speak.mock.calls[0];
  expect(utterance.text).toBe("09:30 to 11:30");
  utterance.onend();
  expect(socket.send).toHaveBeenLastCalledWith(JSON.stringify({ type: wire.Played }));
  session.close();
});

it("does not report Played when local review speech is interrupted or errors", async () => {
  const { session, track, receive, socket } = await setup(() => "Verified local review.");
  receive(wire.Ready);
  await vi.waitFor(() => expect(track).toHaveProperty("onended"));
  const speak = vi.fn();
  vi.stubGlobal("SpeechSynthesisUtterance", class { onend?: () => void; onerror?: () => void; constructor(public text: string) {} });
  vi.stubGlobal("speechSynthesis", { getVoices: () => [{ lang: "en", localService: true }], speak, cancel: vi.fn() });
  receive(wire.Challenge, { summary: "Unused", review: "{}", phrase: "display-only phrase" });
  const [utterance] = speak.mock.calls[0];

  receive(wire.Interrupted);
  utterance.onend();
  expect(socket.send).not.toHaveBeenCalledWith(JSON.stringify({ type: wire.Played }));

  receive(wire.Challenge, { summary: "Unused", review: "{}", phrase: "display-only phrase" });
  const [interrupted] = speak.mock.calls[1];
  interrupted.onerror();
  interrupted.onend();
  expect(socket.send).not.toHaveBeenCalledWith(JSON.stringify({ type: wire.Played }));
  session.close();
});

it("never sends action read-back to a remote speech synthesis service", async () => {
  const { events, receive, socket, track } = await setup();
  receive(wire.Ready);
  await vi.waitFor(() => expect(track).toHaveProperty("onended"));
  const speak = vi.fn();
  vi.stubGlobal("speechSynthesis", { getVoices: () => [{ lang: "fa", localService: false }], speak });
  receive(wire.Challenge, { fa: true, summary: "review", review: "{}", phrase: "confirm" });
  expect(speak).not.toHaveBeenCalled();
  expect(events.phase).toHaveBeenLastCalledWith("muted");
  expect(socket.send).toHaveBeenLastCalledWith(JSON.stringify({ type: wire.Mute }));
});

it("reserves capture while connecting and releases it after cancellation", async () => {
  const { session, capture, receive, track } = await setup();
  const other = {};
  expect(() => acquireMicrophone(other)).toThrow();
  receive(wire.Ready);
  expect(capture).toHaveBeenCalledOnce();
  session.close();
  await vi.waitFor(() => expect(track.stop).toHaveBeenCalledOnce());
  acquireMicrophone(other);
  releaseMicrophone(other);
});

it("never opens a network recognizer if the local speech pack is missing", async () => {
  const started = vi.fn();
  const available = vi.fn(async () => "downloadable");
  vi.stubGlobal("SpeechRecognition", class {
    static available = available;
    processLocally = false;
    start = started;
  });
  const close = listenLocally("fa-IR", vi.fn(), vi.fn());
  await Promise.resolve();
  expect(available).toHaveBeenCalledWith({ langs: ["fa-IR"], processLocally: true });
  expect(started).not.toHaveBeenCalled();
  close();
});

it("cancels a local prompt on dismissal and ignores late or interim speech", async () => {
  const receive = vi.fn();
  const abort = vi.fn();
  let deliver!: (event: unknown) => void;
  vi.stubGlobal("SpeechRecognition", class {
    static available = async () => "available";
    processLocally = false;
    onresult!: (event: unknown) => void;
    abort = abort;
    start() { if (this.processLocally) deliver = this.onresult; }
  });
  const close = listenLocally("en-US", vi.fn(), receive);
  await vi.waitFor(() => expect(deliver).toBeTypeOf("function"));
  const other = {};
  expect(() => acquireMicrophone(other)).toThrow();
  deliver({ results: [{ isFinal: false, 0: { transcript: "interim" } }] });
  close();
  deliver({ results: [{ isFinal: true, 0: { transcript: "late" } }] });
  expect(receive).not.toHaveBeenCalled();
  expect(abort).toHaveBeenCalledOnce();
  acquireMicrophone(other);
  releaseMicrophone(other);
});
