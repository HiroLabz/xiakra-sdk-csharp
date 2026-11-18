---
name: update-sdk
description: Update this C# SDK and its Unity package from hiro-ai-api's latest spec. Use when asked to update, sync or regenerate the SDK.
version: 1.0.0
metadata:
  author: hiro-nitoy <nitoy@hirolabz.com>
  tags: [csharp, sdk, openapi, unity]
---

# Update the SDK from hiro-ai-api

Run every command from the repository root, in Git Bash on Windows. The **report** is the
output of `scripts/diff-spec.py`; each step below either reads it or makes it come back clean.

## Prerequisites

A `hiro-ai-api` checkout beside this one (or `HIRO_API_DIR`); `gh` logged in with access to
HiroLabz's private repositories; WSL with `uv` on Windows (plain `uv` elsewhere); Python 3.12+,
Java 11+ and the .NET 10 SDK for `generate.py` and the tests.

| Script | What it does |
|---|---|
| `scripts/export-spec.sh [branch]` | Exports the spec from `hiro-ai-api`, prints the report, replaces `openapi.json` |
| `scripts/run-export.sh` | The export itself, run by `export-spec.sh` (inside WSL on Windows) |
| `scripts/diff-spec.py <sdk-root> <spec>` | Prints the report: operation changes, and every streaming endpoint's wrapper status |

## Instructions

### 1. Export the spec

```sh
bash .claude/skills/update-sdk/scripts/export-spec.sh          # newest of staging/main
bash .claude/skills/update-sdk/scripts/export-spec.sh main     # or a branch the user names
```

It exports from a temporary worktree of `hiro-ai-api`, prints `Source: <branch> <commit>` and
the report, then replaces `openapi.json`. Done when the report prints. Only a report ending in
`Spec unchanged` means nothing to update: say so and stop. Model changes alone still need steps
2-7, and every REMOVED model goes to step 5.

### 2. Regenerate

```sh
python generate.py
dotnet build src/HiroAi/HiroAi.csproj
```

`generate.py` regenerates `src/HiroAi`, mirrors it into `unity/Runtime/Generated` and writes a
`.meta` for every new Unity file. Build errors land in hand-written files only (anything not in
`generated-files.json`):

- **WRAPPER ORPHANED**: the endpoint is gone. Delete that wrapper method, or its whole
  `*.Streaming.cs` file, with its `unity/Runtime/Generated` copy and `.meta`.
- **CHECK WRAPPER**: compare the wrapper's parameters with the new spec and update it.
- A generated model a hand-written file used is gone: follow the API's replacement, or delete
  the hand-written code with its endpoint.

Change generated code only through `generate.py` or a separate `partial` file. Done when the
build reports 0 errors.

### 3. Wrap new streaming endpoints

The generated method for an SSE endpoint buffers the whole body, and never returns on an
open-ended stream. For every **NEEDS WRAPPER** line, add a method to
`src/HiroAi/Api/<Class>Api.Streaming.cs`, where `<Class>Api` is the generated class holding that
operation. Follow the existing wrappers: `SseCall.Open`, raw `(EventName, Data)` frames, path,
query and header parameters as the generated method takes them. Add a verb and path assertion
beside the other streaming checks in `tests/Program.cs`. Rerun `python generate.py` to mirror
the new file into Unity with its `.meta`.

Done when `python .claude/skills/update-sdk/scripts/diff-spec.py . openapi.json` lists every
streaming endpoint as `wrapped`.

### 4. Run the tests

```sh
UPDATE_SDK_COVERAGE=1 dotnet run --project tests/HiroAi.CoverageTests.csproj
dotnet run --project tests/HiroAi.CoverageTests.csproj
```

Done when both runs print `PASS`.

### 5. Check the consumer

`dojo-game-app` is the SDK's only known consumer. It installs the Unity package from this
repository's `main`, so a push ships to it on its next package refresh. For every REMOVED
operation, and every model or hand-written member this update deleted or renamed, search its
`main`:

```sh
git -C ../dojo-game-app fetch -q origin main
git -C ../dojo-game-app grep -n -E "<Name1>|<Name2>" origin/main -- '*.cs'
```

Done when every removal is searched, and each hit is listed for the user as a break.

### 6. Refresh the docs

- `README.md`: the streaming table lists every wrapper; "Validation and limits" carries the
  operation and path counts from the `PASS` line.
- `unity/README.md`: "Known gaps" describes the streaming surface as it now stands.

### 7. Commit

Make one commit. The message names the source branch and commit, the operation counts, new
wrappers, and every break found in step 5. Push only when the user asks.

## Examples

A report after the API added an agent-events stream and dropped two channel routes:

```text
Source: staging 58bd2a9 2026-11-09 fix(runs): keep optional output fields ...
Operations: 511 -> 550 (42 added, 3 removed, 0 changed)
  ADDED GET /v1/agents/{agent_id}/events/stream
  REMOVED POST /v1/tenant/channels/{channel}/connect
Streaming endpoints:
  GET /v1/agents/{agent_id}/events/stream: NEEDS WRAPPER
  GET /v1/fleet/presence/stream: wrapped (FleetApi.Streaming.cs)
```

Step 3 wraps the events stream; step 5 searches `dojo-game-app` for the removed channel calls.

## Troubleshooting

| Error | Cause | Fix |
|---|---|---|
| Export fails with `ModuleNotFoundError` or a dependency error | `hiro-ai-api` changed what its export imports | Fix the environment in `scripts/run-export.sh`, once; its comments record every earlier cause |
| `git fetch` or `uv` cannot reach `hiro-agent-sdk` | `gh` is logged out, or lacks HiroLabz access | `gh auth login` with an account in the HiroLabz organisation |
| `Required property 'x' not found` in the tests | A fixture in `tests/` predates a newly required field | Add the field, with a value valid for its schema in `openapi.json` |
| `Missing operations: <METHOD> <path>` in the tests | A probe reached a different route than the one it targets | Check the recorder's route matching in `tests/Program.cs` |

## Limitations

The tests run against a fake HTTP handler: nothing here calls a live API or compiles the Unity
package in a Unity Editor. Say so when reporting, and ask for a Unity check when an update
touches `unity/Runtime/Transport` or `unity/Runtime/Plugins`.
