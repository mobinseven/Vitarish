/**
 * Runs the production run path against the real Agents SDK Runner, tool wrapper and result parsing. Only the
 * provider model beneath the runtime's budget wrapper is scripted, so these tests see exactly what the SDK does
 * with usage, tool errors, model resolution per round and structured output.
 */
import { NextRequest } from "next/server";
import { agentEnvelopeCanonical, base64UrlHmac, signAgentCallback } from "../../../../../../../../tests/e2e/agentCallback";
import { twoHostE2eAgentSharedSecretEnvironmentKey, twoHostE2eSignedCallbackFixtureEnvironmentKey } from "../../../../../../../../scripts/two-host-e2e-artifacts.mjs";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

interface ScriptedRound {
  output: unknown[];
  /** Raw text chunks of the streamed round; defaults to none. */
  chunks?: string[];
  /** Usage the provider reported; the SDK adapter normalizes an omitted usage to these zeros. */
  totalTokens?: number;
}

const scenario = vi.hoisted(() => ({
  rounds: [] as unknown[],
  calls: 0,
  inputs: [] as unknown[],
}));

vi.mock("@openai/agents", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@openai/agents")>();
  const scripted = () => {
    const next = () => {
      const round = scenario.rounds[scenario.calls] as ScriptedRound | undefined;
      scenario.calls += 1;
      if (!round) throw new Error("The scripted model has no further round.");
      const total = round.totalTokens ?? 0;
      return { round, usage: { inputTokens: total, outputTokens: 0, totalTokens: total, inputTokensDetails: {}, outputTokensDetails: {} } };
    };
    return {
      getResponse: async (request: { input: unknown }) => {
        scenario.inputs.push(request.input);
        const { round, usage } = next();
        return { usage: new actual.Usage(usage), output: round.output, responseId: "r" };
      },
      getStreamedResponse: async function* (request: { input: unknown }) {
        scenario.inputs.push(request.input);
        const { round, usage } = next();
        for (const delta of round.chunks ?? []) yield { type: "output_text_delta", delta };
        yield { type: "response_done", response: { id: "r", usage, output: round.output } };
      },
    };
  };
  return { ...actual, OpenAIProvider: class { getModel() { return scripted(); } } };
});

import { POST as bufferedPost } from "./route";
import { POST as streamedPost } from "./stream/route";
import { agentRunFailureWire, AgentRunFailure } from "./failure-codes";
import { AgentRunFrameKind, AgentRunStage, type AgentRunFrame } from "./stream-frames";

const sharedSecret = "test-shared-secret";
const practiceId = "11111111-1111-4111-8111-111111111111";
const maxTokens = 10_000;
const answerField = "answer";
const toolName = "lookup";
const modelCallLog = "Agent model call completed";
const tokenLimit = agentRunFailureWire[AgentRunFailure.TokenLimitExceeded].code;
const toolLimit = agentRunFailureWire[AgentRunFailure.ToolCallLimitExceeded].code;
const providerFailure = agentRunFailureWire[AgentRunFailure.ProviderFailure].code;

const toolCall = (callId: string) => ({ type: "function_call", callId, name: toolName, arguments: "{}", status: "completed" });
const message = (text: string) => ({ type: "message", role: "assistant", status: "completed", content: [{ type: "output_text", text }] });
const resultSchema = { type: "object", properties: { [answerField]: { type: "string" } }, required: [answerField], additionalProperties: false };

interface RunOptions {
  maxToolCalls?: number;
  withTool?: boolean;
  result?: boolean;
  answerStream?: boolean;
  attempt?: number;
  signedCallback?: SignedCallbackFixture;
  executionEnvelope?: Record<string, unknown>;
}
interface SignedCallbackFixture {
  url: string;
  envelope: Record<string, unknown>;
  toolName: string;
  validArguments: { from: string; to: string };
  surgeryId: string;
}

function runRequest(path: string, options: RunOptions = {}): NextRequest {
  const now = new Date();
  const fixture = options.signedCallback;
  const tools = options.withTool === false
    ? []
    : fixture ? [{ name: fixture.toolName, description: "Read the surgery calendar", parametersJsonSchema: JSON.stringify({
      type: "object", properties: { from: { type: "string" }, to: { type: "string" } }, required: ["from", "to"], additionalProperties: false,
    }) }] : [{ name: toolName, description: "lookup", parametersJsonSchema: JSON.stringify({ type: "object", properties: {}, additionalProperties: false }) }];
  return new NextRequest(`http://localhost/api/internal/intelligence-agent/${path}`, {
    method: "POST",
    headers: { authorization: `Bearer ${sharedSecret}`, "content-type": "application/json" },
    body: JSON.stringify({
      definition: {
        model: "test-model",
        instructions: "instructions",
        result: options.result ? { name: "reply", strict: true, jsonSchema: JSON.stringify(resultSchema) } : undefined,
      },
      input: { userInput: "question" },
      tools,
      executionEnvelope: {
        ...(fixture?.envelope ?? {
          version: 1, executionId: "execution-1", agentKey: "agent", tenantId: practiceId, practiceId,
          subjectKind: "practice", subjectId: practiceId, authenticatedUserId: "user", conversationId: "conversation",
          toolCallId: "", toolName: "", credentialVersion: 1, expiresAt: new Date(now.getTime() + 60_000).toISOString(),
          correlationId: "correlation", role: "owner", locale: "en", timeZone: "UTC", calendar: "gregory",
          currentUtc: now.toISOString(), currentLocal: now.toISOString(), permissions: ["read"],
        }),
        ...options.executionEnvelope,
      },
      answerStream: options.answerStream ? { messageId: "answer-1", fieldPath: [answerField] } : undefined,
      attempt: options.attempt,
      limits: { maxIterations: 6, maxToolCalls: options.maxToolCalls ?? 2, maxTokens, effectiveTimeout: "00:01:00" },
      callbackUrl: fixture?.url ?? "http://localhost/callback",
      callbackCredential: fixture ? signAgentCallback(process.env[twoHostE2eAgentSharedSecretEnvironmentKey]!, { ...fixture.envelope }) : "credential",
    }),
  });
}

type Transport = "buffered" | "streamed";
const transports: Transport[] = ["buffered", "streamed"];

interface Outcome {
  isSuccess: boolean;
  output?: string;
  code?: number;
  stages: Array<{ stage: string; ordinal: number }>;
}
async function run(transport: Transport, options: RunOptions = {}): Promise<Outcome> {
  if (transport === "buffered") {
    const body = await (await bufferedPost(runRequest("run", options))).json();
    return { isSuccess: body.isSuccess, code: body.error?.code, output: body.output, stages: [] };
  }
  const text = await (await streamedPost(runRequest("run/stream", options))).text();
  const frames = text.split("\n").filter((line) => line.length > 0).map((line) => JSON.parse(line) as AgentRunFrame);
  const result = frames[frames.length - 1] as { kind: string; isSuccess: boolean; output?: string; error?: { code: number } };
  expect(result.kind).toBe(AgentRunFrameKind.Result);
  const stages = frames.filter((frame) => frame.kind === AgentRunFrameKind.Stage) as Array<{ stage: string; ordinal: number }>;
  return { isSuccess: result.isSuccess, code: result.error?.code, output: result.output, stages };
}

describe("agent runtime against the real Agents SDK Runner", () => {
  let callbacks: number;
  let callbackBodies: Array<Record<string, unknown>>;
  let callbackResponse: () => Response;
  let modelCalls: () => Array<Record<string, unknown>>;
  beforeEach(() => {
    vi.stubEnv("AGENT_RUNTIME_SHARED_SECRET", sharedSecret);
    const info = vi.spyOn(console, "info").mockImplementation(() => undefined);
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    modelCalls = () => info.mock.calls.filter(([entry]) => entry === modelCallLog).map(([, fields]) => fields as Record<string, unknown>);
    scenario.calls = 0;
    scenario.rounds = [];
    scenario.inputs = [];
    callbacks = 0;
    callbackBodies = [];
    callbackResponse = () => Response.json({ callId: "call", output: "tool-output", isError: false });
    vi.stubGlobal("fetch", vi.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
      callbacks += 1;
      callbackBodies.push(JSON.parse(String(init?.body)) as Record<string, unknown>);
      return callbackResponse();
    }));
  });
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  describe.each(transports)("%s", (transport) => {
    it("fails with the token-limit code, before any tool or second model call, when the provider reports no usage", async () => {
      scenario.rounds = [{ output: [toolCall("c1")] }, { output: [message("done")] }];

      const outcome = await run(transport);

      expect(outcome).toMatchObject({ isSuccess: false, code: tokenLimit });
      expect(callbacks).toBe(0);
      expect(scenario.calls).toBe(1);
    });

    it("still accepts a run whose provider reports usage", async () => {
      scenario.rounds = [{ output: [toolCall("c1")], totalTokens: 10 }, { output: [message("done")], totalTokens: 10 }];

      expect(await run(transport)).toMatchObject({ isSuccess: true });
      expect(callbacks).toBe(1);
      expect(scenario.calls).toBe(2);
    });

    it("ends the run with the tool-call-limit code when the SDK would turn the limit error into a tool result", async () => {
      scenario.rounds = [
        { output: [toolCall("c1"), toolCall("c2")], totalTokens: 10 },
        { output: [message("done")], totalTokens: 10 },
      ];

      const outcome = await run(transport, { maxToolCalls: 1 });

      expect(outcome).toMatchObject({ isSuccess: false, code: toolLimit });
      // The SDK runs the calls concurrently: the call that took the single slot still reaches its callback.
      await vi.waitFor(() => expect(callbacks).toBe(1));
      expect(scenario.calls).toBe(1);
    });

    it("keeps an ordinary tool failure recoverable by the model", async () => {
      callbackResponse = () => new Response("boom", { status: 500 });
      scenario.rounds = [{ output: [toolCall("c1")], totalTokens: 10 }, { output: [message("recovered")], totalTokens: 10 }];

      expect(await run(transport)).toMatchObject({ isSuccess: true });
      expect(scenario.calls).toBe(2);
    });

    it.each([false, true])("reports a recoverable validation rejection when corrected=%s", async (corrected) => {
      callbackResponse = () => Response.json(callbacks === 1
        ? { callId: "c1", output: "Invalid lookup arguments.", isError: true }
        : { callId: "c2", output: "Lookup verified.", isError: false });
      const reply = corrected ? "Lookup verified." : "I could not complete the lookup.";
      scenario.rounds = [
        { output: [toolCall("c1")], totalTokens: 10 },
        ...(corrected ? [{ output: [toolCall("c2")], totalTokens: 10 }] : []),
        { output: [message(reply)], totalTokens: 10 },
      ];

      expect(await run(transport)).toMatchObject({ isSuccess: true, output: reply });
      expect(callbacks).toBe(corrected ? 2 : 1);
      expect(JSON.stringify(scenario.inputs[1])).toContain("Invalid lookup arguments.");
      if (corrected) expect(JSON.stringify(scenario.inputs[2])).toContain("Lookup verified.");
      expect(console.info).toHaveBeenCalledWith("Agent run completed", expect.objectContaining({
        executionId: "execution-1",
        toolFailures: 1,
      }));
    });

    it("keeps an unreachable tool callback recoverable by the model", async () => {
      vi.stubGlobal("fetch", vi.fn(async () => {
        callbacks += 1;
        throw new TypeError("fetch failed");
      }));
      scenario.rounds = [{ output: [toolCall("c1")], totalTokens: 10 }, { output: [message("recovered")], totalTokens: 10 }];

      expect(await run(transport)).toMatchObject({ isSuccess: true });
      expect(scenario.calls).toBe(2);
    });

    it("counts model rounds across the whole attempt and reports the attempt ordinal", async () => {
      scenario.rounds = [{ output: [toolCall("c1")], totalTokens: 10 }, { output: [message("done")], totalTokens: 10 }];

      const outcome = await run(transport, { attempt: 2 });

      expect(outcome.isSuccess).toBe(true);
      expect(modelCalls().map((call) => call.turn)).toEqual([1, 2]);
      expect(modelCalls().map((call) => call.attempt)).toEqual([2, 2]);
      if (transport === "streamed") {
        expect(outcome.stages.filter((frame) => frame.stage === AgentRunStage.ModelRoundStarted).map((frame) => frame.ordinal)).toEqual([1, 2]);
      }
    });

    it("reports the first attempt when the request carries none", async () => {
      scenario.rounds = [{ output: [message("done")], totalTokens: 10 }];

      await run(transport);

      expect(modelCalls().map((call) => call.attempt)).toEqual([1]);
    });

    it("fails a duplicate answer key the SDK parse would otherwise erase, however the text is chunked", async () => {
      const duplicate = `{"${answerField}":"first","${answerField}":"second"}`;
      const chunkings = transport === "buffered" ? [[duplicate]] : [[duplicate], [...duplicate]];
      for (const chunks of chunkings) {
        scenario.calls = 0;
        scenario.rounds = [{ output: [message(duplicate)], chunks, totalTokens: 10 }];

        expect(await run(transport, { withTool: false, result: true, answerStream: true })).toMatchObject({ isSuccess: false, code: providerFailure });
      }
    });

    it("accepts a well-formed answer object, including a very long number elsewhere in it", async () => {
      const text = `{"${answerField}":"fine","count":0.${"0".repeat(100)}1}`;
      scenario.rounds = [{ output: [message(text)], chunks: [...text.match(/.{1,9}/g)!], totalTokens: 10 }];

      expect(await run(transport, { withTool: false, result: true, answerStream: true })).toMatchObject({ isSuccess: true });
    });
  });

  it("rejects an invalid attempt ordinal before any execution starts", async () => {
    for (const attempt of [0, -1, 1.5, 100_000]) {
      const response = await bufferedPost(runRequest("run", { attempt }));
      expect(response.status).toBe(400);
    }
    expect(scenario.calls).toBe(0);
  });

  it.each(transports)("preserves legacy Chat and signed Voice scope through the %s callback", async (transport) => {
    const cases = [
      {
        name: "unmarked Chat",
        overrides: {},
        voice: false,
      },
      {
        name: "explicit Chat",
        overrides: { isVoice: false },
        voice: false,
      },
      {
        name: "Voice with selected occurrence",
        overrides: {
          isVoice: true,
          selectedRecordId: "22222222-2222-4222-8222-222222222222",
          selectedRecordDate: "2026-12-19",
        },
        voice: true,
      },
    ] as const;

    for (const testCase of cases) {
      scenario.calls = 0;
      callbackBodies = [];
      scenario.rounds = [
        { output: [toolCall("voice-call")], totalTokens: 10 },
        { output: [message("done")], totalTokens: 10 },
      ];
      expect(await run(transport, { executionEnvelope: testCase.overrides })).toMatchObject({ isSuccess: true });
      expect(callbackBodies).toHaveLength(1);
      const callback = callbackBodies[0].executionEnvelope as Record<string, unknown>;
      expect(callback.isVoice === true).toBe(testCase.voice);
      const signature = callback.callbackSignature;
      const unsigned = { ...callback };
      delete unsigned.callbackSignature;
      expect(signature).toBe(base64UrlHmac("credential", agentEnvelopeCanonical(unsigned, true)));
      if (testCase.name === "Voice with selected occurrence") {
        expect(callback.selectedRecordId).toBe("22222222-2222-4222-8222-222222222222");
        expect(callback.selectedRecordDate).toBe("2026-12-19");
      }
    }
  });

  it.each(transports)("rejects malformed optional Voice markers before the %s run starts", async (transport) => {
    for (const isVoice of ["true", 1, null, {}]) {
      const request = runRequest(transport === "buffered" ? "run" : "run/stream", {
        executionEnvelope: { isVoice },
      });
      const response = transport === "buffered" ? await bufferedPost(request) : await streamedPost(request);
      expect(response.status).toBe(400);
    }
    expect(scenario.calls).toBe(0);
    expect(callbacks).toBe(0);
  });
});

const signedCallbackFixture = process.env[twoHostE2eSignedCallbackFixtureEnvironmentKey];

describe.skipIf(!signedCallbackFixture)("signed Clinic callback", () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.restoreAllMocks();
  });

  it.each(transports)("%s delivers rejected and verified results through the real callback", async (transport) => {
    vi.stubEnv("AGENT_RUNTIME_SHARED_SECRET", sharedSecret);
    vi.spyOn(console, "info").mockImplementation(() => undefined);
    const fixture = JSON.parse(signedCallbackFixture!) as SignedCallbackFixture;
    for (const mode of ["valid", "rejected", "corrected"] as const) {
      scenario.inputs = [];
      scenario.calls = 0;
      const envelope = { ...fixture.envelope, executionId: crypto.randomUUID() };
      const call = (callId: string, args: SignedCallbackFixture["validArguments"]) => ({
        ...toolCall(callId), name: fixture.toolName, arguments: JSON.stringify(args),
      });
      const good = call("verified", fixture.validArguments);
      const bad = call("rejected", { ...fixture.validArguments, from: "invalid date" });
      const reply = mode === "rejected" ? "I could not complete the calendar check." : "I verified the calendar.";
      scenario.rounds = [
        { output: [mode === "valid" ? good : bad], totalTokens: 10 },
        ...(mode === "corrected" ? [{ output: [good], totalTokens: 10 }] : []),
        { output: [message(reply)], totalTokens: 10 },
      ];
      expect(await run(transport, { signedCallback: { ...fixture, envelope } })).toMatchObject({ isSuccess: true, output: reply });
      if (mode !== "valid") expect(JSON.stringify(scenario.inputs[1])).toContain("from must be an ISO 8601 date and time with an offset.");
      if (mode !== "rejected") expect(JSON.stringify(scenario.inputs.at(-1))).toContain(fixture.surgeryId);
      expect(console.info).toHaveBeenCalledWith("Agent run completed", expect.objectContaining({
        executionId: envelope.executionId,
        toolFailures: mode === "valid" ? 0 : 1,
      }));
    }
  });
});
