# Xiakra SDK parity contract

Every Xiakra SDK (C#, TypeScript, Python, Dart, PHP, Rust) implements the same contract, so a
feature, its name and its behaviour carry over from one language to the next. This file is the
same in every generated SDK repository.

Source spec: `openapi.json` at the repository root (hiro-ai-api staging `a2594d4f`, 682
operations, 511 paths, 9 SSE endpoints). Regenerate every SDK from the same spec.

Reference implementations (read them for exact semantics; do not guess):

- C#: [xiakra-sdk-csharp](https://github.com/HiroLabz/xiakra-sdk-csharp) (`generate.py`,
  `src/HiroAi/Streaming/*`, `src/HiroAi/Client/ApiException.Hiro.cs`, `tests/`)
- TypeScript: [xiakra-sdk-typescript](https://github.com/HiroLabz/xiakra-sdk-typescript)
  (`src/http.ts` retries + idempotency, `errors.ts`, `stream.ts`, `webhooks.ts`, `agent.ts`)
- Python: [xiakra-sdk-python](https://github.com/HiroLabz/xiakra-sdk-python)
- Dart, PHP, Rust: [xiakra-sdk-dart](https://github.com/HiroLabz/xiakra-sdk-dart),
  [xiakra-sdk-php](https://github.com/HiroLabz/xiakra-sdk-php),
  [xiakra-sdk-rust](https://github.com/HiroLabz/xiakra-sdk-rust)

## README layout

Every generated SDK's README uses these sections, in this order, so a reader who knows one SDK
finds the same thing in the same place in another: Install, Configure, Agent facade, Calling
any operation, Streaming, Signals, Chat completions, Errors, Retries and idempotency, Timeouts
and cancellation, Webhooks, Raw escape hatch, Coverage and tests, Regenerating, Known gaps,
License.

## Every SDK must have

1. **Full operation coverage** – all 682 operations callable with typed models, generated
   from the spec (OpenAPI Generator 7.25.0, same pruning/`anyOf {}` simplification as the
   C# `generate.py`). A `generate.py` (or equivalent) regenerates from `openapi.json` with
   no API server. `generated-files.json` lists generated files; hand-written code never
   lives in a generated file.
2. **PATCH bodies omit unset fields** (a PATCH that sets one field sends only that field;
   explicit 0/false still sent).
3. **SSE streaming wrappers for all 9 streaming endpoints**, yielding raw `(event, data)`
   frames incrementally (never buffering the whole body), ending on the server's `done`
   frame or EOF, cancellable, with an idle timeout (gap between frames):
   - `POST /v1/agent/stream`, `POST /v1/chat/completions` (stream=true),
     `POST /v1/agents/{agent_id}/workflow/stream`,
     `GET /v1/agents/{agent_id}/workflow/executions/{execution_id}/stream`,
     `GET /v1/agents/{agent_id}/events/stream`, `GET /v1/events/stream`,
     `GET /v1/agents/{agent_id}/plans/{plan_id}/ledger/stream`,
     `GET /v1/dev-space/projects/{dev_project_id}/changes/stream`,
     `GET /v1/fleet/presence/stream`.
   SSE parsing per spec: `event:`/`data:` (multi-line joined by `\n`), `id:`, comments
   (`:`) and keep-alives ignored, CRLF/LF tolerated. A refused stream (non-2xx before the
   first frame) raises the SDK's API error with the Hiro code populated.
4. **Typed agent signals (`HiroSignal`)** matching C# `HiroSignal.cs`: one reader for
   every signal from either events stream, the list route or a chat chunk; known types
   decoded into typed data (`BlockedData`, `BudgetWarningData`, `IncidentControlData`,
   `RunEndedData`…), unknown types kept raw (never throw). `StreamSignals` (company) and
   `StreamAgentSignals` (one agent) helpers.
5. **Chat completions**: typed `ChatCompletionResponse` with `x_hiro`
   (`HiroCompletionExtension`: status, interrupt, conversation/thread ids, cache, signals
   from `x_hiro.events`), and a streaming `ChatCompletionChunk` (id, object, created,
   model, finish_reason, delta.role/content, error.type, x_hiro event→signal).
6. **Errors**: one base API error carrying `status`, Hiro `code` and `message` verbatim
   (from the API's error body), `details`, `requestId` (`x-request-id`),
   `retryAfterSeconds`, response headers and raw body; `toString` like
   `NotFoundError [404 not_found request req_abc]: No such agent.`; subclasses or a kind
   enum for Auth(401/403), PaymentRequired(402), NotFound(404), Validation(422),
   RateLimit(429), Timeout, Abort/Cancelled; `HiroErrorCodes` constants (copy the list
   from C# `ApiException.Hiro.cs`).
7. **Retries + idempotency** exactly as TS `http.ts`: retry 429/500/502/503/504 and
   connection resets with exponential backoff (same base/max/budget constants as
   `constants.ts`), honouring `Retry-After`, only for reads and for the idempotent writes
   (`POST /v1/agent/invoke`, `POST /v1/agent/resume`,
   `POST /v1/agents/{id}/workflow/execute`, `POST /v1/documents/extract`). One
   `Idempotency-Key` generated per call (not per attempt) on those four unless the caller
   passed one; caller key also accepted on `POST /v1/agent/stream`; streams never retried;
   `store: false` runs get no auto key.
8. **Config & safety**: API key from `HIRO_API_KEY`, base from `HIRO_API_BASE` (no default
   host – refuse to build without one), product from `HIRO_PRODUCT` (default
   `hiro-console`), same headers as TS `http.ts` (Authorization, product header, user agent
   naming the SDK + language). The key never appears in `toString`/debug/serialised
   config output.
9. **Timeouts & cancellation** per call (language-idiomatic: CancellationToken / Future
   timeout / tokio). Stream timeout is idle, not total.
10. **Webhooks**: `constructEvent(payload, signature, timestamp, secret, tolerance=300s)`
    – HMAC-SHA256 of `<timestamp>.<raw body>`, header `sha256=<hex>`, constant-time
    compare, replay tolerance enforced, returns parsed `{id, event_type, payload,
    livemode}`, raises `SignatureVerificationError`. Same test vectors as TS
    `webhooks.test.ts`.
11. **Agent facade (core)**: `client.agent(id)` with `run`, `ask`, `resume`, `stream`
    (stoppable: `stop()` via the stop route, `runId`, `result`), `stopStream(runId)`,
    mirroring TS `agent.ts` / `agent-stream.ts` request shapes.
12. **Raw escape hatch**: `raw.get/post/patch/put/delete(path, body)` through the same
    retry/error/auth pipeline.

## Tests every SDK must pass (offline, fake transport)

- Coverage: every operation in `openapi.json` reached once through the generated client
  against a recording fake transport (verb + path asserted); prints
  `PASS <ops> operations, <paths> paths`.
- SSE parser: multi-line data, comments, CRLF, partial chunks split mid-line, `done`,
  EOF without `done`, idle timeout, cancellation, refused stream → API error with code.
- Signals: fixtures from C# `tests/SignalTests.cs` decode identically; unknown type kept raw.
- Errors: code/message/requestId/retryAfter parsing; toString format; key redaction.
- Retries: retried on 503 with same idempotency key; not retried on non-idempotent POST;
  Retry-After honoured; stream not retried.
- Webhooks: valid, tampered, stale, wrong secret.
- PATCH omit-unset.

## Not in scope here

TypeScript- and Python-only developer tooling (`hiro generate`, `hiro test` CLI, `/observe` tracing, agent spec
import/export, governance facade) stays TS/Python-only; it is reachable through the
generated APIs in every SDK. Tests make no live API calls.
