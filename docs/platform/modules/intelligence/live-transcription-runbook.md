# Live Transcription Runbook

Status: Active<br>
Owner: Platform module: intelligence<br>
Last reviewed: 2026-12-14

## Scope

The shared assistant and procedure-note composers stream mono PCM16 at 24 kHz to Main over the authenticated Intelligence WebSocket. Main forwards sensitive audio to OpenAI Realtime using `gpt-live-transcribe`. Incremental text is a local preview. Stop commits one turn and only the final transcript appends to the latest draft. Send remains explicit.

## Enablement

1. Confirm clinic authorization for the audio transfer, the approved OpenAI project, provider retention settings, model access and outbound WSS connectivity. Use synthetic speech for checks.
2. Use Main's existing `Vitarish__Intelligence__OpenAi__ApiKey` through the deployment secret store. Keep credentials server-side. The separate voice conversation pilot has no bearing on dictation.
3. Remove any WebM overrides under `LiveTranscription__MimeTypes`. Deploy Main and Web together. Older clients cannot record the newly advertised PCM format and need a reload. Intelligence maintains the WebM browser path until all API hosts and rollback versions use PCM.
4. Set `Vitarish__Intelligence__LiveTranscription__Enabled=true` and retain bounded limits appropriate for the deployment. Defaults are documented in `src/Hosts/Main/appsettings.Template.json` and `.env`.
5. Add every exact web origin to `Cors__AllowedOrigins`. A clinic's own address (`https://<subdomain>.<tenant base domain>`) is trusted without listing it while an active clinic holds it. WebSocket upgrades reject a missing, wildcard, malformed, or untrusted `Origin` before accepting the connection.
6. Serve both the web application and API over HTTPS outside localhost. Dictation requires a browser secure context, microphone permission, AudioWorklet and WebSocket support.

The protected capability endpoint is `GET /api/modules/intelligence/transcription/live/capabilities`. It reports `available: false` when the feature is disabled or the API key is missing. The client must not attempt a WebSocket connection in that state.

## Privacy and security invariants

- The capability endpoint and WebSocket require the host's authenticated API policy. The clinic UI exposes dictation only to users who can write the procedure event.
- The WebSocket requires the `vitarish.live-transcription.v1` subprotocol and an exact configured origin or an active clinic's own address.
- Do not add audio bytes, transcript text, credential paths, provider payloads, or note contents to logs, metrics, traces, or exception messages.
- Only final provider segments reach the note draft. Preview text clears on completion, failure or cancellation.
- Closing the panel, changing procedure scope, navigating away, cancellation, failure, and terminal completion must stop microphone tracks, the recorder, timers, provider work, and the socket.
- A failed dictation retains text already confirmed in the note. It never triggers the note mutation endpoint automatically.

## Limits and failure behavior

The server validates language and MIME type before starting provider work. It bounds each browser frame, total session bytes, duration, idle time, provider time, and the in-memory audio channel. The default 12 MiB ceiling permits about 262 seconds of PCM before the 270-second duration limit. Each authorized session opens one provider connection. The existing Intelligence live transcription endpoint owns the access, audit and rate controls. Provider calls are not retried because replaying a live stream would duplicate or reorder speech.

Each accepted session emits one `started` message, zero or more ordered final `segment` messages, and exactly one terminal `completed`, `failed`, or `canceled` message while the connection remains writable. Stable failure codes distinguish protocol, limit, audio, cancellation, timeout, and provider availability failures; user-facing copy remains localized in the clinic package.

## Diagnosis

| Symptom | Checks | Action |
| --- | --- | --- |
| Microphone control is unavailable | Call the capability endpoint while authenticated; check `Enabled`, server API key presence and PCM capabilities. | Correct configuration or credentials, then restart the host. Do not bypass capability gating. |
| Browser reports an insecure or unsupported environment | Check HTTPS, microphone permission, `navigator.mediaDevices`, AudioContext, AudioWorklet support, and WebSocket support in current Chrome or Edge. | Restore HTTPS/permission/browser support; use manual note entry meanwhile. |
| Upgrade returns 401 or 403 | Confirm the browser is authenticated to the API and its exact scheme/host/port appears in `Cors__AllowedOrigins`, or that it is an active clinic's own `https` address under `Vitarish__TenantBaseDomain`. | Fix authentication or the exact origin allowlist. Never use a wildcard origin. |
| `ProviderUnavailable` | Check OpenAI key validity, realtime transcription permission, quota and WebSocket reachability. Capability discovery does not call the provider. | Repair the provider boundary. Keep manual note entry available. |
| `ProviderTimeout`, `IdleTimeout`, or a duration/payload failure | Compare the session with the configured timeout and byte limits; verify the browser is sending non-empty audio. | Retry as a new manual session after correcting connectivity or use shorter dictation. Do not add transport retries. |
| `InvalidAudio` or `UnsupportedMediaType` | Confirm the negotiated MIME type is one returned by capabilities and the browser still supports it. | Use a supported current Chrome/Edge build or manual note entry. |
| `ProtocolViolation` | Check that the web client and API were deployed from compatible versions and use the required subprotocol. | Roll deployments to a compatible pair; do not relax sequence or session validation. |

Operational telemetry must remain content-free. Use stable failure code, lifecycle stage, duration, and byte counts only; redact all provider details that could contain sensitive content or credentials.

## HTTPS browser smoke test

Run this after configuration, deployment, or browser changes:

1. Sign in as a clinic user who can edit a patient procedure event and open the event-items panel in current Chrome or Edge over HTTPS.
2. Confirm the microphone control is enabled and Persian and English language choices are present.
3. Start dictation, grant microphone permission, speak a short phrase, and verify provisional text appears while recording.
4. Continue typing in the note while recording, stop dictation, and verify final segments append to the latest typed draft without replacing it.
5. Verify Send is disabled while connecting, recording, and completing, then becomes available after completion.
6. Send once and verify the existing note-save behavior persists the combined draft; start another session to confirm resources were released.
7. Repeat once with permission denied and once by navigating away mid-session. Confirm localized failure/fallback behavior, retained confirmed text, no automatic save, and no continuing browser microphone indicator.
8. Review content-free telemetry and verify no audio or transcript text was recorded.

## Disable and rollback

Set `Vitarish__Intelligence__LiveTranscription__Enabled=false` and restart the host. The capability endpoint then reports unavailable and the clinic falls back to manual note entry. No database schema, persisted format, migration, backfill, or data rollback is involved. Reverting the code requires the API and clinic assets to move together because the WebSocket subprotocol is a compatibility boundary.
