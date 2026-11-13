# Changelog

## Unreleased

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
