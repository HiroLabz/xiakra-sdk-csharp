# Changelog

## Unreleased (S8)

Regenerated from the local hiro-ai-api (`apps/api` at `5b740ba3`, committed code plus the S8
schema change, 678 operations, 508 paths; was 642 / 474). ClickUp 14ze67xbmpb and 14ze67xe1z8.

### Added

- `AuthApi`: the game's sign-in (`/v1/auth/login`, second factor, register, email
  verification, password policy, check and reset, MFA, trusted devices, passkeys, `me`,
  sign-out everywhere) and the Dojo player token (`POST /v1/dojo/token`, `GET /v1/dojo/connect`),
  which hiro-ai-api now publishes for native game clients. `OnboardingApi`: templates and complete.
- `ChatCompletionsV1ChatCompletionsPostAsync` returns a typed `ChatCompletionResponse` (was
  `Object`), with `XHiro` (`HiroCompletionExtension`: status, interrupt, conversation and thread
  ids, cache) and `XHiro.Signals`, the buffered `x_hiro.events` read as `HiroSignal`s.
- `UnityWebRequestClient.StreamIdleTimeout`: ends a stream that has sent no event for that long.

### Changed

- A PATCH body (`AgentUpdate` and the other 35 models sent by a PATCH) leaves unset fields out of
  its JSON (`EmitDefaultValue = false`, written by `generate.py`), so pausing an agent with
  `new AgentUpdate(status: AgentStatus.Paused)` sends only `{"status":"paused"}`. A set `0` or
  `false` is still sent. Sending `null` on purpose (to unassign `model_profile_id`) now needs raw
  JSON.
- Unity: cancelling a request posts `UnityWebRequest.Abort()` to the main thread that started it,
  so a token cancelled from a timer thread (`CancelAfter`) no longer fails.
- Unity: a 2xx whose body does not fit the generated model throws `ApiException` with that status,
  the raw body (`ErrorContent`) and the headers, instead of a bare `JsonException`.

## 2026-11-12 (6651eca)

Regenerated from hiro-ai-api staging (`sdks/openapi.json` at e71d463, 642 operations, 474
paths; was 550 / 399). ClickUp 14ze67xe1z8 and 14ze67xbmpb.

### Added

- `BillingApi` (`GET /v1/billing/summary`, console session only), the cost, comments,
  score types, playground and conversation tags APIs, and the other operations added on the
  server since 6a120df.
- Typed signal frame and data models generated from the API's `AgentEventFrame` union
  (`BlockedData`, `BudgetWarningData`, `IncidentControlData`, `RunEndedData` with
  `RunEndedCitation` …).
- `HiroSignal`: one reader for every agent signal, from either stream, the list route or a
  chat chunk; unknown types are kept raw instead of throwing.
- `AgentEventsApi.StreamSignalsAsync` (company stream) and `StreamAgentSignalsAsync` (one
  agent), yielding `HiroSignal` and ending on the server's `done` frame.
- `ChatCompletionChunk`: `Id`, `Object`, `Created`, `Model`, `FinishReason`, `Delta.Role`,
  `Error.Type`, and `XHiro` (`Event` → `Signal`, `Status`, `Interrupt`, `ConversationId`,
  `ThreadId`, `Cache`).
- `ApiException.HiroCode` / `HiroMessage` / `HasHiroCode`, and `HiroErrorCodes`
  (`budget_exceeded`, `rate_limit_exceeded`, `agents_paused` …).
- `generate.py` marks the generated `ApiException` partial and writes a `.meta` for every
  mirrored Unity file or folder that lacks one (existing GUIDs are kept).

### Changed

- Unity `UnityWebRequestClient.StreamAsync` no longer uses `ConfigureAwait(false)` on its
  wait, so streamed frames stay on Unity's main thread, and a refused stream's body is passed
  to `ApiException` so `HiroCode` is set.
- The chat and signal stream wrappers no longer use `ConfigureAwait(false)`, for the same reason.

### Removed (server schema changes)

- `DatasetExampleCreate`, `DatasetExampleFromRun` and `DatasetExampleOut`, which the server
  no longer uses (dataset examples now go through the `DatasetExampleWithFieldsCreate` /
  `DatasetExampleDetailOut` family).
