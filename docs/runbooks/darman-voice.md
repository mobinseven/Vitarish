# Darman voice pilot

Production enables live voice and spoken confirmation for all authenticated clinic owners by default. Existing action permissions still apply. Other environments default to disabled. It requires the authenticated owner application, Main, agent-runtime and the HTTPS ingress. Browser microphone permission is requested after an explicit start and server admission. Use synthetic data for qualification.

## Operator checks

- Verify the selected OpenAI project, region, model, input transcription, provider retention and transfer terms for the clinic's data. Confirm the operator's authorization to process real clinic audio and the clinic's consent procedure. An open microphone can capture other people.
- Qualify Persian and English, mixed-language names and numbers, clinic noise, echo and interruptions using the intended microphones and browsers. Record timings and failure counts without audio, transcripts, record identifiers or tool arguments. Measure p95 connection, end-of-speech to first reply audio and interruption to silence against 3 seconds, 2 seconds for tool-free replies and 250 ms respectively. Measure clinic turns separately because they delegate to the existing assistant workflow.
- Disable spoken confirmation if read-back, false acceptance, replay, revision, cancellation, competing on-screen commits and cross-patient isolation fail for any permitted action family. Voice does not authenticate the speaker. If the device lacks a local speech synthesis voice for the language, use the action card. A group needs a separate successful confirmation for each action. Direct mutations are excluded.
- Run the real two-host workflow and inspect the authenticated proof. Verify the release hostname separately, including TLS, the WebSocket upgrade, microphone permission on production clinic hosts and denial outside that wildcard. Confirm the runtime listener is unreachable from public networks.

## Configuration

Use the deployment's protected configuration mechanism. Production uses the existing clinic base domain and wildcard ingress. Main requires an HTTPS origin matching the request host and a single clinic label under that domain. Use the prefix `VITARISH_PRODUCTION_VOICE_` for these settings.

| Suffix | Meaning |
| --- | --- |
| `MODEL`, `NAME` | Approved realtime model and optional voice. Input transcription uses the model configured in the realtime agent. |
| `PORT` | Private listener port shared by Main and the runtime, default 3004. |
| `ENABLED` | Defaults to `true`. Main, owner Web and agent-runtime must agree. |
| `SPOKEN_CONFIRMATION` | Separate server gate, defaults to `true`. |

Use the existing provider and internal service credentials through the secret store. Keep Main and the runtime on the same Compose machine. Remote deployments require an authenticated TLS channel with a trusted certificate. Main uses the configured runtime hostname and the voice port. Do not publish the listener.

The browser sends mono 24 kHz PCM over the versioned Intelligence socket. Only the server connects to OpenAI. Raw audio and partial captions stay ephemeral in Darman. Clinic tool turns follow the existing encrypted conversation retention policy. The realtime provider has its own processing and retention terms. A session lasts at most ten minutes, with a two-minute inactivity limit and one active connection per participant per Main process. Run the pilot on one Main instance.

## Local verification

From the Web host, run the focused mock flow with a synthetic microphone and socket.

```powershell
$env:DARMAN_VOICE_ENABLED = "true"
try {
  npm run specs -- --mode mock --flows clinic-voice --locales fa,en --themes light,dark --viewports desktop,mobile --scenarios ready --no-video --browser headless
} finally {
  Remove-Item Env:DARMAN_VOICE_ENABLED
}
```

The mock flow makes no provider request. Run `npm run generate:voice -- --check` to verify the WebSocket contract. After changing its C# owner, run `npm run generate:voice`. OpenAPI does not describe the duplex protocol.

## Stop and recovery

Set both activation flags to false and redeploy Main, owner Web and agent-runtime. To reinstate browser-level microphone denial on clinic hosts, restore the previous ingress policy too. Recreate containers when changing environment variables. Verify open sockets close, microphone tracks stop, new admission fails, and text conversations still work. Check session open, close, cancellation and failure categories in Main. Reconcile uncertain mutations through the action card and the clinic record before any further attempt. Disabling voice preserves completed actions and conversation history.
