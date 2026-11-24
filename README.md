# Hiro AI C# SDK

A generated .NET Standard 2.1 library for ordinary .NET applications, services and
tools. It is not tied to Unity. OpenAPI Generator 7.25.0 generates the typed API
classes and models; its version and SHA-256 are pinned in `generate.py`.

## Use from .NET

Reference `src/HiroAi/HiroAi.csproj` from your application, or build a local NuGet
package with `dotnet pack src/HiroAi/HiroAi.csproj -c Release`. The package is not
published to a registry by this repository change.

```csharp
using HiroAi.Api;
using HiroAi.Client;

using var http = new HttpClient(); // Reuse this for the application's lifetime.
var config = new Configuration
{
    BasePath = "https://your-hiro-api.example",
    AccessToken = accessToken // WorkOS access token or Hiro API key; no Bearer prefix.
};
using var agents = new AgentsApi(http, config);
var roster = await agents.ListAgentsV1AgentsGetAsync(cancellationToken: cancellationToken);
```

API classes are grouped by OpenAPI tags in `HiroAi.Api`; models live in
`HiroAi.Model`. Method names retain the server's operation IDs. `WithHttpInfoAsync`
methods also return response status and headers. Non-success responses raise
`ApiException`; callers retain responsibility for acquiring and refreshing tokens.
The caller owns an injected `HttpClient`. Avoid assigning shared global credentials
when serving multiple users.

## Alternative transports and Unity

The default transport uses `HttpClient`, but typed API classes also accept
`ISynchronousClient`, `IAsynchronousClient` and `IReadableConfiguration`:

```csharp
// Supply implementations of the two transport interfaces.
using var agents = new AgentsApi(syncTransport, asyncTransport, config);
var roster = await agents.ListAgentsV1AgentsGetAsync();
```

This constructor does not create the default HTTP client. Both interfaces are
required by the generated constructor; an async-only adapter should reject sync
calls explicitly instead of blocking Unity's main thread. The transport receives
the path, request parameters, authentication headers, configuration and cancellation
token, and returns `ApiResponse<T>`. It must handle URL escaping, body serialization,
multipart requests, response decoding, HTTP errors, timeout and cancellation.

### Unity package

`unity/` is a UPM package, `com.hirolabz.hiroaiapi-sdk`, addable to a Unity project's
`Packages/manifest.json` via this repo's git URL with a path qualifier, e.g.:

```json
"com.hirolabz.hiroaiapi-sdk": "https://github.com/HiroLabz/hiro-ai-sdk-csharp.git?path=/unity"
```

It contains:

- `Runtime/Generated/{Api,Model,Client}` — a mirrored copy of this package's own
  `Api`/`Model`/`Client` folders (not `HiroAi.csproj`, which Unity's asmdef-based
  compilation never reads), kept in sync automatically by `generate.py` — see
  `unity/README.md` and `Runtime/Plugins/README.md` for the sync mechanics and the
  exact dependency chain resolved for it.
- `Runtime/Transport/UnityWebRequestClient.cs` — an `ISynchronousClient`/
  `IAsynchronousClient` implementation on `UnityWebRequest`, so this runs on WebGL
  (where `HttpClient` does not work) and every other Unity build target. Sync calls
  throw `NotSupportedException` rather than blocking Unity's main thread.
- `Runtime/Plugins/` — vendored `Polly.dll`/`Polly.Core.dll`/
  `Microsoft.Bcl.AsyncInterfaces.dll`/`System.Runtime.CompilerServices.Unsafe.dll`/
  `System.ComponentModel.Annotations.dll`/`JsonSubTypes.dll` (UPM cannot restore
  `.csproj` `PackageReference`s), with `Newtonsoft.Json` instead resolved through
  this project's `com.unity.nuget.newtonsoft-json` dependency rather than vendored,
  to avoid duplicate-defining types Unity's own package already provides. Getting
  the middle two right took two separate real-Unity bug reports and two corrections —
  see `Runtime/Plugins/README.md`, particularly "Two versions of the same package" and
  "Two things that looked like fixes and were not", before touching this folder again.

**Editor compilation was confirmed working on Unity 6000.6.2f1** for the base SDK
surface (agent listing, buffered chat completions) after the `.meta` files and the
`Runtime/Plugins/` set were both in place — see `unity/Runtime/Plugins/README.md` for
exactly what that testing found and corrected. That test predates the streaming
addition below: a later report against **Unity 6000.3.23f1** found a real `CS0433`
duplicate-type conflict once the streaming code (which uses `IAsyncEnumerable<T>`) was
in place, then — after an incorrect fix attempt broke every generated API class a
different way, reverted in full — a proper fix resolving the complete dependency
chain: the right *variant* of `Microsoft.Bcl.AsyncInterfaces` (one that defines no
types, so nothing to duplicate) and the right *version* of
`System.Runtime.CompilerServices.Unsafe` (matching exactly what `Polly.Core.dll`'s own
metadata asks for). See `unity/Runtime/Plugins/README.md` for the full two-part
analysis. **That fix has not yet been re-confirmed against a live Unity Editor
session**, on 6000.3.23f1 or 6000.6, since none is available in the environment that
made it. **IL2CPP/WebGL runtime behavior is still not certified** either — only Editor
compilation has ever been exercised, and even that not for every change.

## Regenerate

This repo is standalone — it does not sit inside `hiro-ai-api`'s checkout, so
`openapi.json` here is a **vendored, committed copy**, not read live from a sibling.
Export it from the `staging` branch of a `hiro-ai-api` checkout first. Don't copy
`hiro-ai-api`'s committed `sdks/openapi.json`: it can lag the source by weeks.

```sh
# In hiro-ai-api, on staging, from Linux or WSL (the API imports the Linux-only
# `resource` module). --all-extras pulls in langchain, which the export imports.
# The private hiro-agent-sdk dependency needs GitHub credentials. PYTHONPATH=. lets the
# export load tests/test_sdk_coverage.py, which imports tests.monorepo.
PYTHONPATH=. uv run --all-extras python scripts/export_sdk_openapi.py --output /path/to/hiro-ai-sdk-csharp/openapi.json
```

Then run these commands from this directory (Python 3.12+, Java 11+, .NET SDK 10 for
the tests):

```sh
python generate.py
dotnet build src/HiroAi/HiroAi.csproj
UPDATE_SDK_COVERAGE=1 dotnet run --project tests/HiroAi.CoverageTests.csproj
```

PowerShell equivalent for coverage:

```powershell
$env:UPDATE_SDK_COVERAGE = '1'
dotnet run --project tests/HiroAi.CoverageTests.csproj
Remove-Item Env:UPDATE_SDK_COVERAGE
```

Run without `UPDATE_SDK_COVERAGE` to check the committed manifest. The executable
test project exits nonzero on failure. Its .NET 10 target is only for tooling;
the SDK itself targets .NET Standard 2.1.

The generation script downloads a checksum-verified generator JAR to the ignored
`.generator-cache/`, or accepts `--jar /path/to/openapi-generator-cli-7.25.0.jar`.
It prunes unreachable schemas, simplifies `anyOf: [{}, ...]` to unconstrained JSON
(equivalent schema semantics), and removes an obsolete System.Web project reference.
These adjustments fix issues in the pinned generator without editing the shared
OpenAPI input. `generated-files.json` tracks generated files so removed models do
not linger after regeneration. Put manual extensions outside that file list.

The same run also mirrors `Api`/`Model`/`Client`/`Streaming` into `unity/Runtime/Generated/`
(`mirror_unity_package()` in this script), deleting stale mirrored files the same
way, so the Unity package can never drift from `src/HiroAi`, and writes a `.meta` for
every new mirrored `.cs` file and folder (`write_missing_unity_metas()`), keeping existing
GUIDs. Unity silently ignores a file without one — see `unity/README.md`. Hand-written `*.Streaming.cs` files
live in `src/HiroAi` and are mirrored the same way.

## Streaming

`/v1/chat/completions` returns a `text/event-stream` body, which the generated
`OpenaiCompatibleApi.ChatCompletionsV1ChatCompletionsPostAsync` cannot use meaningfully —
OpenAPI Generator has no concept of a streamed response, so that method just buffers the
whole SSE body into an untyped `Object`. `StreamChatCompletionsAsync` (hand-written,
`Api/OpenaiCompatibleApi.Streaming.cs`) is the real entry point:

```csharp
var request = new ChatCompletionRequest { Messages = new List<ChatMessage> { new() { Role = "user", Content = "Hi" } } };
await foreach (var chunk in openai.StreamChatCompletionsAsync(request, agentId, cancellationToken))
{
    Console.Write(chunk.Choices?.FirstOrDefault()?.Delta?.Content);
}
```

This needed a transport role OpenAPI Generator's templates don't have — see
`Streaming/IStreamingClient.cs`. `Client/ApiClient.Streaming.cs` is the plain .NET default
(`HttpClient` + `HttpCompletionOption.ResponseHeadersRead`); `unity/Runtime/Transport/`
has its own (`UnityWebRequest` + a `DownloadHandlerScript`, since `HttpClient`'s
incremental stream reading has no Unity equivalent). Both share the line-level SSE
parsing logic in `Streaming/SseEventAccumulator.cs` — ported from, and only reachable
because of, the same parser already proven in production in `dojo-game-app`'s
`RESTCommunicationService.SseDownloadHandler`.

The other SSE endpoints have hand-written companions that yield raw
`(EventName, Data)` frames; parse `Data` as JSON for the event you care about:

| Endpoint | Method |
|---|---|
| `POST /v1/agent/stream` | `AgentApi.StreamAgentAsync` |
| `GET /v1/agents/{agent_id}/plans/{plan_id}/ledger/stream` | `AgentPlansApi.StreamLedgerAsync` |
| `GET /v1/fleet/presence/stream` | `FleetApi.StreamFleetPresenceAsync` |
| `POST /v1/agents/{agent_id}/workflow/stream` | `WorkflowApi.StreamWorkflowAsync` |
| `GET /v1/agents/{agent_id}/workflow/executions/{execution_id}/stream` | `WorkflowApi.StreamWorkflowExecutionAsync` |
| `GET /v1/dev-space/projects/{dev_project_id}/changes/stream` | `DevSpaceApi.StreamChangesAsync` |
| `GET /v1/events/stream` | `AgentEventsApi.StreamEventsAsync` |
| `GET /v1/agents/{agent_id}/events/stream` | `AgentEventsApi.StreamAgentEventsAsync` |

The ledger, presence, dev-space change and event streams stay open until cancelled, so pass a `CancellationToken`.
In Unity they are also cut off after `Configuration.Timeout` (100 s by default), which
`UnityWebRequestClient` applies to the whole request; raise it for those calls.
Both transports send a GET when a streamed call has no body and a POST when it has one.

## Agent signals (Dojo S1–S7)

Every agent signal reads as one type, `HiroSignal` (`Streaming/HiroSignal.cs`), wherever it
arrives:

| Where | How |
|---|---|
| One agent's stream, `GET /v1/agents/{agent_id}/events/stream` | `AgentEventsApi.StreamAgentSignalsAsync(agentId, lastEventId)` |
| The company stream, `GET /v1/events/stream` | `AgentEventsApi.StreamSignalsAsync(lastEventId)` |
| The list route, `GET /v1/events` | `HiroSignal.FromEvent(agentEventOut)` |
| A chat chunk's `x_hiro.event` | `chunk.Signal` on `StreamChatCompletionsAsync`'s chunks |

```csharp
await foreach (var signal in events.StreamAgentSignalsAsync(agentId, lastEventId, cancellationToken))
{
    lastEventId = signal.Seq?.ToString();
    switch (signal.DataAs<object>())
    {
        case BlockedData blocked:        /* blocked.Kind, blocked.Reason, signal.GetDataString("code") */ break;
        case BudgetWarningData warning:  /* warning.Level: "soft" or "hard" */ break;
        case IncidentControlData control:/* control.Control == "pause_all_agents", control.Engaged */ break;
        case AgentStatusData status:     /* status.State, status.QueueLength */ break;
        case RunEndedData ended:         /* ended.Outcome, ended.CitationCount */ break;
    }
}
```

`signal.Type` is the wire type and `signal.KnownType` the generated `AgentEventType`. `Data`
is the generated model for that type (`RunStartedData`, `RunEndedData` with `Citations`,
`ActivityData`, `PlanUpdatedData`, `NeedsInputData`, `ApprovalData` for the three approval
types, `BlockedData`, `IntegrationStatusData`, `SecurityData`, `AgentLifecycleData`,
`IncidentControlData`, `AgentStatusData`, `AgentHealthData`, `AgentConfigData`,
`BudgetWarningData`, `EvalFinishedData`). A type this SDK does not know yet, or data that no
longer fits its model, keeps `Data` null and `RawData` set: a new server signal never throws.
Signals on the chat carry no `Seq`, `Livemode`, `RootRunId` or `IncidentId`; the chat's own
`run.ended` is the only one with `Citations` (the streams carry `CitationCount` alone).

The typed streams end on the server's `done` frame (session revoked or time limit); reconnect
with the last `Seq` as `lastEventId`. The generated frame models (`BlockedFrame`,
`AgentEventFrame` …) describe the same wire and are there for completeness; `HiroSignal` is the
reader to use.

Chat chunks also expose `Id`, `Model`, `FinishReason`, `Content`, and `XHiro` with `Status`,
`Interrupt` (raw JSON, or `ToInterrupt()` for the generated model), `ConversationId`,
`ThreadId` and `Cache`.

## Error codes

`ApiException.ErrorCode` is the HTTP status. `ApiException.HiroCode` and `HiroMessage` are the
API's own `{"error": {"code", "message"}}`, on buffered calls and on a streamed chat refused
before it opens. `HiroErrorCodes` names the refusals:

| HTTP | `HiroCode` | Meaning |
|---|---|---|
| 402 | `budget_exceeded` | The agent spent its budget for the window |
| 402 | `insufficient_credits` | The workspace has no credits |
| 402 | `spend_frozen` | An admin froze spend |
| 402 | `team_budget_exceeded`, `team_budget_soft_limit` | The agent's team budget |
| 429 | `rate_limit_exceeded` | Too many requests or tokens per minute |
| 429 | `concurrency_limit_exceeded` | Too many runs at once |
| 409 | `agents_paused` | An admin paused every agent |

```csharp
catch (ApiException ex) when (ex.HasHiroCode(HiroErrorCodes.BudgetExceeded)) { /* show "out of budget" */ }
```

A refusal also leaves a `blocked` signal (with `code`) on the agent's stream; an exhausted
budget adds a `budget.warning` at level `hard`, and a workspace pause an `incident.control` on
the company stream.

`GET /v1/billing/summary` (`BillingApi`) answers a console session only; an API key gets 403.

## Validation and limits

The recording transport exercises all 678 generated async operations and records
508 paths. The manifest has no raw-only exemptions. Additional checks cover a bare
agent array, full agent configuration decoding, bearer authentication, 401 errors,
cancellation and replacing the default transport through interfaces.

Coverage proves request reachability, not every server-side business validation or
response variant. Probes use synthetic request bodies and make no network calls, and
none of them exercise `StreamChatCompletionsAsync`; the coverage gate only checks that
`/v1/chat/completions` is reachable through its generated buffered method. The other
streaming wrappers are checked against a fake HTTP handler for verb, path, auth and frame
parsing. No streaming wrapper is exercised against a live API by these tests.
Do not treat the full `AgentOut` response as a restricted public agent view.

`hiro-ai-api`'s own `tests/test_sdk_coverage.py` gate still lists this package's
`coverage.json`, but skips the C# case when that file is not checked out there, which
is the normal state now that this repo is standalone. This repo's own coverage
validation (above, `HiroAi.CoverageTests.csproj`) is authoritative.
