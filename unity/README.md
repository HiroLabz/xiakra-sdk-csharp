# Hiro AI API SDK for Unity

`com.hirolabz.hiroaiapi-sdk` — Unity packaging of the generated .NET SDK one level up
(`../`). See `../README.md` first; this file covers only what's specific to the Unity
package.

## Install

Add to a Unity project's `Packages/manifest.json`:

```json
"com.hirolabz.hiroaiapi-sdk": "https://github.com/HiroLabz/xiakra-sdk-csharp.git?path=/unity"
```

Requires `com.unity.nuget.newtonsoft-json` (declared as a package dependency, so
Unity resolves it automatically if not already present).

## Use

```csharp
using HiroAi.Api;
using HiroAi.Client;

var transport = new UnityWebRequestClient();
var config = new Configuration
{
    BasePath = "https://your-hiro-api.example",
    AccessToken = accessToken, // WorkOS access token or Hiro API key; no Bearer prefix.
};

using var agents = new AgentsApi(transport, transport, config);
var roster = await agents.ListAgentsV1AgentsGetAsync(cancellationToken: cancellationToken);
```

One `UnityWebRequestClient` instance can be reused across every generated API class —
it holds no per-request state. Only the async methods work; a synchronous call
(`agents.ListAgentsV1AgentsGet()`, no `Async` suffix) throws `NotSupportedException`
rather than blocking Unity's main thread — that includes WebGL, which cannot block
synchronously at all.

## What's in this folder

| Path | What | Regenerated how |
|---|---|---|
| `Runtime/Generated/{Api,Model,Client,Streaming}` | Mirror of `../src/HiroAi`'s own folders | Automatically, by `../generate.py` — never hand-edit these |
| `Runtime/Transport/UnityWebRequestClient.cs` | The buffered + streaming transport adapter | Hand-written; not touched by regeneration |
| `Runtime/Transport/SseDownloadHandler.cs` | `UnityWebRequest`'s incremental-read hook, for streaming | Hand-written; not touched by regeneration |
| `Runtime/Plugins/` | Vendored `Polly`/`Polly.Core`/`Microsoft.Bcl.AsyncInterfaces`/`System.Runtime.CompilerServices.Unsafe`/`System.ComponentModel.Annotations`/`JsonSubTypes` binaries | Hand-updated only if a dependency's version changes — see `Runtime/Plugins/README.md` |
| `Runtime/HiroAi.Unity.asmdef` | One assembly covering both `Generated` and `Transport` | Hand-written |
| `package.json` | UPM manifest | Hand-written |

Every file and folder in this package (except the package root itself) needs a
matching `.meta` — UPM git packages mount read-only, and unlike an ordinary
`Assets/` script, Unity does not auto-generate a missing one there; it silently
ignores the asset instead. Regenerating this package's contents without also
regenerating/copying its `.meta` files will reproduce that.

## Known gaps

- **IL2CPP/WebGL runtime behavior is not certified.** A real Unity 6000.6.2f1
  Editor session has confirmed this package compiles clean; device/IL2CPP and
  WebGL builds have not been run. See `Runtime/Plugins/README.md` for what
  Editor testing did and didn't confirm about the vendored dependencies.
- **Every SSE endpoint has a streaming method** (`OpenaiCompatibleApi.StreamChatCompletionsAsync`
  plus the raw-frame wrappers listed in `../README.md`'s "Streaming" section), all via
  `UnityWebRequestClient`'s `IStreamingClient` implementation and `SseDownloadHandler`. The
  long-lived streams (ledger, presence, dev-space changes, events) are cut off by
  `UnityWebRequest.timeout`, which this transport sets from `Configuration.Timeout`.
  Raise it for those calls. The builder-chat stream (`StreamBuilderChatAsync`) was removed
  when `hiro-ai-api` deleted that endpoint.
- **Agent signals and error codes:** `AgentEventsApi.StreamSignalsAsync` /
  `StreamAgentSignalsAsync` yield typed `HiroSignal`s, a chat chunk's `Signal` is its
  `x_hiro.event`, and `ApiException.HiroCode` carries `budget_exceeded`,
  `rate_limit_exceeded`, `agents_paused` … (see `../README.md`). `StreamAsync` now stays on
  the main thread (no `ConfigureAwait(false)`) and passes a refused stream's body to
  `ApiException`. Not yet run in a Unity Editor.
- **Cancelling a request is safe from any thread.** Cancelling the token (including a
  `CancelAfter` timer) posts the `UnityWebRequest.Abort()` to the main thread that started the
  request, on both the buffered and the streamed path. `UnityWebRequestClient.StreamIdleTimeout`
  ends a stream that has sent no event for that long with a `TimeoutException`; it is off by
  default, so the long-lived signal streams stay open. Not yet run in a Unity Editor.
- **Retries are opt-in.** `UnityWebRequestClient.Retry` is null by default, so every request is
  sent once, as before. `Retry = HiroRetryPolicy.Default` retries 429/5xx and connection errors
  for reads and the four idempotent writes (which then carry one generated `Idempotency-Key` per
  call), waiting on the main thread with `Task.Yield` rather than a timer, so WebGL is not
  excluded. Streams are never retried. A refused stream's `ApiException` now carries the
  response headers (`RequestId`, `RetryAfterSeconds`). `HiroWebhooks` uses
  `CryptographicOperations.FixedTimeEquals` (.NET Standard 2.1). None of this has been compiled
  or run in a Unity Editor yet.
- **The streaming surface is unchanged by the 2026-11-29 update** (hiro-ai-api `a2594d4f`): the
  same nine SSE endpoints, all wrapped; the four added operations are buffered.
- **`AgentOut`'s full, unfiltered console-authority response is unchanged.** This
  package does not add server-side or client-side filtering; a caller displaying
  agents to an end user still needs to project only the fields meant to be shown,
  the same way `dojo-game-app`'s own `RemoteAgent` DTO already does for the
  REST-API-key path.
