# Vendored dependencies

The generated `Model/*.cs` classes reference two NuGet packages directly, whose types
must resolve for the mirrored Unity assembly to compile. UPM cannot resolve NuGet
packages, so the real, unmodified binaries are vendored here instead of referenced via
`PackageReference`.

## What's here, and why

| File | From | Why it's needed |
|---|---|---|
| `System.ComponentModel.Annotations.dll` | `System.ComponentModel.Annotations` 4.5.0, `lib/netstandard2.0/` | The generated `Model/*.cs` classes reference `[Required]`/`IValidatableObject`/etc. directly — confirmed needed, see below |
| `JsonSubTypes.dll` | `JsonSubTypes` 2.0.1, `lib/netstandard2.0/` | Generated `oneOf`/discriminator models (e.g. `Model/BuilderChatRequestResumePayload.cs`) reference it directly for their custom `JsonConverter` |

Both are MIT (.NET Foundation / manuc66). No source was modified — these are the
unmodified `netstandard2.0` `lib/` binaries from each package's own `.nupkg` (not the
`ref/`-only assembly some packages also ship, which has no method bodies and only works
at compile time in a normal .NET build). `JsonSubTypes`' own `.NETStandard2.0`
dependency group lists only `Newtonsoft.Json`, which the consuming Unity project already
supplies via `com.unity.nuget.newtonsoft-json` — confirmed by checking `JsonSubTypes.dll`'s
own referenced-assembly table, not guessed — so nothing further to vendor for it.

**Only these two.** `Polly`/`Polly.Core` were vendored here for a while too, and are not
anymore — see the next section for why, and for why the fix is at the *generation* level
(`../../generate.py`) rather than another entry in this table.

## Polly is not vendored here — its only two callers are excluded from the Unity mirror instead

`ApiClient.cs` and `RetryConfiguration.cs` (`Client/`, generated) reference `Polly`
directly, and are the *only* files in the entire package that do — confirmed with
`grep -rl Polly src/HiroAi`. Neither is ever used by anything Unity actually
constructs: Unity always talks to the API through `UnityWebRequestClient` (this
package's alternate `ISynchronousClient`/`IAsynchronousClient`/`IStreamingClient`
implementation), never through the generated default `ApiClient`. Retry behavior for
real callers lives entirely in `dojo-game-app`'s own domain layer instead — e.g.
`HiroAgentChat.AskAsync`'s three-attempt loop — with no dependency on Polly at all.
Nothing in this repo's own tests constructs `new ApiClient(...)` or references
`RetryConfiguration` either.

So mirroring `ApiClient.cs`/`RetryConfiguration.cs` into Unity pulled in a dependency
for a code path nothing used, and that dependency turned out to be a real problem in
two separate ways once actually exercised on a real Unity Editor:

1. **Compile-time (`CS0433`).** `Polly.Core`'s `.nuspec` lists `Microsoft.Bcl.AsyncInterfaces`
   as a dependency, which was vendored alongside `Polly.dll`/`Polly.Core.dll` for a
   while. A Unity **6000.3.23f1** Editor session then reported `CS0433` ("type exists
   in multiple assemblies") for `IAsyncEnumerable<T>` and
   `EnumeratorCancellationAttribute` — in `Streaming/IStreamingClient.cs`,
   `Api/OpenaiCompatibleApi.Streaming.cs`/`Api/AgentBuilderApi.Streaming.cs`, and
   `Transport/UnityWebRequestClient.cs`. `CS0433` is itself the proof: it only fires
   when two referenced assemblies both define the exact same type, so Unity's own
   `netstandard.dll` under `apiCompatibilityLevel: NET Standard 2.1` already ships
   these types natively — checked with `System.Reflection.Metadata` before concluding
   this, not guessed: every public type `Microsoft.Bcl.AsyncInterfaces` 6.0.0 defines
   (`IAsyncDisposable`, `IAsyncEnumerable<T>`, `IAsyncEnumerator<T>`,
   `EnumeratorCancellationAttribute`, `TaskAsyncEnumerableExtensions`,
   `AsyncIteratorMethodBuilder`, `AsyncIteratorStateMachineAttribute`,
   `ConfiguredAsyncDisposable`, `ConfiguredCancelableAsyncEnumerable<T>`,
   `ManualResetValueTaskSourceCore<T>`) is part of **.NET Standard 2.1's own contract**,
   not an extension beyond it.
2. **Assembly-load-time validation, after (1) was fixed by simply deleting the
   vendored `Microsoft.Bcl.AsyncInterfaces.dll`.** Unity's plugin importer validates a
   precompiled DLL's own `AssemblyRef` table at load time, independently of whether the
   C# compiler can resolve the *types* it needs some other way — it needs an assembly
   by the exact referenced name to be present, full stop. `Polly.Core.dll`'s own
   metadata references `Microsoft.Bcl.AsyncInterfaces` (confirmed present even though
   the only member it actually calls into that surface is `System.IAsyncDisposable`)
   *and* `System.Runtime.CompilerServices.Unsafe` (never vendored at all, at any
   point). With the former deleted, Unity refused to load `Polly.Core` — and therefore
   `Polly`, `HiroAi.Unity`, and every assembly depending on it — over both
   unresolvable references. Re-vendoring `Microsoft.Bcl.AsyncInterfaces` would undo
   fix (1); vendoring `System.Runtime.CompilerServices.Unsafe` on top would only trade
   one validation failure for chasing the next link in the same chain (and reintroduce
   whatever *that* package's own dependencies turn out to need, unbounded).

Excluding `ApiClient.cs`/`RetryConfiguration.cs` removes the dependency at its root
instead of chasing its graph one link at a time. `Client/ApiClient.Streaming.cs` (the
plain-.NET, `HttpClient`-based streaming transport, hand-written earlier for the .NET
package) is excluded alongside them even though it does not itself reference Polly:
it is `partial class ApiClient`, and cannot compile without `ApiClient.cs`'s own
declaration (constructors, `Configuration`/`Client` fields) in the same assembly. None
of the three cost the Unity package anything real — Unity was never able to construct
or use any of them in the first place.

**The mechanism:** `../../generate.py`'s `UNITY_EXCLUDED_FILES` names these three paths
explicitly, and `mirror_unity_package()` deletes them (and their `.meta`s, if present
from an earlier run) from the Unity mirror every time it regenerates, even though
`shutil.copytree` would otherwise bring them across with the rest of `Client/`. The
plain `.NET` package is untouched — `src/HiroAi/Client/ApiClient.cs`,
`RetryConfiguration.cs` and `ApiClient.Streaming.cs` are still generated and shipped
there normally, with `Polly`/`Polly.Core` resolved the ordinary way via
`PackageReference` in `HiroAi.csproj`; only what reaches `unity/Runtime/Generated/`
changed. **If a future generator run or manual edit ever re-adds Polly-referencing code
outside these three files, or a future Polly version bump makes some *other* file
reference it too, this exclusion list stops covering the actual dependency** — re-run
the same check (`grep -rl Polly src/HiroAi`) before assuming it still does.

**Compatibility requirement, unchanged by any of this:** this package's streaming
surface already required the consuming Unity project's `apiCompatibilityLevel` to be
`NET Standard 2.1` (the SDK's own code uses `async IAsyncEnumerable<T>` and
`[EnumeratorCancellation]` directly) — already true for `dojo-game-app`
(`ProjectSettings/ProjectSettings.asset:929`). Nothing here asks a consumer to change
their API compatibility level or upgrade to a newer Unity version — 6000.3.23f1, the
version that surfaced both bugs above, remains fully supported; upgrading to work
around either was never the fix.

**What I could not verify:** no Unity Editor is available in this environment. Both
findings above (the `CS0433` cause and the assembly-validation cause) come from a real
Unity 6000.3.23f1 session's own reported errors, and the fix was built by inspecting
`Polly.Core.dll`'s and `Microsoft.Bcl.AsyncInterfaces.dll`'s actual PE metadata with
`System.Reflection.Metadata` (not guessed) to confirm nothing still needs either
package once `ApiClient`/`RetryConfiguration`/`ApiClient.Streaming` are excluded — but
I have not watched Unity actually compile *and load* the resulting package clean
afterward, on 6000.3.23f1 or on 6000.6. That still needs a real Editor session — please
re-run the build, confirm no assembly-validation warnings appear in the Console, and
exercise agent listing and chat (buffered and streamed) end to end.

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
previous revision did exactly that. The Polly saga above is the same lesson twice more:
once for a duplicate-type error a plain `dotnet build` cannot produce at all (nothing
duplicate-defines those types in a normal .NET graph), and once for an assembly-load-time
validation step a plain `dotnet build` doesn't perform in the first place.

## Regeneration

These two files are committed binaries, not generated — `../../generate.py` does not
touch this folder. Update them by re-fetching the matching version from `nuget.org` if
a `PackageReference` version ever changes in `../src/HiroAi/HiroAi.csproj`. Before
vendoring anything new here for a `Client/`-originating reference, check whether
`generate.py`'s `UNITY_EXCLUDED_FILES` is the better fix first — as it was for Polly.
