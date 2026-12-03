# .NET 11 notes

Checked against the GA release, SDK **11.0.100** (10 November 2026). This repo targets `net11.0`. C# 15 is the default language version for that TFM (`LangVersion` is unset and resolves to 15.0).

## Status

| Item | Status | Source |
| --- | --- | --- |
| .NET 11 GA, SDK 11.0.100 | Shipped | [Release notes](https://github.com/dotnet/core/blob/main/release-notes/11.0/11.0.0/11.0.0.md), [download](https://dotnet.microsoft.com/download/dotnet/11.0) |
| Runtime async | Stable opt-in. `<Features>runtime-async=on</Features>` no longer needs `<EnablePreviewFeatures>`. The BCL itself is built with it. Opt out with `<UseRuntimeAsync>false</UseRuntimeAsync>`. Not on unless the project sets the feature. | [Runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) |
| C# 15 unions | Shipped. Only memory safety still needs `preview`. | [C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15), [spec](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/proposals/csharp-15.0/unions), [csharplang#9662](https://github.com/dotnet/csharplang/issues/9662), [blog](https://devblogs.microsoft.com/dotnet/csharp-15-union-types/) |
| Closed hierarchies | Shipped with C# 15. `closed` is implicitly abstract and exhaustive for direct subtypes in the same assembly. | [C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15), [spec](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/proposals/csharp-15.0/closed-hierarchies), [csharplang#9499](https://github.com/dotnet/csharplang/issues/9499) |
| Collection expression arguments (`with(...)`) | Shipped | [C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15) |
| Extension indexers, labeled `break` / `continue` | Shipped | [C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15) |
| Memory safety (`unsafe` expression, pointer relaxations, `updated-memory-safety-rules`) | Preview. Needs `LangVersion` `preview`. | [C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15) |
| `System.Text.Json` unions and JSON Lines | Shipped. A union serializes as the active case, with no discriminator. JSON Lines is `SerializeAsyncEnumerable(..., topLevelValues: true)`. | [Libraries](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries), [union serialization](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/union-types) |
| `UnionAttribute` / `IUnion` | Shipped as compiler scaffolding, not an API this app calls. | [Libraries](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries) |
| x86-64 baseline | JIT/AOT now requires x86-64-v2 (`CX16`, `POPCNT`, `SSE4.2`, and the rest of that set). | [Runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) |
| Avalonia 12.2 | Desktop builds of 11.x still run on .NET 11. 12.2 is the release that added a .NET 11 target. `Avalonia.Controls.DataGrid` 12.2.1 is not on NuGet; 12.1.2 is the latest and depends on Avalonia `>= 12.1.0`. | [Avalonia 12.2](https://avaloniaui.net/blog/release-12-2) |

## Adopted here

- **Runtime async** on every project via `Directory.Build.props`. The file-picker methods in `MainWindow.axaml.cs` are the async code. The feature is the documented stable opt-in.
- **`OverlapVerdict`** union (`UnreviewedOverlap`, `RealOverlap`, `SpeakerChangeOverlap`, `NoSecondVoiceOverlap`, `OtherOverlap`). `OverlapVerdicts.Wire` / `Parse` still write and read the same verdict strings. An unknown string stays `OtherOverlap` and is not treated as reviewed.
- **`SpeakerAction`** union (`ConfirmSpeaker`, `FixedSpeaker`, `UnsureSpeaker`, `SplitSpeaker`) with `SpeakerActionJsonConverter`, so `speaker_decisions.jsonl` still stores `confirm`, `fix`, `unsure`, and `split`. The status text switch no longer has a discard arm.
- **`StructuralUndo`** closed hierarchy (`MergeUndo`, `DeleteUndo`). It pairs the patch that is cancelled with the `undo_merge` or `undo_delete` patch that is appended. The JSON op names stay on `PatchOpKind`.
- **Collection expression arguments** for ordinal `Dictionary` / `HashSet` construction, and the cue-row pool's capacity (`[with(capacity: Rows.Count)]`).

## Skipped

- **Memory safety.** Still preview.
- **Default `System.Text.Json` union serialization.** It writes the case value, not the string tokens these files already use. The converters above keep the files the same. Closed-hierarchy polymorphism (`InferClosedTypePolymorphism`) would add a type discriminator, so `StructuralUndo` is not serialized.
- **JSON Lines API.** `JsonlLog` already writes one compact object and a line feed, and it also reads a JSON array or blank lines. `SerializeAsyncEnumerable` does not replace that reader.
- **Replacing `PatchOpKind`.** That enum is already closed, and `JsonStringEnumMemberName` is the `review_decisions.jsonl` contract. The undo pairing was the part that was not tied together; `StructuralUndo` covers it.
- **Extension indexers and labeled jumps.** Nothing in this app indexes a sequence as if it were a list, and no nested loop escapes with a flag or `goto`.
- **xUnit v3 / v4.** The tests stay on xUnit 2.9.3, which is the latest 2.x and runs on `net11.0`. The runner is 3.1.5 and `Microsoft.NET.Test.Sdk` is 18.12.0. Moving to the Microsoft Testing Platform would change how `dotnet test` is invoked.
