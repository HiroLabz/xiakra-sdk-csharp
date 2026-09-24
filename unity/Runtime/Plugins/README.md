# Vendored dependencies

`ApiClient.cs` and `RetryConfiguration.cs` (in `../Generated/Client/`) reference `Polly`
directly, and every generated `Api/*.cs` class's own default constructors reference
`ApiClient` itself (`new HiroAi.Client.ApiClient(...)`) — so `Polly` must resolve for
the mirrored Unity assembly to compile at all, even though this package's actual Unity
transport (`UnityWebRequestClient`, used via the generated classes' alternate
constructor) never constructs or calls into `ApiClient` at runtime. UPM cannot resolve
NuGet packages, so the real, unmodified binaries are vendored here instead of
referenced via `PackageReference`.

**A `Client/`-file-exclusion approach was tried and reverted** — see "Two things that
looked like fixes and were not" below before changing anything here again.

## What's here, and why

Resolved from Polly 8.1.0's actual dependency graph (`nuget.org`, not guessed):

| File | From | Why it's needed |
|---|---|---|
| `Polly.dll` | `Polly` 8.1.0, `lib/netstandard2.0/` | What `ApiClient.cs`/`RetryConfiguration.cs` reference directly |
| `Polly.Core.dll` | `Polly.Core` 8.1.0, `lib/netstandard2.0/` | `Polly`'s own required dependency (its `.nuspec`, `.NETStandard2.0` group) |
| `Microsoft.Bcl.AsyncInterfaces.dll` | `Microsoft.Bcl.AsyncInterfaces` 6.0.0, **`lib/netstandard2.1/`** | `Polly.Core.dll`'s own `AssemblyRef` table names it at version `6.0.0.0` — see "Two versions of the same package" below for why this is the `netstandard2.1`, not `netstandard2.0`, binary |
| `System.Runtime.CompilerServices.Unsafe.dll` | `System.Runtime.CompilerServices.Unsafe` **4.5.3**, `lib/netstandard2.0/` | `Polly.Core.dll`'s own `AssemblyRef` table names it at version `4.0.4.1` — package version 4.5.3 is the one whose `netstandard2.0` binary actually reports that assembly version (checked, not assumed: 6.0.0's reports `6.0.0.0` and does not satisfy Unity's reference validation) |
| `System.ComponentModel.Annotations.dll` | `System.ComponentModel.Annotations` 4.5.0, `lib/netstandard2.0/` | The generated `Model/*.cs` classes reference `[Required]`/`IValidatableObject`/etc. directly — confirmed needed, see below |
| `JsonSubTypes.dll` | `JsonSubTypes` 2.0.1, `lib/netstandard2.0/` | Generated `oneOf`/discriminator models (e.g. `Model/BuilderChatRequestResumePayload.cs`) reference it directly for their custom `JsonConverter` |

`Polly` and `Polly.Core` are BSD-3-Clause (App vNext); the rest are MIT (.NET
Foundation / manuc66). No source was modified anywhere in this table — every file is
the unmodified binary from its package's own `.nupkg` (not the `ref/`-only assembly
some packages also ship, which has no method bodies and only works at compile time in
a normal .NET build). `JsonSubTypes`' own `.NETStandard2.0` dependency group lists
only `Newtonsoft.Json`, which the consuming Unity project already supplies via
`com.unity.nuget.newtonsoft-json` — nothing further to vendor for it.

## Two versions of the same package: why `Microsoft.Bcl.AsyncInterfaces.dll` is the `netstandard2.1` binary, not `netstandard2.0`

The obvious choice — the `netstandard2.0` binary, matching every other file in this
folder — is **wrong**, and shipped here once before being corrected. Package version
6.0.0 ships *both* a `netstandard2.0` and a `netstandard2.1` `lib/` folder, and they are
not interchangeable:

- **`lib/netstandard2.0/Microsoft.Bcl.AsyncInterfaces.dll`** genuinely *defines*
  `IAsyncDisposable`, `IAsyncEnumerable<T>`, `IAsyncEnumerator<T>`,
  `EnumeratorCancellationAttribute`, `TaskAsyncEnumerableExtensions`,
  `AsyncIteratorMethodBuilder`, `AsyncIteratorStateMachineAttribute`,
  `ConfiguredAsyncDisposable`, `ConfiguredCancelableAsyncEnumerable<T>` and
  `ManualResetValueTaskSourceCore<T>` (checked with `System.Reflection.Metadata`, not
  guessed) — every one of which is *also* part of **.NET Standard 2.1's own contract**,
  which Unity's `netstandard.dll` under `apiCompatibilityLevel: NET Standard 2.1`
  already ships natively. Vendoring this binary caused a real Unity **6000.3.23f1**
  Editor session to report `CS0433` ("type exists in multiple assemblies") for
  `IAsyncEnumerable<T>` and `EnumeratorCancellationAttribute`, in
  `Streaming/IStreamingClient.cs`, `Api/OpenaiCompatibleApi.Streaming.cs`/
  `Api/AgentBuilderApi.Streaming.cs`, and `Transport/UnityWebRequestClient.cs` — i.e.
  everywhere this package's own `async IAsyncEnumerable<T>` streaming methods touch.
- **`lib/netstandard2.1/Microsoft.Bcl.AsyncInterfaces.dll`** — same package version, same
  reported assembly version (`6.0.0.0`, confirmed) — defines **zero public types**.
  Checked directly: its own type-definition table is empty, and its only referenced
  assembly is `netstandard 2.1.0.0`. It exists purely so code compiled against
  `netstandard2.0` (where these types were *not* yet native) still finds an assembly by
  this name when running somewhere that already has the real types some other way —
  exactly Unity's situation. This is the binary vendored here. It cannot duplicate a
  type it does not define, and it satisfies `Polly.Core.dll`'s `AssemblyRef` (name
  *and* version — both matter to Unity's plugin validator, and both match exactly).

`System.Runtime.CompilerServices.Unsafe` needed the same kind of care but landed on the
opposite answer: `Polly.Core.dll` needs `Unsafe` the *type* (its `System.Runtime.CompilerServices.Unsafe`
static class, used for low-level pointer manipulation), which is genuinely **not** part
of any BCL/corlib on any target framework this package ships for — confirmed by
checking even the package's own `net6.0` binary, running on a real modern .NET runtime,
still *defines* `Unsafe` itself rather than forwarding to corlib. So the real,
type-defining `netstandard2.0` binary is the right one to vendor here — the risk that
sank the `netstandard2.0` `Microsoft.Bcl.AsyncInterfaces.dll` binary (defining a type
Unity already has) does not apply, because Unity never had this one. The only care
needed was the **package version**: `Polly.Core.dll`'s `AssemblyRef` names
`System.Runtime.CompilerServices.Unsafe` at assembly version `4.0.4.1`, and NuGet
package versions of this package do not track their own assembly version 1:1 — package
`6.0.0`'s `netstandard2.0` binary reports assembly version `6.0.0.0` (a mismatch), while
package **`4.5.3`**'s `netstandard2.0` binary reports `4.0.4.1` (checked directly, an
exact match). That is the version vendored here, not the newest one.

**The general lesson, stated once so it doesn't have to be relearned per-package:**
resolving "which NuGet package version" is not enough on its own for a vendored plugin
DLL — Unity's plugin validator checks the *referencing* assembly's exact recorded name
and version against what is actually present, so the vendored file's own reported
identity (read its metadata, don't infer it from the package version number on the
box) has to match what `Polly.Core.dll` (or whichever DLL is doing the referencing)
actually asked for.

## Two things that looked like fixes and were not

**Attempt 1: delete `Microsoft.Bcl.AsyncInterfaces.dll` outright.** This fixed the
`CS0433` above, but Unity's plugin importer then refused to load `Polly.Core.dll` at
all — a *different* check than the C# compiler's: it validates a precompiled DLL's own
`AssemblyRef` table at load time regardless of whether the compiler can resolve the
types it needs some other way, and it needs an assembly by the exact referenced name
*present*, full stop. With `Microsoft.Bcl.AsyncInterfaces` gone and
`System.Runtime.CompilerServices.Unsafe` never vendored at all, both references failed
validation, and `Polly.Core`, `Polly`, `HiroAi.Unity`, and every assembly depending on
transitively refused to load. The real fix needed *both* problems solved together, not
either alone — see the section above for how.

**Attempt 2: exclude `ApiClient.cs`/`RetryConfiguration.cs`/`ApiClient.Streaming.cs`
from the Unity mirror instead of vendoring Polly's dependencies at all.** `Polly` is
referenced *directly* by only those two files (confirmed: `grep -rl Polly src/HiroAi`
finds exactly them), and nothing in this repo's tests or in `dojo-game-app` ever
constructs `ApiClient` or configures `RetryConfiguration` — retry behavior for real
callers lives entirely in `dojo-game-app`'s own domain layer instead (e.g.
`HiroAgentChat`'s three-attempt loop), independent of Polly. That made excluding those
files look like it would remove the Polly dependency for free. It does not: **every
one of this package's ~40 generated `Api/*.cs` classes has its own default
constructors that call `new HiroAi.Client.ApiClient(...)` directly** (confirmed:
`grep -n "new HiroAi.Client.ApiClient" src/HiroAi/Api/AgentsApi.cs` and the same in
every other `*Api.cs`) — a reference the C# compiler must resolve at compile time
whether or not that constructor overload is ever actually called. Excluding
`ApiClient.cs` left `ApiClient` undefined and broke compilation with `CS0234` across
every single generated API class, a far larger breakage than the one being fixed. This
was reverted in full (`git revert`, restoring the three files, their original `.meta`
GUIDs, and `Polly.dll`/`Polly.Core.dll`) before the real fix — vendoring the *correct*
variant of each dependency, above — was made.

**Compatibility requirement, unchanged by any of this:** this package's streaming
surface already required the consuming Unity project's `apiCompatibilityLevel` to be
`NET Standard 2.1` (the SDK's own code uses `async IAsyncEnumerable<T>` and
`[EnumeratorCancellation]` directly) — already true for `dojo-game-app`
(`ProjectSettings/ProjectSettings.asset:929`). Nothing here asks a consumer to change
their API compatibility level or upgrade Unity versions — 6000.3.23f1, the version that
surfaced every bug described above, remains fully supported; upgrading to work around
any of them was never the fix.

**What I could not verify:** no Unity Editor is available in this environment. Both
the `CS0433` and the assembly-load-validation failures above come from a real Unity
6000.3.23f1 session's own reported errors, and the fix was built by inspecting every
vendored file's actual PE metadata (`System.Reflection.Metadata`: public types, its own
reported assembly identity, and its own further `AssemblyRef`s) against exactly what
`Polly.Core.dll` asks for — not guessed, and not re-derived from a plain `dotnet build`
(which exercises none of this: it never runs Unity's plugin validator and never sees
this folder at all). I have not watched Unity actually compile *and load* the resulting
package clean, on 6000.3.23f1 or on 6000.6, and have not exercised agent listing or
chat (buffered or streamed) end to end. Please re-resolve the package, confirm the
Console shows no compile errors *and* no assembly-validation warnings on load, and
exercise both.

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
actually ship, and not about Unity's separate plugin-load-time assembly validation either
— none of the three are the same thing, even though this project targets "NET Standard
2.1" API compatibility throughout. Don't extend "confirmed via `dotnet build`" reasoning
to a Unity-specific claim, compile-time or load-time, without a real Unity Editor check to
back it — this file's own history is three separate instances of that exact mistake.

## What's deliberately NOT vendored here

`Polly.Core`'s `.NETStandard2.0` dependency group also lists
`System.Threading.Tasks.Extensions` (4.5.4) — a compatibility-shim package that exists
only to backfill `ValueTask`/`ValueTask<T>`, which real testing confirms Unity's own
class libraries already provide under `apiCompatibilityLevel: NET Standard 2.1`
(`dojo-game-app/ProjectSettings/ProjectSettings.asset:929`): no `ValueTask`-related
compile error, and no assembly-validation failure for `System.Threading.Tasks.Extensions`
specifically, appeared in the real Unity 6000.3.23f1 report that drove every fix above —
only `Microsoft.Bcl.AsyncInterfaces` and `System.Runtime.CompilerServices.Unsafe` were
ever flagged as unresolvable. Vendoring a second copy of `System.Threading.Tasks.Extensions`
would risk exactly the `CS0433` the `netstandard2.0` `Microsoft.Bcl.AsyncInterfaces.dll`
binary caused, for no reported need.

## Regeneration

These six files are committed binaries, not generated — `../../generate.py` does not
touch this folder. Update them by re-fetching the matching version from `nuget.org` if
a `PackageReference` version ever changes in `../src/HiroAi/HiroAi.csproj` — and when you
do, re-check each new binary's own reported assembly identity against what the DLL that
references it actually asks for (its `AssemblyRef` table), the same way this file's own
two-versions-of-the-same-package section had to. Don't assume the newest package version
is the right one to vendor; it was not, twice, in this exact folder.
