# Changelog

## Unreleased (2026-11-29)

Regenerated from hiro-ai-api staging `a2594d4f` (682 operations, 511 paths; was 678 / 508). No
operation or model was removed, and the nine streaming endpoints are unchanged and wrapped.

### Added

- `AgentDataApi.GetAgentMcpToolV1AgentsAgentIdMcpToolsToolKeyGet` (`GET
  /v1/agents/{agent_id}/mcp-tools/{tool_key}`), `ProModeApi` (`GET`/`PATCH /v1/me/pro-mode`:
  `ProModeOut`, `ProModeIn`, `ProModeCatalogEntry`) and `AuthApi.EnrollDojoMcpV1DojoMcpEnrollPost`
  (`POST /v1/dojo/mcp/enroll`, `DojoMcpEnrollOut`).
- New optional members: `McpServerOut.InPublishedVersion`/`ManagedBy`, `RegisterRequest.DeviceId`,
  `SecondFactorRequiredOut.ResendAfter`, `TriggerFireLogOut.IsTest`, `TriggerFireResult.Output`/
  `RunId`, `OnboardingCompleteIn.AiExperience`/`CompanySize`/`Industry`/`WorkspaceName`; enum
  values `CheckTarget.BeforeReply` and `RuntimeToolEntry.SourceEnum.App`.
- Parity with the TypeScript SDK (hand-written, additive; `PARITY.md` items 6-12):
  - `HiroRetryPolicy`, `HiroRetryHandler` (a `DelegatingHandler` for `HttpClient`) and
    `UnityWebRequestClient.Retry`: retries and automatic `Idempotency-Key`s with `http.ts`'s rules.
    Off by default.
  - `HiroWebhooks.ConstructEvent` and `SignatureVerificationException`.
  - `ApiException.Kind` (`HiroErrorKind`), `Details`, `RequestId`, `RetryAfterSeconds`, `RawBody`,
    `Summary`, and `HiroErrors.KindOf` for timeouts and cancellations; `ToString()` now starts
    with `Summary`.
  - `HiroSettings` (`HIRO_API_KEY`/`HIRO_API_BASE`/`HIRO_PRODUCT`, no default host, key never
    printed), `HiroRaw` (any route through the same pipeline), and `HiroAgent`/`HiroAgentStream`
    (`RunAsync`, `AskAsync`, `ResumeAsync`, `Stream` with `RunId`/`Result`/`StopAsync`,
    `StopStreamAsync`).
  - `tests/ParityTests.cs`, with `webhooks.test.ts`'s vectors.

### Changed

- `OnboardingProfileIn.VarTimeZone` is optional (the constructor no longer throws on null).
- Breaking for callers of the onboarding wizard only: `OnboardingCompleteIn.UseCasesEnum` follows
  the API's new list (`SalesOutreach`, `ResearchAnalysis`, `ContentCreation`,
  `OperationsAutomation`, `DataProcessing`, `PersonalAssistant`; `SalesFollowUp`, `Scheduling`,
  `Research`, `ContentWriting` and `DataReports` are gone, `Other` is now 8), and its
  constructor gained `aiExperience`, `workspaceName`, `industry` and `companySize` before
  `useCases`. Several response models (`McpServerOut`, `TriggerFireResult` ...) gained
  constructor parameters before their last ones; only positional construction is affected.
  dojo-game-app uses none of these.
- Source-compatible only for callers that name their arguments: `ListAgentMcpToolsV1AgentsAgentIdMcpToolsGet*`
  gained `bool? includeSchema` before `authorization`, and the `Async` forms of
  `CreateDocumentV1DocumentsPost*` and `CreateAgentDocumentV1AgentsAgentIdDocumentsPost*` gained
  `Guid? principalId` before `cancellationToken`. dojo-game-app calls none of them.
- A refused stream's `ApiException` (both transports) carries the response headers.
- The User-Agent is `xiakra-sdk-csharp/0.1.0`, the same `xiakra-sdk-<language>` form as every
  Xiakra SDK (was `hiro-sdk-csharp/0.1.0`). The API does not read it.

### Fixed

- `TotpFinishIn` compiles (ClickUp 14ze67xga3n): `saved` (`{"type": "boolean", "const": true}`)
  is a `bool`, not the invalid `enum SavedEnum { True = true }` (CS0029) that 8a7166c shipped.
  `generate.py` drops `const`/`enum` from boolean schemas, so any `Literal[True]` field does the
  same. Callers pass `new TotpFinishIn(saved: true)`.
- Every `oneOf`/`anyOf` response (the login answer, for one) threw `ArgumentException` on the
  .NET transport: the generated `ApiClient` passed the `HttpContent` to `FromJson(string)`.
  `generate.py` now passes the body text. The sign-in contract test had never been run.
- Streams on the .NET transport (`ApiClient`) have an idle timeout,
  `ApiClient.StreamIdleTimeout` (60 s by default, as in the other SDKs), and stop at once when
  cancelled. Before, a silent stream waited forever and a cancellation took effect only when
  the next line arrived. The Unity transport keeps `Configuration.Timeout` on the whole request.

### Added (build)

- `generate.py` fails on an enum member with a bool, string or float value, and `--build` runs
  `dotnet build` on the library and tests; `--check-only` skips generation.
  `.github/workflows/build.yml` runs it, the contract tests, a clean regeneration and a
  Unity-mirror diff on every push and pull request.
- `LICENSE` (Apache-2.0) and `PARITY.md`, the cross-SDK contract shared with the Dart, PHP and
  Rust SDKs. The repository is `HiroLabz/xiakra-sdk-csharp`.

## S8 (8a7166c)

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
