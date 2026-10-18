# hkt-ass-review-ui

Local review UI for one HKT48 show. Open a feedback pack and a LOD video, play on the same clock as the English ASS, and edit cues. The ASS file stays unchanged. Subtitle edits append to `review_decisions.jsonl`. The speaker export is `review/speaker_decisions.jsonl`: a header, then one final decision per cue.

The contract is [SPEC.md](SPEC.md).

## Run

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download). Windows and macOS builds pull the matching LibVLC native package when you build on that OS. On Linux, install the shared library and the video-output plugins:

```bash
sudo apt install libvlc-dev vlc-plugin-base vlc-plugin-video-output
```

`libvlc-dev` supplies `libvlc.so`, which LibVLCSharp loads. `vlc-plugin-video-output` draws the picture.

Decoding defaults to software. VA-API and VDPAU on AMD (`radeonsi`) drop H.264 frames after a seek, and playback then stutters forward. Set `HKT_REVIEW_HW_DECODE` to turn hardware decoding back on: `any`, `vaapi`, `vdpau`, `dxva2`, `d3d11va`, `nvdec`, or `videotoolbox`. Unset, `0`, or `none` keeps software decoding.

```bash
HKT_REVIEW_HW_DECODE=any dotnet run --project src/HktReview.App
```

From this directory:

```bash
dotnet run --project src/HktReview.App
```

You can also pass a pack and a video:

```bash
dotnet run --project src/HktReview.App -- path/to/show path/to/video.mp4
```

`dotnet test` checks the ASS reader, the patch fold, both logs, and a view-model pass. Those tests do not rewrite `samples/one-show`.

## What the window does

- **Open pack** chooses the show folder (`show.json`, the ASS, optional `diarization/speaker_hints.tsv` and `.json`).
- **Open video** chooses the local LOD file. The transport clock is that file. There is no separate offset.
- The cue list shows Start, End, Name, raw Text, hint, and confidence on every row. Click a row to seek, including the row that is already selected. Click a speech cue's Name cell to open the speaker grid.
- Speed steps are 0.5×, 0.75×, 1×, 1.25×, 1.5×, and 2×.
- **Set text**, **Set in**, **Set out**, nudge the whole cue ±0.10 s / ±0.01 s, and nudge only the start (`Q`/`W`) or only the end (`E`/`R`) by the same steps (Shift is 0.01 s), **Merge next**, **Delete**, **Insert**, and **Insert note** append to `<show>/review_decisions.jsonl`. A boundary nudge that would collapse the cue is refused.
- **Split at playhead** on a speech cue writes `parts[]` with a speaker on each part into `review/speaker_decisions.jsonl`, and the matching subtitle split. Part 2 defaults to part 1 until the part-2 picker is set. A note splits in the subtitle patch only.
- **Confirm hint** (`C`), **Fix speaker**, **Unsure**, **Text mismatch** (`M`), and **Split speakers** write `review/speaker_decisions.jsonl`. That file is the speaker export: a header (`show_id`, hints file, SHA-256), then the latest decision for each cue. Earlier edits stay in `review/speaker_decisions.history.jsonl`. Confirm agrees with the hint (`action` is `confirm`, `hint_was` is the hint string) and is how hint accuracy is measured. Confirm, fix, and split also append the matching subtitle op. `solo clean` (`S`) is only on the speaker log and is written on every decision, including `false`. It defaults on for a single named speaker and off for `All`, `Multiple`, and `Crowd`, which are never enrollment seeds. `S` rewrites the saved bool when the cue already has a decision. The row mark shows `S` for a saved seed and `≠` for a text mismatch.
- The picker opens as a grid: `show.json` members, then All, Multiple, Crowd, and Unknown, plus a Guest box. A unique nickname is the button label; the stored value is the full `members[].name`. Search filters that order. Arrow keys move, Enter picks, and Esc closes. Kokoha Eguchi and Kokoha Fujino stay separate, as do Yuka Akiyoshi and Yuka Eura. An untouched `Member` line is amber until a speaker decision exists.
- **Unsure hints** shows only cues whose hint confidence is `unsure`. **Spot-check** shows the same seeded sample of 15 `high` lines for a show. In those queues, confirm, fix, and unsure move to the next line.
- Speaker lines write `speaker` (canonical full name), optional `speaker_display`, `cue_end`, `hint_was`, `confidence_was`, `solo_clean`, and `text_mismatch`. Older lines that say `name` still read. `review_decisions.jsonl` is not a second speaker export.

The ASS path is marked read-only. Nothing in the app opens it for writing.

## Layout

```
src/HktReview.Domain     cues, fold, edit records
src/HktReview.IO         readers and append-only logs
src/HktReview.App        Avalonia + LibVLC window
samples/one-show         tiny pack, no video and no decision logs
```

HKT Loremaster is out of this version. A later build may show read-only glossary hints. It will not write lore.
