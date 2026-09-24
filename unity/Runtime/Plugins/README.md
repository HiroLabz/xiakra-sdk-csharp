# Vendored dependencies

`ApiClient.cs` and `RetryConfiguration.cs` (in `../Generated/Client/`) reference `Polly`,
whose types must resolve for the assembly to compile even though this package's transport
(`UnityWebRequestClient`, using the SDK's alternate constructor) never calls into either
file at runtime. UPM cannot resolve NuGet packages, so the real, unmodified binaries are
vendored here instead of referenced via `PackageReference`.

## What's here, and why

Resolved from Polly 8.1.0's actual dependency graph (`nuget.org`, not guessed):

| File | From | Why it's needed |
|---|---|---|
| `Polly.dll` | `Polly` 8.1.0, `lib/netstandard2.0/` | What `ApiClient.cs`/`RetryConfiguration.cs` reference directly |
| `Polly.Core.dll` | `Polly.Core` 8.1.0, `lib/netstandard2.0/` | `Polly`'s own required dependency (its `.nuspec`, `.NETStandard2.0` group) |
| `System.ComponentModel.Annotations.dll` | `System.ComponentModel.Annotations` 4.5.0, `lib/netstandard2.0/` | The generated `Model/*.cs` classes reference `[Required]`/`IValidatableObject`/etc. directly — confirmed needed, see below |
| `JsonSubTypes.dll` | `JsonSubTypes` 2.0.1, `lib/netstandard2.0/` | Generated `oneOf`/discriminator models (e.g. `Model/BuilderChatRequestResumePayload.cs`) reference it directly for their custom `JsonConverter` |

`Polly` and `Polly.Core` are BSD-3-Clause (App vNext); `System.ComponentModel.Annotations`
and `JsonSubTypes` are MIT (.NET Foundation / manuc66). No source was modified — these are
the unmodified `netstandard2.0` `lib/` binaries from each package's own `.nupkg` (not the
`ref/`-only assembly some of these packages also ship, which has no method bodies and only
works at compile time in a normal .NET build). `JsonSubTypes`' own `.NETStandard2.0`
dependency group lists only `Newtonsoft.Json`, which the consuming Unity project already
supplies via `com.unity.nuget.newtonsoft-json` — nothing further to vendor for it.

`Microsoft.Bcl.AsyncInterfaces` is deliberately **not** in this table despite being in
`Polly.Core`'s own `.nuspec` dependency group — see "Removed" below.

## What's deliberately NOT vendored here

`Polly.Core`'s `.NETStandard2.0` dependency group also lists
`System.Threading.Tasks.Extensions` (4.5.4) — a compatibility-shim package that exists
only to backfill `ValueTask`/`ValueTask<T>`, which real testing (below) confirms Unity's
own class libraries already provide under `apiCompatibilityLevel: NET Standard 2.1`
(`dojo-game-app/ProjectSettings/ProjectSettings.asset:929`) — no `ValueTask`-related
compile error appeared once everything else here was in place. Vendoring a second copy
would risk Unity reporting duplicate type definitions against its own built-in assembly.

**This one is empirically confirmed, not just reasoned through** — unlike
`System.ComponentModel.Annotations` below, which turned out to need the opposite call.

## Removed: `Microsoft.Bcl.AsyncInterfaces` duplicates Unity's own types

This package was vendored once (`Polly.Core`'s `.nuspec` lists it under its
`.NETStandard2.0` group) and then un-vendored after a real Unity **6000.3.23f1** Editor
session reported `CS0433` ("type exists in multiple assemblies") for `IAsyncEnumerable<T>`
and `EnumeratorCancellationAttribute` — in `Streaming/IStreamingClient.cs`,
`Api/OpenaiCompatibleApi.Streaming.cs`/`Api/AgentBuilderApi.Streaming.cs`, and
`unity/Runtime/Transport/UnityWebRequestClient.cs`, i.e. everything this package's own
`async IAsyncEnumerable<T>` streaming methods touch. `CS0433` — not a missing-type error —
is itself the proof: it only fires when *two* referenced assemblies both define the exact
same type, so Unity's own `netstandard.dll` under `apiCompatibilityLevel: NET Standard 2.1`
already ships these types natively; the vendored copy was a second, conflicting definition.

Checked before removing, not just deleted outright (inspecting the raw PE metadata with
`System.Reflection.Metadata`, not guessed):

- Every public type `Microsoft.Bcl.AsyncInterfaces` 6.0.0 (`lib/netstandard2.0/`) defines —
  `IAsyncDisposable`, `IAsyncEnumerable<T>`, `IAsyncEnumerator<T>`,
  `EnumeratorCancellationAttribute`, `TaskAsyncEnumerableExtensions`,
  `AsyncIteratorMethodBuilder`, `AsyncIteratorStateMachineAttribute`,
  `ConfiguredAsyncDisposable`, `ConfiguredCancelableAsyncEnumerable<T>`,
  `ManualResetValueTaskSourceCore<T>` — is part of **.NET Standard 2.1's own contract**
  (added for C# 8 async-stream support), not an extension beyond it. There is nothing in
  this package a genuine NET Standard 2.1 target lacks.
- `Polly.Core.dll` itself (the only vendored file that pulls this package in) was checked
  the same way: the only member reference it makes into this package's surface is
  `System.IAsyncDisposable` — nothing wider. `Polly.dll`, `System.ComponentModel.Annotations.dll`
  and `JsonSubTypes.dll` define and need nothing from it either.
- `Microsoft.Bcl.AsyncInterfaces`' own sole further dependency (besides `netstandard`) is
  `System.Threading.Tasks.Extensions` — the exact package the section above already proved
  unnecessary on Unity's NET Standard 2.1 profile. Removing this DLL does not reopen that
  question; if anything it is the same finding, one dependency further up the graph.

**If a future `Polly`/`Polly.Core` version bump's `.nuspec` lists `Microsoft.Bcl.AsyncInterfaces`
again, do not re-vendor it without re-running this check** — re-adding it will reintroduce
the exact `CS0433` this section documents. `../../generate.py` never touches this folder, so
nothing here is regenerated automatically; this file is the only guard against reintroducing
it, which is why the warning is written out in full rather than left implicit.

**Compatibility requirement, unchanged by this fix:** this package's streaming surface
already required the consuming Unity project's `apiCompatibilityLevel` to be
`NET Standard 2.1` (the SDK's own code uses `async IAsyncEnumerable<T>` and
`[EnumeratorCancellation]` directly) — already true for `dojo-game-app`
(`ProjectSettings/ProjectSettings.asset:929`). This fix removes a vendored assembly that
was fighting that same requirement, not adds a new one; no consumer needs to change their
project's API compatibility level, and none needs to upgrade to a newer Unity version —
that is exactly the setup that surfaced this bug in the first place.

**What I could not verify:** no Unity Editor is available in this environment. I confirmed
the fix via IL-level metadata inspection and by cross-referencing the .NET Standard 2.1 API
list, not by watching either Unity 6000.3.23f1 or 6000.6 actually compile this package clean
afterward — that check still needs a real Editor session, the same way the
`System.ComponentModel.Annotations` finding above did.

## Corrected: `System.ComponentModel.Annotations` *is* needed

An earlier version of this package omitted this file too, on the assumption that
`System.ComponentModel.DataAnnotations` was already part of Unity's own
`NET Standard 2.1`-compatible class libraries — true for a plain `dotnet build`
(confirmed: removing the package from `HiroAi.csproj` and rebuilding still succeeds), but
**false for Unity's actual Mono/IL2CPP runtime**. A real Unity 6000.6.2f1 Editor session
compiling this package produced exactly five distinct errors, all downstream of the same
missing namespace:

```
error CS0234: The type or namespace name 'DataAnnotations' does not exist in the namespace 'System.ComponentModel'
error CS0246: The type or namespace name 'IValidatableObject' could not be found
error CS0246: The type or namespace name 'ValidationContext' could not be found
error CS0246: The type or namespace name 'ValidationResult' could not be found
error CS0538: 'IValidatableObject' in explicit interface declaration is not an interface
```

No `Polly`, `Newtonsoft`, or `ValueTask` errors appeared alongside these — everything else
vendored above was already correct. Adding `System.ComponentModel.Annotations.dll`
resolves all five.

**The lesson, not just the fix:** a plain `dotnet build` compiling clean is evidence about
.NET Standard 2.1's reference surface, not about what Unity's Mono/IL2CPP class libraries
actually ship — the two are not the same thing even though this project targets "NET
Standard 2.1" API compatibility. Don't extend the "confirmed via `dotnet build`" reasoning
to a Unity-specific claim without a real Unity compile to back it — this file's own
previous revision did exactly that.

## Regeneration

These four files are committed binaries, not generated — `../../generate.py` does not
touch this folder. Update them by re-fetching the matching version from `nuget.org` if
a `PackageReference` version ever changes in `../src/HiroAi/HiroAi.csproj`.
