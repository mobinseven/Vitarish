import { VoiceProtocol as wire } from "../../../shared/intelligence/src/api/voiceProtocol";
import { once } from "node:events";
import { OpenAIRealtimeWebSocket } from "@openai/agents/realtime";
import { WebSocket, WebSocketServer } from "ws";
import { expect, it } from "vitest";
import { authorized, connectVoice, providerSessionUpdated } from "./voice";

it("denies missing or mismatched private service authorization", () => {
  expect(authorized(undefined, undefined)).toBe(false);
  expect(authorized("Bearer other", "mock")).toBe(false);
  expect(authorized("Bearer mock", "mock")).toBe(true);
});

async function openVoiceSockets() {
  const server = new WebSocketServer({ host: "127.0.0.1", port: 0 });
  await once(server, "listening");
  const address = server.address();
  if (typeof address === "string" || !address) throw new Error("Missing local socket");
  const url = `ws://127.0.0.1:${address.port}`;
  const connected = once(server, "connection");
  const main = new WebSocket(url);
  const [runtime] = await connected;
  const providerConnected = once(server, "connection");
  const transport = new OpenAIRealtimeWebSocket({ createWebSocket: async () => new WebSocket(url) });
  const frames: string[] = [];
  main.on("message", data => frames.push(data.toString()));
  const start = connectVoice(runtime, "local-only", "local-model", transport);
  const [provider] = await providerConnected;
  const requests: Array<{
    type: string;
    audio?: string;
    session?: { audio?: { input?: Record<string, unknown>; output?: Record<string, unknown> } };
  }> = [];
  provider.on("message", (data: Buffer) => requests.push(JSON.parse(data.toString())));
  const close = () => {
    main.terminate();
    for (const socket of server.clients) socket.terminate();
    server.close();
  };
  return { main, provider, frames, requests, start, close };
}

it("waits for provider audio configuration before forwarding PCM, captions and interruption", async () => {
  const { main, provider, frames, requests, start, close } = await openVoiceSockets();
  try {
    const update = () => requests.find(item => item.type === "session.update")?.session;
    await expect.poll(update).toBeDefined();
    const ready = JSON.stringify({ type: wire.Ready, [wire.FreshApprovalProperty]: true });
    expect(frames).not.toContain(ready);
    provider.send(JSON.stringify({ type: providerSessionUpdated, event_id: "configured", session: update() }));
    await start;
    await expect.poll(() => frames).toContain(ready);
    const pcm = Buffer.from([1, 0, 2, 0]);
    main.send(pcm);
    await expect.poll(() => requests.find(item => item.type === "input_audio_buffer.append")?.audio)
      .toBe(pcm.toString("base64"));
    provider.send(JSON.stringify({ type: "response.output_audio_transcript.delta", event_id: "a", response_id: "r",
      item_id: "i", output_index: 0, content_index: 0, delta: "سلام" }));
    await expect.poll(() => frames).toContain(JSON.stringify({ type: wire.Caption, text: "سلام" }));
    provider.send(JSON.stringify({ type: "response.output_audio.delta", event_id: "b", response_id: "r",
      item_id: "i", output_index: 0, content_index: 0, delta: pcm.toString("base64") }));
    await expect.poll(() => frames).toContain(pcm.toString());
    provider.send(JSON.stringify({ type: "input_audio_buffer.speech_started", event_id: "c", item_id: "u", audio_start_ms: 0 }));
    await expect.poll(() => frames).toContain(JSON.stringify({ type: wire.Interrupted }));
    const message = "prepare an appointment";
    provider.send(JSON.stringify({ type: "response.output_item.done", event_id: "d", response_id: "tool-response",
      output_index: 0, item: { type: "function_call", id: "tool-item", call_id: "call", name: "ask_clinic",
        status: "completed", arguments: JSON.stringify({ message }) } }));
    await expect.poll(() => frames).toContain(JSON.stringify({ type: wire.Ask, message }));
    main.send(JSON.stringify({ type: wire.Reply, answer: "proposal", review: true }));
    await expect.poll(() => requests.some(item => item.type === "conversation.item.create")).toBe(true);
    const text = "confirm request 1234";
    main.send(JSON.stringify({ type: wire.Played }));
    await expect.poll(() => requests.some(item => item.type === "input_audio_buffer.clear")).toBe(true);
    provider.send(JSON.stringify({ type: "input_audio_buffer.cleared", event_id: "cleared" }));
    provider.send(JSON.stringify({ type: "conversation.item.input_audio_transcription.completed", event_id: "e",
      item_id: "u", content_index: 0, transcript: text }));
    await expect.poll(() => frames).toContain(JSON.stringify({ type: wire.Transcript, text, [wire.FreshApprovalProperty]: false }));
    provider.send(JSON.stringify({ type: "input_audio_buffer.speech_started", event_id: "fresh", item_id: "approval", audio_start_ms: 1000 }));
    provider.send(JSON.stringify({ type: "conversation.item.input_audio_transcription.completed", event_id: "approval-transcript",
      item_id: "approval", content_index: 0, transcript: text }));
    await expect.poll(() => frames).toContain(JSON.stringify({ type: wire.Transcript, text, [wire.FreshApprovalProperty]: true }));
    main.send(JSON.stringify({ type: wire.Mute }));
    await expect.poll(() => requests.filter(item => item.type === "input_audio_buffer.clear")).toHaveLength(2);
  } finally {
    close();
  }
});

it("closes the browser relay if the provider disables input transcription", async () => {
  const { main, provider, frames, requests, start, close } = await openVoiceSockets();
  try {
    const update = () => requests.find(item => item.type === "session.update")?.session;
    await expect.poll(update).toBeDefined();
    const disconnected = once(main, "close");
    const configured = update();
    provider.send(JSON.stringify({
      type: providerSessionUpdated,
      event_id: "incompatible",
      session: { ...configured, audio: { ...configured?.audio, input: { ...configured?.audio?.input, transcription: null } } },
    }));
    await disconnected;
    await start;
    expect(frames).toEqual([]);
  } finally {
    close();
  }
});
