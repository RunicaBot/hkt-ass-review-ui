# HKT ASS Review

Native desktop app for reviewing Advanced SubStation Alpha (`.ass`) subtitles against a local video. It was built for HKT48 theater and LOD (live-on-demand) shows, and it works for any review pack that pairs an ASS file with a video.

This app is one step of the Japanese-to-English HKT48 subtitle workflow in [HKT48Subtitles](https://github.com/Runican/HKT48Subtitles). The original `.ass` file is never modified. Edits are stored as structured JSONL patch and decision logs under the pack's `review/` folder, then exported as a numbered zip bundle. Those `review/` logs and the zip are the handoff for that workflow.

The window is Avalonia on .NET 11. Playback uses LibVLC. The file contract is [SPEC.md](SPEC.md).

## Overview

Open a show pack and a local video. The cue list and the player share the same timeline: there is no separate audio/video offset. Click a line to seek, then correct text, times, and speaker.

In the [HKT48Subtitles](https://github.com/Runican/HKT48Subtitles) workflow, a review round applies the subtitle patch from this app to the next ASS version. Diarizer produced the optional speaker hints and later joins the speaker decisions.

Two kinds of review notes stay separate:

- **Line notes** are comments about the subtitle text or timing. They go into the subtitle patch. The UI labels them for **Subtitleist**, the downstream step in that workflow that applies that patch to a working copy of the ASS (`subs apply-review` on `review_decisions.jsonl`). This app does not rewrite the ASS.
- **Speaker notes** are comments about who is talking. They go onto the speaker decision. The UI labels them for **Diarizer**, the speaker-diarization step in that workflow that produced optional hints and later joins those decisions.

Optional speaker hints and overlap candidates can be loaded from the pack. Missing hints leave the rest of the UI available.

## Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) 11.0.100 or a later 11.0 release. `global.json` pins 11.0.100 and rolls forward to the latest 11.0 feature band.
- **Linux:** system LibVLC and the video-output plugins:

  ```bash
  sudo apt install libvlc-dev vlc-plugin-base vlc-plugin-video-output
  ```

  `libvlc-dev` supplies `libvlc.so`, which LibVLCSharp loads. `vlc-plugin-video-output` draws the picture. On a typical Debian/Ubuntu install the app also sets `VLC_PLUGIN_PATH` to `/usr/lib/x86_64-linux-gnu/vlc/plugins` when that directory exists and the variable is unset.

- **Windows and macOS:** the matching VideoLAN native NuGet package is restored when you build on that OS (`VideoLAN.LibVLC.Windows` or `VideoLAN.LibVLC.Mac`). No separate LibVLC install is required for a normal build.
- **Optional:** [`mpv`](https://mpv.io/) on `PATH` for the per-row slice loop. Without it, the rest of the app still runs.

## Run

From the repository root:

```bash
dotnet run --project src/HktReview.App
```

You can also pass a pack folder and a video (or an `.ass` file) on the command line:

```bash
dotnet run --project src/HktReview.App -- path/to/show path/to/video.mp4
```

A directory argument opens as a pack. A file ending in `.ass` opens as the subtitle file. Any other existing file is opened as the video. Flags such as `--trace-player` can sit in the same argument list.

In the window, **Open pack** chooses the show folder and **Open video** chooses the local file. The video picker lists `mp4`, `mkv`, `webm`, `mov`, and `m4v`. If `show.json` has a `video` path and that file exists, it is bound on open. Otherwise the last video remembered for that pack is used when the file is still there.

If `show.json` is missing, the pack still opens. When the folder contains exactly one `.ass` file, that file is used. Otherwise the app asks you to pick the ASS. The speaker list is then incomplete.

```bash
dotnet test
```

Tests cover the ASS reader, the patch fold, both logs, and a view-model pass. They copy `samples/one-show` into a temp folder and do not rewrite the sample pack.

## Show pack format

A pack is one folder. Video stays on local storage and is not copied into the pack. [`samples/one-show`](samples/one-show) is a tiny pack with no video and no decision logs.

```
samples/one-show/
  show.json
  sample.en.ass
  diarization/
    speaker_hints.json
    speaker_hints.tsv
```

A fuller pack can also contain:

```
<show>/
  show.json
  <ass path from show.json>
  speaker_hints.tsv              # optional, pack root
  speaker_hints.json             # optional twin, preferred when it parses
  possible_overlaps.tsv          # optional
  diarization/                   # used only when the pack root has no hints / overlaps
    speaker_hints.tsv
    speaker_hints.json
    possible_overlaps.tsv
  review/                        # created by the app
```

### `show.json`

| Field | Required | Meaning |
| --- | --- | --- |
| `title` | yes | Window title |
| `ass` | yes | ASS path relative to the pack |
| `members` | yes | `{ "name", "ja", "nickname?" }`. `name` is the canonical English full name written into the speaker export. `nickname` is the short picker label when it is unique |
| `id` | no | Stable id for session memory, the spot-check sample, and the export header (`show_id`) |
| `video` | no | Default video path, relative or absolute, used when that file exists |

Unknown JSON properties are ignored.

### ASS

The reader uses UTF-8 Dialogue lines only (BOM allowed). Times are `H:MM:SS.cc`. Style `Default` is speech. Style `Note` is a top note; its Text keeps `{\an8}`. Other styles stay visible and use the speech controls. Cue identity is the original Start string. Displayed times can change; identity does not.

### Speaker hints

Hints are optional. The pack root is checked first for `speaker_hints.json` and `speaker_hints.tsv`. `diarization/` is used only when the root has neither file. When both a JSON twin and a TSV exist in the chosen place, JSON is used if it parses, and the TSV is the fallback.

TSV header, tab-separated, in this order:

```
start	end	segment	current_tag	ja_text	hint_name	confidence	top_cos	margin	runner_up
```

`confidence` is `high`, `medium`, or `unsure` (case-insensitive). Extra columns are ignored. A missing required column disables hints and names the column. Hints join to cues on canonical Start.

### Overlap candidates

Optional `possible_overlaps.tsv` sits next to the hints file (pack root, otherwise `diarization/`). Required columns:

```
cue_start	cue_end	segment	text	ja_text	main_speaker	main_confidence	second_voice	change_from	change_to	change_time	source_mode
```

Rows that share `cue_start` and `cue_end` become one review item. The sample pack does not include this file.

## Features and workflow

### Video playback

- Transport: **Previous**, **Play** / **Pause**, **Next**, a seek bar, and **Speed −** / **Speed +**.
- Speed steps: 0.5×, 0.75×, 1×, 1.25×, 1.5×, 2×. Speed changes playback rate only. Stored timestamps stay on the file clock.
- **Space** toggles play and pause when a text box, combo box, or the speaker grid does not have focus.
- Previous / next cue move inside the current queue.
- **Follow playback** is on by default. While the video plays, the list scrolls to the cue under the playhead. Unchecking it leaves scroll and selection where you put them. The choice is remembered per pack.
- The video and the cue list start at half the space between the transport and the editor. Drag the divider. Each side keeps a minimum share (20%–80%). The ratio is stored in `layout.json` in the user data directory (see [Session files](#session-files)).
- After the file plays to the end, a click or Play reopens the same file and seeks once the player can seek. A click stays paused on that line. Play starts there.
- The first open of a file plays muted until the first picture and a full buffer, plus a short settle, then unmutes. Pressing Play during that hold unmutes immediately. See [Playback options](#playback-options--troubleshooting).

### Per-row mpv slice

The far-right **mpv** button opens that row's displayed start–end slice in `mpv`, which must be on `PATH`. The launch uses `--no-config`, volume 130%, speed 0.5×, and an AB loop until that mpv window is closed. A successful launch pauses the in-app player. A player that is already paused stays paused.

The button uses the row it sits on, even when another row is selected. A retime, split, merge, or insert uses the times now on the row. A deleted line in **Deleted lines** uses that line's times.

If no video is loaded, the file is missing, the line has no length, or `mpv` cannot start, the status line says so, nothing is opened, and playback is left as it was.

### Cue list

Each row shows Start, End, Name, raw Text (override tags included), hint, and confidence. The list stays in displayed start order. Confidence chips: `high` green, `medium` amber, `unsure` red.

Row markers:

| Mark | Meaning |
| --- | --- |
| `▶` | Cue under the playhead |
| `✓` | Speaker check: a speaker decision, either half of a split, or an insert that has a speaker |
| `·` and amber Name | Untouched `Member` line (Name is `Member` and the cue has no speaker decision yet) |
| `S` | Saved `solo clean` |
| `≠` | Saved text mismatch |
| `(guest)` after Name | Guest speaker |
| `(no name)` | Empty Name |

Queue filters on the cue-list bar:

| Button | Shows |
| --- | --- |
| **All cues** | The folded list, including notes |
| **High** | Every cue whose hint confidence is `high` |
| **Medium** | Every cue whose hint confidence is `medium` |
| **Unsure hints** | Only `unsure` hints |
| **Spot-check** | A seeded sample of 15 `high` lines (or every high line when the show has fewer). The same pack always yields the same sample |
| **Deleted lines** | Only lines that were deleted |

Switching filters keeps the selected row when it is still listed. In a filtered queue, confirm, fix, and unsure move to the next visible line. Previous / next stay inside that list. Clicking a hint name accepts it and then selects the next visible cue in every queue, including **All cues**.

Click a row to seek, including the row that is already selected. Click a speech cue's Name cell to open the speaker grid. Click a hint name to accept that hint as the row's speaker.

### Subtitle editing

Edits write the subtitle patch under `review/`. The ASS path stays marked read-only.

- **Set text** replaces the raw Text, tags included.
- **Set in** / **Set out** set start or end to the playhead.
- Nudge the whole cue ±0.10 s / ±0.01 s, or nudge only the start (`Q` / `W`) or only the end (`E` / `R`) by the same steps. Shift uses the 0.01 s step. Holding `Q` / `W` / `E` / `R`, or holding a ± timestamp button, previews the move and writes one retime on release. A short click is one step. A nudge that would collapse the cue, or start before zero, is refused.
- **Merge next** keeps the survivor text and records the absorbed line as dropped text. It does not paste the other line into the survivor.
- **Split at playhead** cuts the selected cue at the current time. On a speech cue this also writes a speaker split. Part 2 defaults to part 1 until the part-2 picker is set. A Style `Note` cue splits in the subtitle patch only.
- **Insert** adds a speech line at the playhead (2 seconds long) and needs text plus a speaker. **Insert note** adds a Style `Note` line and prefixes `{\an8}` when that tag is missing.
- **Add line note** stores a comment on the subtitle patch only. It does not change Text, times, or Name. The placeholder is `check audio: …`. Each saved line note has **Edit** and **Delete**.
- **Delete** soft-deletes the selected line. In **Deleted lines**, the same button reads **Undelete** and puts that line back, notes included. Other filters keep hiding deleted lines. You can still add, edit, or remove a line note or speaker note on a deleted line.
- **Delete permanently** is shown only in **Deleted lines**, after the other edit buttons, and is enabled when a deleted line is selected. It drops the line from the review export. An insert is removed as if it was never added. An original ASS cue stays deleted in the subtitle patch, with no review row, notes, or speaker decision.

Right-click undo and timestamp reset:

- Right-click **Merge next** undoes the latest merge only.
- Right-click **Delete** undoes the latest delete only.
- Right-click **Delete permanently** brings back the last line removed that way, still deleted, notes included. Repeated right-clicks walk back through those lines.
- Right-click a Start or End cell puts that one time back to the original ASS value. The other time stays.

### Speaker review and picker

Speech cues show the speaker bar. Style `Note` cues do not take a speaker.

- **Confirm hint** (`C`) agrees with the current hint. That is how hint accuracy is measured.
- **Fix speaker** stores the picked name, or the Guest box. The Guest box waits for **Fix speaker**. Picking a name in the grid writes immediately: confirm when it is the current hint, otherwise fix.
- **Unsure** records that no speaker is assigned.
- **Text mismatch** (`M`) marks that the speaker is right and the translated text is not what was said. The row shows `≠`. Turning it on also writes a line note (the line-note box, or `text mismatch` when that box is empty). Turning it off clears the flag and leaves that line note in place.
- **solo clean** (`S`) marks a clean single-speaker line that a later diarization pass may use as a voice sample. It starts unchecked. `All`, `Multiple`, `Crowd`, `Unknown`, `Member`, and `Note` cannot be seeds. `S` rewrites the saved flag when the cue already has a decision.
- **Split speakers** writes the speaker split for the current cut.

The picker opens as a grid: `show.json` members, then any cue name that is not in the cast, then All, Multiple, Crowd, and Unknown, plus a Guest box. A unique nickname is the button label; the stored value is the full `members[].name`. Search filters that order and also matches the nickname. Arrow keys move, Enter picks, and Esc closes.

Guests and off-cast names:

- The Guest box stores the bare name and `guest: true`. A typed `Guest:` prefix is stripped.
- A name that is not in the cast warns on the status line, and the export sets `off_cast`.

Name disambiguation: the picker is keyed by the full `members[].name`. Kokoha Eguchi and Kokoha Fujino stay separate, as do Yuka Akiyoshi and Yuka Eura. A shared given name such as Kokoha is left as written instead of collapsing to one person. If both members of a pair are in `show.json` under one English name, the window shows a warning.

Right-click a Name cell to confirm the name already shown when the cue has no speaker decision yet. A `Member` or blank name still confirms the hint.

Line notes and speaker notes are separate. **Save speaker note** writes only the speaker comment, after a speaker has been saved. A deleted line can take that note even when no speaker was saved yet. **Edit** loads a note back into its box. **Delete**, or clearing the speaker box and saving, removes that note. Removing either note leaves the other note and the `≠` flag as they were. The row labels them `Line → Subtitleist` and `Speaker → Diarizer`.

### Overlap review

When `possible_overlaps.tsv` loads, an **Overlap review** checkbox appears. The panel stays closed until the box is checked, and it is absent when the file is not there.

For each grouped item you can record:

- Verdict: `real_overlap`, `speaker_change`, or `no_second_voice`
- Line belongs to: a cast name, `both`, or a typed name. The hint under that field is `Who actually said the words in the subtitle`
- Started but cut off: the same choices, or empty
- Stack sub: `yes` or `no`
- An optional note

The time button seeks to the matching cue. **Play** on a detected change seeks to `change_time` minus one second. Loading or reviewing overlaps does not write the subtitle or speaker JSONL files. **Save & export review** writes `review/overlaps_review.tsv` with reviewed items only.

### Save and export review

**Save & export review** is the only export button. It flushes a held retime, then writes under `<show>/review/`. Those files, and the numbered zip, are what the [HKT48Subtitles](https://github.com/Runican/HKT48Subtitles) review round consumes: Subtitleist applies `review_decisions.jsonl`, and Diarizer joins `speaker_decisions.jsonl`.

| File | Role |
| --- | --- |
| `review_decisions.jsonl` | Collapsed subtitle patch to apply (header, then ops) |
| `review_decisions.history.jsonl` | Raw subtitle log |
| `speaker_decisions.jsonl` | One speaker decision per cue (same header) |
| `speaker_decisions.history.jsonl` | Raw speaker log |
| `review_summary.json` | Coverage and counts |
| `review_lines.tsv` | One row per final line, plus a delete row |
| `overlaps_review.jsonl` | Overlap review state, when that review was used |
| `overlaps_review.tsv` | Reviewed overlap items, when `possible_overlaps.tsv` was loaded |
| `<show-id>_review<N>_<YYYYMMDD>.zip` | This save, plus the files listed below |

Both canonical JSONL files start with the same header: `show_id`, ASS path and SHA-256, hints path and SHA-256. If the header's ASS SHA-256 does not match the opened ASS, that file is not applied and is not appended. The status line names the decision file, the ASS path stored in the header, and both hashes. One side can be refused while the other still applies.

The zip contains the summary, the lines TSV, the collapsed subtitle patch, the subtitle history, the speaker decisions, and the overlap files when they exist. It does not include `speaker_decisions.history.jsonl` or `player_trace.log`. Zip entries are file names, not a `review/` folder. `<show-id>` is `show.json` `id`, or the pack folder name when `id` is absent. `N` starts at 1 and skips any earlier review number already in that folder. An existing zip is not replaced.

A line is `reviewed` when the cue list shows the speaker check. Column meanings are in [docs/review-export.md](docs/review-export.md). The full record shapes are in [SPEC.md](SPEC.md).

Edits are written in the background. Save, closing the window, and opening another pack flush that queue first.

## Keyboard and mouse shortcuts

Letter shortcuts do not fire while a text box, combo box, or the speaker grid has focus. `Ctrl+Delete` and `Ctrl+Shift+Delete` still run.

| Input | Action |
| --- | --- |
| `Space` | Play / pause |
| `C` | Confirm hint |
| `S` | Toggle solo clean |
| `M` | Toggle text mismatch |
| `Q` / `W` | Nudge start −0.10 s / +0.10 s |
| `Shift+Q` / `Shift+W` | Nudge start −0.01 s / +0.01 s |
| `E` / `R` | Nudge end −0.10 s / +0.10 s |
| `Shift+E` / `Shift+R` | Nudge end −0.01 s / +0.01 s |
| Hold `Q` / `W` / `E` / `R` | Preview, then write one retime on release |
| `Ctrl+Delete` | Delete the line note being edited, or the last line note |
| `Ctrl+Shift+Delete` | Delete the speaker note |
| Click a cue row | Select and seek to displayed start |
| Click a speech Name cell | Open the speaker grid |
| Right-click Start or End | Reset that time to the original ASS value |
| Right-click Name | Confirm the shown name when the cue has no speaker decision yet |
| Click a hint name | Accept that hint and move to the next visible cue |
| Right-click **Merge next** | Undo the latest merge |
| Right-click **Delete** | Undo the latest delete |
| Right-click **Delete permanently** | Restore the last permanently deleted line (still deleted) |
| **mpv** on a row | Loop that slice in mpv |
| Drag the divider | Resize video vs cue list |
| Speaker grid arrows | Move the highlight |
| Speaker grid `Enter` | Pick the highlighted name |
| Speaker grid `Esc` | Close the grid |
| Seek-bar arrows, Home, End, Page Up, Page Down | Scrub |

## Playback options and troubleshooting

Decoding defaults to software (`--avcodec-hw=none`). VA-API and VDPAU on AMD (`radeonsi`) drop H.264 frames after a seek, and playback then stutters forward.

| Setting | Flag | Values |
| --- | --- | --- |
| `HKT_REVIEW_HW_DECODE` | — | Unset, `0`, or `none` keeps software decoding. `any`, `vaapi`, `vdpau`, `dxva2`, `d3d11va`, `nvdec`, or `videotoolbox` turns hardware decoding on |
| `HKT_REVIEW_AOUT` | `--aout` | Linux default is ALSA (`alsa`). `pulse` selects PulseAudio. `none`, `off`, or `no` passes `--no-audio` (video only). Windows and macOS keep LibVLC's own output unless one is named |
| `HKT_REVIEW_AUDIO_DEVICE` | `--audio-device` | Device name for the selected output (`--alsa-audio-device` when the output is unset on Linux) |
| `HKT_REVIEW_NO_WARMUP` | `--no-warmup` | `1` / `true` / `on` / `yes`, or the flag, skips the muted open hold |
| `HKT_REVIEW_VLC_ARGS` | `--vlc-arg` | Extra LibVLC options, appended after the built-in arguments. Repeat `--vlc-arg` once per option |
| `HKT_TRACE_PLAYER` | `--trace-player` | Starts the player trace. `--trace-player=0` or `HKT_TRACE_PLAYER=0` leaves it off |

Flags win over the matching environment variables. `--aout` and `--audio-device` also accept a following separate token (`--aout alsa`). Quote an environment value that contains spaces.

```bash
HKT_REVIEW_HW_DECODE=any dotnet run --project src/HktReview.App

# Video only, to check whether stutter is the audio path.
HKT_REVIEW_AOUT=none dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4

# ALSA is already the default on Linux. Name a device if the default card is wrong.
HKT_REVIEW_AUDIO_DEVICE=hw:0,0 dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4

dotnet run --project src/HktReview.App -- --trace-player --aout=pulse --audio-device=alsa_output.pci-0000_00_1f.3.analog-stereo path/to/show path/to/video.mp4

HKT_REVIEW_VLC_ARGS="--input-fast-seek --file-caching=3000 --audio-desync=0" dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4
dotnet run --project src/HktReview.App -- --trace-player --vlc-arg=--input-fast-seek --vlc-arg=--file-caching=3000 path/to/show path/to/video.mp4

HKT_REVIEW_NO_WARMUP=1 dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4
```

If the picture stutters, hangs, or drifts from the cue list, turn on the player trace and send `<show>/review/player_trace.log` (plus `player_trace.1.log` if the log rotated). Either of these starts LibVLC at debug verbosity and mirrors the same lines to the terminal:

```bash
dotnet run --project src/HktReview.App -- --trace-player
HKT_TRACE_PLAYER=1 dotnet run --project src/HktReview.App
```

The **Trace player** checkbox writes the same file for the rest of the session (seeks, rate, play/pause, follow jumps, and LibVLC player events). Native LibVLC debug lines are included only when the process was started with the flag or the environment variable, because that verbosity is a launch option. The file rotates at 2 MB and keeps two older files (`player_trace.1.log`, `player_trace.2.log`). The first trace line is `vlc-args` plus the exact LibVLC arguments. Each `way too late` or `flushing buffers` warning adds an `audio late #N` line, and closing the window adds `audio late summary count=N`.

## Session files

Last video path, last speed, and Follow playback live outside the pack, under the platform app-data directory for `hkt-review`:

- Linux: `$XDG_DATA_HOME/hkt-review`, or `~/.local/share/hkt-review`
- macOS: `~/Library/Application Support/hkt-review`
- Windows: `%LOCALAPPDATA%\hkt-review`

`layout.json` sits next to `sessions.json` in that directory.

## Repository layout and further docs

```
src/HktReview.Domain     cues, fold, edit records
src/HktReview.IO         readers and append-only logs
src/HktReview.App        Avalonia + LibVLC window
samples/one-show         tiny pack, no video and no decision logs
docs/review-export.md    Save & export review columns and counts
docs/dotnet11-notes.md   SDK, TFM, and language notes
SPEC.md                  file contract and UI behavior
```

- [SPEC.md](SPEC.md) — pack layout, JSONL ops, speaker decisions, and clock rules
- [docs/review-export.md](docs/review-export.md) — `review_summary.json`, `review_lines.tsv`, and the zip
- [docs/dotnet11-notes.md](docs/dotnet11-notes.md) — .NET 11 / C# 15 choices used by this repo
- [samples/one-show](samples/one-show) — sample `show.json`, ASS, and hint files
- [HKT48Subtitles](https://github.com/Runican/HKT48Subtitles) — Japanese-to-English HKT48 subtitle workflow that consumes this app's review exports

HKT Loremaster glossary hints are out of this version. A later build may show them read-only. It will not write lore.

## License

This project is licensed under the [MIT License](LICENSE). Copyright (c) 2026 Runican.
