# hkt-ass-review-ui

Local review UI for one HKT48 show. Open a feedback pack and a LOD video, play on the same clock as the English ASS, and edit cues. The ASS file stays unchanged. Both exports share one header (`show_id`, ASS path and SHA-256, hints path and SHA-256). Apply `review/review_decisions.jsonl` (collapsed subtitle ops) and join `review/speaker_decisions.jsonl` (one decision per cue). The matching `.history.jsonl` files are the raw logs. Both live in `review/`. **Save & export review** writes `review/review_summary.json`, `review/review_lines.tsv`, the overlaps TSV when that review is loaded, and a numbered zip of those files plus the raw logs. A line is `reviewed` when the cue list shows the speaker check. Column meanings are in [docs/review-export.md](docs/review-export.md).

The contract is [SPEC.md](SPEC.md).

## Run

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) (11.0.100 or a later 11.0 release). Windows and macOS builds pull the matching LibVLC native package when you build on that OS. On Linux, install the shared library and the video-output plugins:

```bash
sudo apt install libvlc-dev vlc-plugin-base vlc-plugin-video-output
```

`libvlc-dev` supplies `libvlc.so`, which LibVLCSharp loads. `vlc-plugin-video-output` draws the picture.

Decoding defaults to software (`--avcodec-hw=none`). VA-API and VDPAU on AMD (`radeonsi`) drop H.264 frames after a seek, and playback then stutters forward. Set `HKT_REVIEW_HW_DECODE` to turn hardware decoding back on: `any`, `vaapi`, `vdpau`, `dxva2`, `d3d11va`, `nvdec`, or `videotoolbox`. Unset, `0`, or `none` keeps software decoding.

```bash
HKT_REVIEW_HW_DECODE=any dotnet run --project src/HktReview.App
```

If the picture stutters, hangs, or drifts from the cue list, turn on the player trace and send `<show>/review/player_trace.log` (plus `player_trace.1.log` if the log rotated). Either of these starts LibVLC at debug verbosity and mirrors the same lines to the terminal:

```bash
dotnet run --project src/HktReview.App -- --trace-player
HKT_TRACE_PLAYER=1 dotnet run --project src/HktReview.App
```

`--trace-player=0` or `HKT_TRACE_PLAYER=0` leaves it off. The **Trace player** checkbox writes the same file for the rest of the session (seeks, rate, play/pause, follow jumps, and LibVLC player events). Native LibVLC debug lines are included only when the process was started with the flag or the environment variable, because that verbosity is a launch option. Software decoding stays on. The file rotates at 2 MB and keeps two older files. The first trace line is `vlc-args` plus the exact LibVLC arguments. Each `way too late` or `flushing buffers` warning adds an `audio late #N` line, and closing the window adds `audio late summary count=N`.

Unpausing after a paused seek does not seek again when that seek already landed. The playhead stays on the target and LibVLC is only told to play.

After the file plays to the end, a click or Play stops and opens the same file again, then seeks once the player can seek. A click stays paused on that line. Play starts there. This restart is not muted. The trace lines are `player ended` and `player restart-after-end target_ms=…`.

The first open of a file plays the picture with audio muted. Sound starts after the first picture and a full buffer, plus a 400 ms settle, so the opening audio flush is not what you hear. The player is not paused for that hold: resuming a just-opened MP4 makes libmp4 seek and preroll for about a second. A later seek is left alone. Pressing Play during the hold unmutes immediately. The trace lines are `warmup start` and `warmup end reason=ready` (or `play`, `pause`, or `timeout`). `HKT_REVIEW_NO_WARMUP=1` or `--no-warmup` skips the hold.

```bash
HKT_REVIEW_NO_WARMUP=1 dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4
dotnet run --project src/HktReview.App -- --trace-player --no-warmup path/to/show path/to/video.mp4
```

Audio output can be switched without rebuilding. On Linux the default is ALSA (`--aout=alsa`), which avoids the Pulse / Easy Effects path. `pulse` switches back. `none` (also `off` or `no`) passes `--no-audio`, which is a video-only run for checking whether the stutter is the audio path. A device name is sent to the selected output (`--alsa-audio-device` when the output is unset on Linux). The trace line at start is `aout alsa` (or `pulse` or `none`). Extra LibVLC options are appended as-is, after the built-in arguments, so `--avcodec-hw=none` stays unless one of those extras replaces it.

```bash
# Video only. The trace should have no Pulse "way too late" / "flushing buffers" lines.
HKT_REVIEW_AOUT=none dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4

# ALSA is already the default. Name a device if the default card is wrong.
HKT_REVIEW_AUDIO_DEVICE=hw:0,0 dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4

# The same switches as flags. Flags win over the environment variables.
dotnet run --project src/HktReview.App -- --trace-player --aout=pulse --audio-device=alsa_output.pci-0000_00_1f.3.analog-stereo path/to/show path/to/video.mp4

# Optional LibVLC tunables: fast seek, a larger file cache, audio delay.
HKT_REVIEW_VLC_ARGS="--input-fast-seek --file-caching=3000 --audio-desync=0" dotnet run --project src/HktReview.App -- --trace-player path/to/show path/to/video.mp4
dotnet run --project src/HktReview.App -- --trace-player --vlc-arg=--input-fast-seek --vlc-arg=--file-caching=3000 path/to/show path/to/video.mp4
```

`--aout` and `--audio-device` also accept a following separate token (`--aout alsa`). Repeat `--vlc-arg` once per option. Quote an environment value that contains spaces.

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

- **Open pack** chooses the show folder (`show.json`, the ASS, optional `speaker_hints.tsv` and `.json` in that folder, or under `diarization/` if the folder itself has none). An optional `possible_overlaps.tsv` in that same place opens an **Overlap review** checkbox. The panel stays closed until the box is checked, and it is absent when the file is not there. **Save & export review** writes `review/overlaps_review.tsv` (reviewed items only) when that file was loaded, and leaves it unwritten when it was not.
- **Open video** chooses the local LOD file. The transport clock is that file. There is no separate offset.
- The video and the cue list start at half the space between the transport and the editor. Drag the divider between them. Each side keeps a minimum height. The ratio is remembered in `layout.json` next to the session file.
- **Deleted lines**, on the cue-list bar, shows only lines that were deleted. Select one to seek to it, then add, edit, or remove its line note or speaker note. Those notes are kept and show up on the export's delete row. **Delete** changes to **Undelete** and puts that line back, notes included. The other filters keep hiding deleted lines. Right-click **Delete** still undoes the latest delete. **Delete permanently** is shown only in that view, after the other edit buttons, and is enabled when a deleted line is selected. It drops the line from the review export. An insert is removed as if it was never added. An original ASS cue stays deleted in the subtitle file, with no review row, notes, or speaker decision. Right-click **Delete permanently** brings back the last line removed that way, still deleted, notes included. Repeated right-clicks walk back through those lines.
- The cue list shows Start, End, Name, raw Text, hint, and confidence on every row, kept in start order. The far-right **mpv** button opens that row's slice in `mpv`, which must be on `PATH`. The window uses `--no-config`, volume 130%, and speed 0.5×, and it loops from the line's displayed start to its displayed end until that mpv window is closed. A successful launch pauses the in-app player. A player that is already paused stays paused. A retime, split, merge, or insert uses the times now on the row. A deleted line in **Deleted lines** uses that line's times. The button uses the row it sits on, even when another row is selected. If no video is loaded, the file is missing, the line has no length, or `mpv` cannot start, the status line says so, nothing is opened, and playback is left as it was. A retime that passes a neighbor moves that row and leaves the selection and scroll where they were. Click a row to seek, including the row that is already selected. Click a speech cue's Name cell to open the speaker grid. Right-click a Start or End cell to put that time back to the original. Right-click that name to confirm the name already shown when the cue has no speaker decision yet. A Member or blank name still confirms the hint. Click a hint name to accept it as that row's speaker. **Follow playback** scrolls the list to the cue under the playhead while the video plays; unchecking it stops that, and the choice is remembered for the show.
- Speed steps are 0.5×, 0.75×, 1×, 1.25×, 1.5×, and 2×.
- **Set text**, **Set in**, **Set out**, nudge the whole cue ±0.10 s / ±0.01 s, and nudge only the start (`Q`/`W`) or only the end (`E`/`R`) by the same steps (Shift is 0.01 s), **Merge next**, **Delete**, **Insert**, **Insert note**, and **Add line note** write `<show>/review/review_decisions.jsonl`. Right-click **Merge next** or **Delete** to undo the latest action of that kind only. Holding `Q`/`W`/`E`/`R`, or holding a ± timestamp button, writes one `retime` on release. A short click is one step. A boundary nudge that would collapse the cue is refused. Merge keeps the survivor text and records the other line as `absorbed_text` with `absorbed_action` `drop`. **Add line note** records a Subtitleist comment in `review/review_decisions.jsonl` only and does not change the cue text. Each saved line note has **Edit** and **Delete**. Edit changes the text (`delete_note` in the history, then a new `note`). Delete removes it from `review/review_decisions.jsonl`. `Ctrl+Delete` deletes the note being edited, or the last line note. The history file keeps the `delete_note` line. **Save speaker note** records a Diarizer comment on the speaker decision only, after a speaker has been saved. A deleted line can take that note even when no speaker was saved yet. **Edit** loads it back into the box. **Delete**, or clearing the box and saving, removes `note` from `review/speaker_decisions.jsonl` and appends `{"record":"delete_note",...}` to the speaker history. `Ctrl+Shift+Delete` does that delete. Removing either note leaves the other note and the `M` flag as they were. The row shows the two notes with separate labels.
- **Split at playhead** on a speech cue writes `parts[]` with a speaker on each part into `review/speaker_decisions.jsonl`, and the matching subtitle split (same times and `cue_id`s). Part 2 defaults to part 1 until the part-2 picker is set. A Style `Note` cue splits in the subtitle patch only.
- **Confirm hint** (`C`), **Fix speaker**, **Unsure**, **Text mismatch** (`M`), and **Split speakers** write `review/speaker_decisions.jsonl`. That file and the subtitle file share one header (`show_id`, ASS filename, ASS SHA-256, hints file, hints SHA-256), then the latest decision for each cue. Earlier edits stay in `review/speaker_decisions.history.jsonl`. Every subtitle op also stays in `review/review_decisions.history.jsonl`; the canonical subtitle file keeps the last retime, text, and speaker per cue, and omits a deleted line note. Confirm agrees with the hint (`action` is `confirm`, `hint_was` is the hint string) and is how hint accuracy is measured. Confirm, fix, and split also write the matching subtitle op. `solo clean` (`S`) is only on the speaker log and is written on every decision, including `false`. It starts unchecked. The reviewer opts in with `S` or the checkbox. `All`, `Multiple`, and `Crowd` are never enrollment seeds. `S` rewrites the saved bool when the cue already has a decision. The row mark shows `S` for a saved seed and `≠` for a text mismatch. `M` sets that boolean and writes the comment only as a subtitle `note` (the line-note box, or `text mismatch`). The speaker decision does not store that comment. Deleting that line note leaves `≠` on and does not change the speaker note. Deleting the speaker note leaves `≠` and the line note on.
- The picker opens as a grid: `show.json` members, then any cue name that is not in the cast, then All, Multiple, Crowd, and Unknown, plus a Guest box. Picking a grid name writes the decision immediately (`confirm` when it is the current hint, otherwise `fix`). `C` still confirms the hint. The Guest box still waits for **Fix speaker**. A unique nickname is the button label; the stored value is the full `members[].name`. Search filters that order. Arrow keys move, Enter picks, and Esc closes. Kokoha Eguchi and Kokoha Fujino stay separate, as do Yuka Akiyoshi and Yuka Eura. The Guest box stores the bare name and `guest: true`. A name that is not in the cast warns, and the export sets `off_cast`. An untouched `Member` line is amber until a speaker decision exists. A hash in the header that does not match the opened ASS refuses that file.
- **High** and **Medium** show every cue whose hint confidence is `high` or `medium`. **Unsure hints** shows only `unsure`. **Spot-check** shows the same seeded sample of 15 `high` lines for a show. Confidence is read from the hints file without regard to case. Switching filters keeps the selected row when it is still listed. In those queues, confirm, fix, and unsure move to the next line, and previous/next stay inside the list.
- Speaker lines write `speaker` (canonical full name, or a bare guest name), `guest`, `off_cast`, optional `speaker_display`, `cue_id`, `cue_end`, `hint_was`, `confidence_was`, `solo_clean`, and `text_mismatch`. Optional `note` is the speaker note for Diarizer. A line note is a separate subtitle `note` op. Older files that repeated one comment in both places still read. Older lines that say `name` or `Guest:Name` still read. `review/review_decisions.jsonl` is the subtitle apply file, not a second speaker export. `review/review_decisions.history.jsonl` is not the apply file.

The ASS path is marked read-only. Nothing in the app opens it for writing.

## Layout

```
src/HktReview.Domain     cues, fold, edit records
src/HktReview.IO         readers and append-only logs
src/HktReview.App        Avalonia + LibVLC window
samples/one-show         tiny pack, no video and no decision logs
```

HKT Loremaster is out of this version. A later build may show read-only glossary hints. It will not write lore.
