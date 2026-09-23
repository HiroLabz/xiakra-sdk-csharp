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
| `Microsoft.Bcl.AsyncInterfaces.dll` | `Microsoft.Bcl.AsyncInterfaces` 6.0.0, `lib/netstandard2.0/` | `Polly.Core`'s own required dependency |
| `System.ComponentModel.Annotations.dll` | `System.ComponentModel.Annotations` 4.5.0, `lib/netstandard2.0/` | The generated `Model/*.cs` classes reference `[Required]`/`IValidatableObject`/etc. directly — confirmed needed, see below |
| `JsonSubTypes.dll` | `JsonSubTypes` 2.0.1, `lib/netstandard2.0/` | Generated `oneOf`/discriminator models (e.g. `Model/BuilderChatRequestResumePayload.cs`) reference it directly for their custom `JsonConverter` |

`Polly` and `Polly.Core` are BSD-3-Clause (App vNext); `Microsoft.Bcl.AsyncInterfaces`,
`System.ComponentModel.Annotations` and `JsonSubTypes` are MIT (.NET Foundation /
manuc66). No source was modified — these are the unmodified `netstandard2.0` `lib/`
binaries from each package's own `.nupkg` (not the `ref/`-only assembly some of these
packages also ship, which has no method bodies and only works at compile time in a
normal .NET build). `JsonSubTypes`' own `.NETStandard2.0` dependency group lists only
`Newtonsoft.Json`, which the consuming Unity project already supplies via
`com.unity.nuget.newtonsoft-json` — nothing further to vendor for it.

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

These five files are committed binaries, not generated — `../../generate.py` does not
touch this folder. Update them by re-fetching the matching version from `nuget.org` if
a `PackageReference` version ever changes in `../src/HiroAi/HiroAi.csproj`.
