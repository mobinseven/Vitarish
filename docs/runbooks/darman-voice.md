# Darman voice pilot

Production enables live voice and spoken confirmation for all authenticated clinic owners by default. Existing action permissions still apply. Other environments default to disabled. It requires the authenticated owner application, Main, agent-runtime and the HTTPS ingress. Browser microphone permission is requested after an explicit start and server admission. Use synthetic data for qualification.

## Operator checks

- Verify the selected OpenAI project, region, model, input transcription, provider retention and transfer terms for the clinic's data. Confirm the operator's authorization to process real clinic audio and the clinic's consent procedure. An open microphone can capture other people.
- Qualify Persian and English, mixed-language names and numbers, clinic noise, echo and interruptions using the intended microphones and browsers. Record timings and failure counts without audio, transcripts, record identifiers or tool arguments. Measure p95 connection, end-of-speech to first reply audio and interruption to silence against 3 seconds, 2 seconds for tool-free replies and 250 ms respectively. Measure clinic turns separately because they delegate to the existing assistant workflow.
- Disable spoken confirmation if read-back, false acceptance, replay, revision, cancellation, competing on-screen commits and cross-patient isolation fail for any permitted action family. Voice does not authenticate the speaker. If the device lacks a local speech synthesis voice for the language, continue in Chat to review the request on screen. A group needs a separate successful confirmation for each action. Direct mutations are excluded.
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

## Conversation scope and rollout

Voice owns the transcript and resume handle in the owner tab's memory. A transport drop or microphone change preserves both. End, sign-out, changing practice origins, and switching patient context discard them locally. Restarting a dropped transport does not resend a previous turn. If a disconnect occurs before a turn is acknowledged, check the clinic record before repeating a mutation.

The relay revalidates the authenticated session and Clinic checks the practice, owner and patient. Resuming requires a row last updated within ten minutes in the dedicated Voice storage scope. Legacy rows remain in Chat and cannot be resumed by Voice. Voice conversations and prepared actions use dedicated values in the existing agent-key columns. Tenant, patient and user retention still operate on their existing owner scopes. The release needs no schema migration, data backfill or permission changes.

The server accepts both browser protocol versions during rollout. It sends minimal turn metadata to the new browser and a compatible result shape to the prior browser. Both validate resume scope. The agent-runtime protocol retains its existing version. The production workflow waits for Main before updating the owner Web bundle during a joint release. A rollback to a server without the new browser protocol prevents new Voice connections until the prior owner Web image is also restored. Existing Chat rows and new Voice rows remain under their respective keys. Older open tabs may need a reload when a previously shared handle is rejected.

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

### Spoken appointment proof

Run the disabled and enabled cases in separate host lifetimes. From the Web workspace with dependencies installed and API clients generated:

```powershell
$previousVoiceSetting = [Environment]::GetEnvironmentVariable("DARMAN_VOICE_ENABLED")
try {
  Remove-Item Env:DARMAN_VOICE_ENABLED -ErrorAction SilentlyContinue
  npm run test:e2e:two-host -- tests/e2e/clinic-voice.spec.ts
  if ($LASTEXITCODE -ne 0) { throw "Disabled voice proof failed." }

  $env:DARMAN_VOICE_ENABLED = "true"
  npm run test:e2e:two-host -- tests/e2e/clinic-voice.spec.ts
  if ($LASTEXITCODE -ne 0) { throw "Enabled voice proof failed." }
} finally {
  [Environment]::SetEnvironmentVariable("DARMAN_VOICE_ENABLED", $previousVoiceSetting)
}
```

In the enabled run the runner grants the pilot to the disposable clinic owner at the loopback origin. The test substitutes the realtime provider and text model, and supplies a synthetic microphone stream and a controllable local read-back device. Capture, the runtime's Clinic delegation, the authenticated relay, Clinic's proposal and confirmation, reservation queries and the calendar all use their normal paths. Inspect the authenticated calendar capture from the enabled run. Review any failure before attempting live verification. The host stops and discards its stores at the end of each run.

The relay requires a runtime that advertises fresh approval capture. On read-back completion the runtime clears the provider's buffered input and binds approval to the first speech item that starts after the provider acknowledges the clear. A delayed transcript from an earlier item cannot complete the proposal. During a mixed-version release, an updated relay paired with an older runtime requires the user to continue in Chat. Release the relay and runtime together.

The runtime waits for the provider to acknowledge 24 kHz PCM, input transcription and server-side voice detection before reporting that it is ready. A missing acknowledgement ends setup at its deadline. An incompatible acknowledgement closes the session. Check the runtime log for those categories when the browser disconnects before listening.

For the live run, use an isolated deployment of the revision under test. Record the browser and device, select a real microphone and speaker, and check that the browser exposes a local Persian synthesis voice. Use the approved live provider credentials via the deployment secret store. Enable both gates only for the synthetic clinic owner. Seed a uniquely named synthetic patient, a provider, a service and a bookable slot for tomorrow at 10:00 in the clinic time zone. Open the calendar on that day in a second authenticated tab and query the slot in Clinic to establish an empty baseline.

1. Start voice and ask in Persian to book the seeded patient for tomorrow at ten. Verify that Clinic prepares one proposal with the correct patient, service, provider and clinic-local date and time. The baseline count must stay zero.
2. Listen to the read-back and speak the displayed one-time phrase after it finishes. Observe completion in Clinic, then wait for the booking to appear in the open calendar without focusing or refreshing that tab. Query the slot independently for exactly one reservation matching the review. Repeat the spoken approval and compare with the stored reservation.
3. Use a fresh bookable slot and proposal for a rejected attempt. After read-back say a generic affirmation and confirm that the count stays unchanged. If a connection drops during confirmation, use the action and reservation queries to reconcile the outcome before attempting another booking.

Report the revision, browser/device, language, review accuracy, command outcome, baseline and final counts, and calendar result. Record the last completed boundary and first failure if the scenario stops. Keep audio, transcripts, displayed phrases, identifiers and tool arguments out of logs and issue attachments. Stop the session, revert both test gates and remove the synthetic practice data through its owning workflows or discard the isolated deployment. Keep live evidence separate from the automated run.

## Stop and recovery

Set both activation flags to false and redeploy Main, owner Web and agent-runtime. To reinstate browser-level microphone denial on clinic hosts, restore the previous ingress policy too. Recreate containers when changing environment variables. Verify open sockets close, microphone tracks stop, new admission fails, and text conversations still work. Check session open, close, cancellation and failure categories in Main. Reconcile uncertain mutations through the action card and the clinic record before any further attempt. Disabling voice preserves completed actions and conversation history.
