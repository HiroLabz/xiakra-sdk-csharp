# Xiakra SDK for C# (`HiroAi`)

The C# SDK for the Xiakra platform API (formerly Hiro AI): a .NET Standard 2.1 library for
ordinary .NET applications, services and tools, plus a Unity package. All 682 operations of the
API's OpenAPI spec are generated with typed models (OpenAPI Generator 7.25.0, pinned with its
SHA-256 in `generate.py`); a hand-written layer adds SSE streaming for the 9 streaming
endpoints, typed agent signals, the chat completion chunk, typed errors, retries with
idempotency keys, webhook verification, environment configuration, an agent facade and a raw
escape hatch.

It follows the cross-SDK parity contract in [`PARITY.md`](PARITY.md), shared with the
[TypeScript](https://github.com/HiroLabz/xiakra-sdk-typescript),
[Python](https://github.com/HiroLabz/xiakra-sdk-python),
[Dart](https://github.com/HiroLabz/xiakra-sdk-dart),
[PHP](https://github.com/HiroLabz/xiakra-sdk-php) and
[Rust](https://github.com/HiroLabz/xiakra-sdk-rust) SDKs.

## Install

Not published to NuGet. Clone the repository and reference the project:

```sh
git clone https://github.com/HiroLabz/xiakra-sdk-csharp.git
dotnet add reference xiakra-sdk-csharp/src/HiroAi/HiroAi.csproj
```

or build a local package with `dotnet pack src/HiroAi/HiroAi.csproj -c Release`.

### Unity

`unity/` is a UPM package, `com.hirolabz.hiroaiapi-sdk`, addable to a Unity project's
`Packages/manifest.json` via this repo's git URL with a path qualifier, e.g.:

```json
"com.hirolabz.hiroaiapi-sdk": "https://github.com/HiroLabz/xiakra-sdk-csharp.git?path=/unity"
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

## Configure

`HiroSettings.FromEnvironment()` reads `HIRO_API_KEY`, `HIRO_API_BASE` and `HIRO_PRODUCT`
(default `hiro-console`). There is no default host: an unset base throws
`MissingBaseUrlException` before any request is built. `ToConfiguration()` sets the base path,
bearer key, `User-Agent: xiakra-sdk-csharp/0.1.0` and the `X-Hiro-Lang`/`X-Hiro-Package-Version`/
`X-Hiro-Runtime` headers; `ToString()` never prints the key.

```csharp
using HiroAi.Api;
using HiroAi.Client;

var settings = HiroSettings.FromEnvironment();           // or new HiroSettings(apiKey, baseUrl, product)
using var http = new HttpClient(new HiroRetryHandler()); // reuse it for the application's lifetime
using var agents = new AgentsApi(http, settings.ToConfiguration());
```

A `Configuration` can also be built by hand:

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

## Agent facade

`HiroAgent` is the TypeScript SDK's `client.agent(id)` core over the generated `AgentApi`:

```csharp
var agent = new HiroAgent(agentId, new AgentApi(transport, transport, config));
var answer = await agent.RunAsync("Summarise today's tickets");  // InvokeResponse
var output = await agent.AskAsync("Classify this");               // the structured output, or null
await agent.ResumeAsync(conversationId, threadId, "Yes, send it");
var stream = agent.Stream("Draft the reply");
await foreach (var (name, data) in stream) { /* stream.RunId is set after "status" */ }
await stream.StopAsync();                                          // or agent.StopStreamAsync(runId)
```

Every request it makes carries `X-Hiro-Agent-Id`, and run bodies carry `agent_id`.

## Calling any operation

API classes are generated per OpenAPI tag in `HiroAi.Api`, models in `HiroAi.Model`; method
names keep the server's operation ids (`ListAgentsV1AgentsGetAsync`). A PATCH body sends only
the fields you set; an explicit `0` is still sent.

### Alternative transports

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

The .NET transport closes a stream that sends nothing (no frame, no keep-alive comment) for
`ApiClient.StreamIdleTimeout` (60 s by default; `Timeout.InfiniteTimeSpan` turns it off) with a
`TimeoutException`. It is the gap between lines, never the total, and it does not run while your
code handles a frame. Cancelling the token closes the stream at once.

## Signals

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

## Chat completions

`OpenaiCompatibleApi.StreamChatCompletionsAsync(request, agentId, cancellationToken)` streams
`ChatCompletionChunk`s (see Streaming); the buffered `ChatCompletionsV1ChatCompletionsPostAsync`
answer carries `x_hiro` (status, interrupt, conversation and thread ids, cache, events).
Chat chunks also expose `Id`, `Model`, `FinishReason`, `Content`, and `XHiro` with `Status`,
`Interrupt` (raw JSON, or `ToInterrupt()` for the generated model), `ConversationId`,
`ThreadId` and `Cache`.

## Errors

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

Every `ApiException` also carries what a bug report needs, as the TypeScript SDK's `HiroError`
does:

| Member | What |
|---|---|
| `Kind` | `HiroErrorKind`: `Auth` (401/403), `PaymentRequired` (402), `NotFound` (404), `Validation` (422), `RateLimit` (429), `Transport` (status 0), `Api` (anything else) |
| `Details` | The API's `error.details` (`JObject`): the fields a 422 rejected, why a limit fired |
| `RequestId` | The response's `x-request-id` (or `request-id`); null when none was sent |
| `RetryAfterSeconds` | `Retry-After`, or `details.retry_after_seconds` |
| `RawBody`, `Headers` | The body as received, and the response headers |
| `Summary` | `NotFoundError [404 not_found request req_abc]: No such agent.` |

`ToString()` starts with `Summary` and keeps the usual type, message and stack trace below it.
`HiroErrors.KindOf(exception)` also classifies what is not an `ApiException`: the generated
client's timeout (`Timeout`), a stream's idle `TimeoutException` (`Timeout`), any other
`OperationCanceledException` (`Cancelled`) and an `HttpRequestException` (`Transport`).

## Retries and idempotency

Off by default, so a client behaves exactly as before until it opts in. `HiroRetryPolicy` holds
the TypeScript SDK's rules: retry 429/500/502/503/504 and connection failures, up to 3 times,
250 ms doubling to at most 20 s, honouring `Retry-After`; only for `GET`/`HEAD` and the four
writes that replay a stored result for a repeated `Idempotency-Key` (`POST /v1/agent/invoke`,
`/v1/agent/resume`, `/v1/agents/{id}/workflow/execute`, `/v1/documents/extract`). Those four get
one generated key per call (not per attempt) unless the caller passed one or the body says
`"store": false`. Streams are never retried; a key passed to `StreamAgentAsync` is forwarded.

```csharp
// .NET: a DelegatingHandler in the HttpClient the API classes use.
using var http = new HttpClient(new HiroRetryHandler(new HttpClientHandler()));
using var agent = new AgentApi(http, config);

// Unity: the same policy on the transport.
var transport = new UnityWebRequestClient { Retry = HiroRetryPolicy.Default };
```

## Timeouts and cancellation

Every generated `...Async` method, stream and facade call takes a `CancellationToken`. A buffered
call times out after `Configuration.Timeout` (100 s by default, a `TimeSpan`); a stream uses the
idle timeout described under Streaming. `HiroErrors.KindOf(exception)` reports a timeout as
`Timeout` and a cancellation as `Cancelled`.

## Webhooks

```csharp
var delivery = HiroWebhooks.ConstructEvent(
    rawBody,                                       // the request body exactly as received
    request.Headers[HiroWebhooks.SignatureHeader], // x-hiro-signature: sha256=<hex>
    request.Headers[HiroWebhooks.TimestampHeader], // x-hiro-timestamp
    signingSecret);                                // tolerance: 300 s either side
// delivery.Id, delivery.EventType, delivery.Payload, delivery.Livemode, delivery.Raw
```

HMAC-SHA256 of `<timestamp>.<raw body>`, compared in constant time
(`CryptographicOperations.FixedTimeEquals`). A bad signature, a stale or missing timestamp, a
missing signature or a blank secret throws `SignatureVerificationException`; answer it with 400.

## Raw escape hatch

`HiroRaw` reaches any route through the same transport, auth and `ApiException` mapping:
`await new HiroRaw(transport, config).GetAsync("/v1/me")` (also `PostAsync`, `PatchAsync`,
`PutAsync`, `DeleteAsync`, and typed `GetAsync<T>`).

## Coverage and tests

The recording transport exercises all 682 generated async operations and records
511 paths. The manifest has no raw-only exemptions. Additional checks cover a bare
agent array, full agent configuration decoding, bearer authentication, 401 errors,
cancellation and replacing the default transport through interfaces. `tests/ParityTests.cs`
covers retries and idempotency keys, the error members and summary, webhook verification (the
TypeScript SDK's vectors plus two pinned signatures), environment configuration, raw calls and
the agent facade, all against a scripted fake handler.

## Regenerating

This repo is standalone — it does not sit inside `hiro-ai-api`'s checkout, so
`openapi.json` here is a **vendored, committed copy**, not read live from a sibling.
Export it from the `staging` branch of a `hiro-ai-api` checkout first. Don't copy
`hiro-ai-api`'s committed `sdks/openapi.json`: it can lag the source by weeks.

```sh
# In hiro-ai-api, on staging, from Linux or WSL (the API imports the Linux-only
# `resource` module). --all-extras pulls in langchain, which the export imports.
# The private hiro-agent-sdk dependency needs GitHub credentials. PYTHONPATH=. lets the
# export load tests/test_sdk_coverage.py, which imports tests.monorepo.
PYTHONPATH=. uv run --all-extras python scripts/export_sdk_openapi.py --output /path/to/xiakra-sdk-csharp/openapi.json
```

Then run these commands from this directory (Python 3.12+, Java 11+, .NET SDK 10 for
the tests):

```sh
python generate.py --build   # regenerates, then fails unless the library and tests compile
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

## Known gaps

- **Retries are opt-in.** Add `HiroRetryHandler` (or `UnityWebRequestClient.Retry`); without it
  a failed request is not retried. Dojo has its own retry flows.
- **Unity:** the Unity transport applies `Configuration.Timeout` to a whole request, streams
  included, and has no idle timeout; raise it for the long-lived streams. Editor compilation of
  the hand-written layer added in 0.1.0 has not been confirmed in a Unity Editor yet.
- Coverage proves request reachability, not every server-side business validation or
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

## License

Apache License 2.0. See [LICENSE](LICENSE).
