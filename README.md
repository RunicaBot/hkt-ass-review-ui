# hkt-ass-review-ui

Local review UI for one HKT48 show: play a LOD video, read an English ASS, edit cues, and write decisions to patch files. The ASS stays untouched. Subtitleist merges the subtitle patch. The diarizer reads the speaker log.

This repository is the **plan and solution skeleton**. It does not play video or edit cues yet. The product contract is [SPEC.md](SPEC.md).

## Open and build

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then from this directory:

```bash
dotnet build HktReview.slnx
dotnet run --project src/HktReview.App
```

`dotnet run` prints the planned window surfaces, the patch paths, and the speaker pairs that must stay distinct, then exits. It does not open a window.

Open `HktReview.slnx` in an IDE that supports XML solution files (current .NET SDK, Visual Studio, or Rider).

## Layout

```
HktReview.slnx
SPEC.md                          product contract
src/HktReview.Domain             cues, patch ops, hints, decisions
src/HktReview.IO                 file-path and reader/writer contracts (stubs)
src/HktReview.App                console stub listing the future shell
samples/one-show                 tiny feedback pack (no video)
```

The implementation host is an Avalonia 11.3+ desktop app using LibVLCSharp.Avalonia 3.10.x. Those packages are not referenced yet. `HktReview.Domain` and `HktReview.IO` stay free of UI types so a later local web host can reuse them.

## Sample pack

[`samples/one-show`](samples/one-show) shows the feedback-pack shape: `show.json`, an English ASS, and `diarization/speaker_hints.tsv` with a JSON twin. Bind a local video yourself when the player exists. The sample has no `review_decisions.jsonl` and no `review/speaker_decisions.jsonl`; the app creates those when a reviewer acts.

## Status

Planning only. The next implementation step is the read path (ASS, `show.json`, hints, in-memory patch fold) against the sample pack, still without a window.
