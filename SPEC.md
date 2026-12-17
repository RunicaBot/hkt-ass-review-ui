# HKT ASS Review UI

Local C# app for **one HKT48 show**. The reviewer loads a LOD video and an English ASS, plays with speed control, seeks from a cue list that shows speaker Name, and records edits. Hints from the diarizer are optional.

The app writes sibling patch files. The ASS file stays byte-for-byte unchanged. Subtitleist merges the subtitle patch onto a working copy, then runs `check_cues` and restitch. Those steps belong to Subtitleist, not this UI.

## Plan

1. **Planning** — this spec, the README, the project split, and `samples/one-show`.
2. **v1, now in the app** — read `show.json`, ASS, and hints; fold the patch in memory; append both logs; Avalonia + LibVLC transport; cue list with Name, click-to-seek, and speed; retime, merge, split, delete, set text, set speaker, and insert; hint colors and the speaker picker, with the Kokoha and Yuka pairs kept distinct.
3. **Later** — read-only HKT Loremaster glossary hints. Optional local web host over the same Domain and IO projects.

## v1

- One show at a time. The show directory is an unpacked feedback pack from the bots.
- Video comes from local storage. The pack does not need to contain the LOD file.
- Playback speed steps: 0.5×, 0.75×, 1×, 1.25×, 1.5×, 2×.
- Cue list click seeks to that cue's displayed start.
- Every cue row shows Name. Players hide Name; this list does not.
- Edits: retime, merge, split, delete, set text, set speaker, insert, and a non-editing note.
- Optional diarizer hints, joined on Start.
- Speaker picker: `show.json` members, then names on the ASS that are not in that cast, then All, Multiple, Crowd, Unknown. A Guest box stores the name and a `guest` flag separately.
- Kokoha pair and Yuka pair stay distinct.
- Subtitle decisions: `<show>/review/review_decisions.jsonl` is the file to apply (header, then collapsed ops). `<show>/review/review_decisions.history.jsonl` is the raw audit log. A file still sitting next to the ASS is moved into `review/` the first time it is read.
- Speaker decisions: `<show>/review/speaker_decisions.jsonl` is the file to join (same header, then one decision per cue). `<show>/review/speaker_decisions.history.jsonl` is the raw speaker log.

## Out of v1

- Rewriting the ASS, or any export that replaces it.
- A silent audio/video offset. The video clock and the ASS clock are the same LOD timeline.
- Subtitleist `check_cues` and restitch.
- HKT Loremaster, including any write into lore or glossary files.
- Multi-show library, waveform, keyboard-only editing, and burned-in subtitles on the video surface.
- Downloading feedback packs. The reviewer points at a folder they already have.

## Stack

| Piece | Choice |
| --- | --- |
| Language | C# |
| SDK / TFM | .NET 11 (`net11.0`), C# 15 |
| UI | Avalonia 12.2 |
| Video | LibVLCSharp.Avalonia 3.10.x |
| JSON | `System.Text.Json`, snake_case property names, string enums |
| Solution | `HktReview.Domain`, `HktReview.IO`, `HktReview.App` |

Avalonia plus LibVLC is the v1 host because one desktop process can open a local video, seek on the file's own clock, and append patch files next to the pack. WPF and WinUI stay out of v1 because they are Windows-only. A browser player would still need a local host to write the patches; that host can be added later on top of Domain and IO without a second copy of the file contracts.

LibVLC on Linux uses the system `libvlc`. Windows and macOS builds reference the VideoLAN native NuGet packages. Decoding defaults to software (`--avcodec-hw=none`) because VA-API and VDPAU drop frames after a seek. `HKT_REVIEW_HW_DECODE` re-enables it. On Linux, audio output defaults to ALSA (`--aout=alsa`). `HKT_REVIEW_AOUT` (`--aout`) still selects `alsa`, `pulse`, or `none` (`--no-audio`). The trace records `aout alsa` (or the chosen module) before `vlc-args`. `HKT_REVIEW_AUDIO_DEVICE` (`--audio-device`) names the device for that output. `HKT_REVIEW_VLC_ARGS` and repeated `--vlc-arg` append extra LibVLC arguments. `HKT_REVIEW_NO_WARMUP=1` or `--no-warmup` skips the muted open hold. Name is drawn in the cue list, not over the video, so the Avalonia airspace limit on overlays does not affect v1. The video and the cue list share the space under the transport, half and half, and the divider between them can be dragged. Each side keeps a minimum height. The ratio is saved in the user data directory (`layout.json`, next to `sessions.json`) and restored on the next launch.

`HktReview.App` is the Avalonia window. Domain and IO do not reference Avalonia or LibVLC.

## Show directory

The feedback pack is the show workdir. Video is bound from local storage and is not copied into the pack.

```
<show>/
  show.json
  <ass path from show.json>          # read-only
  speaker_hints.tsv                  # optional, same folder as the ASS
  speaker_hints.json                 # optional twin, preferred when it parses
  diarization/
    speaker_hints.tsv                # fallback when the opened folder has no hints
    speaker_hints.json
  review/
    review_decisions.jsonl           # canonical subtitle patch; header + collapsed ops
    review_decisions.history.jsonl   # raw subtitle log; not the file to apply
    speaker_decisions.jsonl          # canonical speaker export; same header, one final line per cue
    speaker_decisions.history.jsonl  # raw speaker log; not the Diarizer join file
    review_summary.json              # written by Save & export review; see docs/review-export.md
    review_lines.tsv                 # one row per final line, plus a delete row; same doc
    <show>_review<N>_<YYYYMMDD>.zip  # that save, plus the raw logs; N is never reused
```

`samples/one-show` is a pack with no video and no decision logs.

`show.json`:

| Field | Required | Meaning |
| --- | --- | --- |
| `title` | yes | Window title |
| `ass` | yes | ASS path relative to the show directory |
| `members` | yes | `{ "name", "ja", "nickname?" }`. `name` is the canonical English full name written into ASS Name and into `speaker`. `nickname` is the short label shown in the picker |
| `id` | no | Stable id for the session store, the spot-check sample, and the export header (`show_id`) |
| `video` | no | Default video path, relative or absolute, used when that file exists |

Unknown JSON properties are ignored. A missing `show.json` still opens the video and the ASS if the reviewer picks both files, and the picker falls back to Crowd, All, Unknown, Guest, plus Name values already on cues. The status line says the member list is incomplete.

Session memory (last video path, last speed) lives outside the pack, under the platform app-data directory for `hkt-review`. It is not a bot contract.

## UI surfaces

```
[ Show title | video path | ASS path (read-only) | hints: loaded / absent ]
[ Video                                                     ] [ Speaker detail ]
[ Play  Pause  Seek  Speed-  Speed+  Previous cue  Next cue ]
[ Cue list: start | end | Name | raw Text | hint | confidence ]
[ Editor: text, in/out, retime, split, merge, delete, insert ]
```

**Show and video.** Pick the pack directory and a local video file (anything LibVLC opens, typically mp4 or mkv). If `show.json` `video` exists, it is the initial bind. Replacing the video does not write the pack.

**Transport.** Play, pause, seek bar, and the speed steps above. Previous / next cue move the playhead to the neighboring displayed start. The time readout is media time on the LOD file.

**Cue list.** One row per displayed cue, including top notes. Columns are start, end, Name, raw Text, hint name, confidence. Name is always present, including Crowd, All, Member, Note, and Unknown. A guest is the bare name plus ` (guest)` in the list. An empty Name renders as an empty cell with a warning chip. Click seeks to the displayed start, including a second click on the row that is already selected. Clicking the Name cell of a speech cue also opens the speaker grid. Right-clicking a Start or End cell puts that one time back to the ASS value and writes a `retime`. The other time stays. A cell that already matches says `Start time not modified.` or `End time not modified.` When both times match the ASS again, the cue is not marked retimed. Right-clicking that name confirms the name already shown when it is a real speaker name and the cue has no decision yet. That name is kept even when it differs from the hint. Member or a blank name still confirms the hint. A cue that already has a decision is left unchanged. Clicking the hint name accepts that hint as the row's speaker and writes the decision immediately: `confirm` when the hint resolves to a cast name. The list stays ordered by displayed start, then original order. A retime or nudge that moves a start past a neighbor reorders that row in place; the selected row and the scroll offset stay put. The active row is the cue whose displayed interval contains the playhead. On overlap, the earlier displayed start wins, then list order. **Follow playback** is on by default and, while the video is playing, scrolls that active row into view. Turning it off leaves the scroll and the selection where the reviewer put them; the playhead marker on the row still moves. The choice is stored with the show in the session file.

**Cue editor.** Raw Text is the ASS Text field, override tags included. The list shows that same raw string so tags stay visible. Actions: set in to playhead, set out to playhead, nudge the whole cue ±0.10 s and ±0.01 s (one centisecond), nudge only the start or only the end by those same steps, split at playhead, merge with the next displayed cue, delete, insert at playhead, set speaker, add a line note, and save a speaker note. Start −/+0.10 is `Q`/`W`. End −/+0.10 is `E`/`R`. Shift uses the 0.01 s step. A nudge that would put the start at or after the end, or before zero, is refused and does not move the preview. Holding `Q`/`W`/`E`/`R`, or holding a ± timestamp button, previews the step and writes one `retime` on release. A short click on a button is one step. The buttons use the same preview as the keys. Insert of a top note uses Style `Note`, Name `Note`, and a Text that contains `{\an8}`. **Add line note** writes a non-editing subtitle `note` (`check audio: …` is the watermark) and does not change Text, times, Name, or the speaker file. **Edit** and **Delete** on each line note update or remove that comment. `Ctrl+Delete` removes the note being edited, or the last line note. **Save speaker note** writes `note` on the speaker decision only. **Delete** on that note, or clearing the box and saving, removes it. `Ctrl+Shift+Delete` removes the speaker note. The Notes column labels them `Line → Subtitleist` and `Speaker → Diarizer`.

**Speaker picker.** Shown for speech cues. Hidden for Style `Note`. Entries are every `members[].name` in file order, then any cue Name that is not in that cast, then `All`, `Multiple`, `Crowd`, `Unknown`, and a Guest box. The opened menu is a grid of those entries, in that order, wide enough to show several columns at the current window size. A unique `nickname` is the button text; the value stored is still `members[].name`. A search box filters without reordering and also matches that nickname. Arrow keys move through the grid, Enter picks, and Esc closes. Picking a name writes the speaker decision immediately. The action is `confirm` when that name is the current hint, and `fix` otherwise. `C` still confirms the hint. Picking the name that is already shown writes again. The part-2 picker does not write until **Split speakers**. The Guest box is the escape hatch: the export stores the bare name and `"guest": true`. A typed `Guest:` prefix is stripped and still means guest. Choosing a name that is not in the cast warns on the status line and in the detail, and the export sets `"off_cast": true`. `Member` and `Note` are legal Name values already stored on cues; they are not extra picker rows.

`All`, `Multiple`, and `Crowd` are stored like any other speaker (ASS Name and the speaker log). They are never enrollment seeds: `solo_clean` is false even if the checkbox was on. `Unknown`, `Member`, and `Note` are not seeds either. `solo_clean` starts unchecked on every cue, including a single named speaker. The reviewer opts in with the checkbox or `S`. A saved decision restores the stored bool. Changing the speaker does not turn the checkbox on; a name that cannot be a seed turns it off. The export always writes `solo_clean` true or false.

An untouched `Member` line (Name is `Member` and that cue has no speaker decision) is drawn in amber with a dot. A cue with any speaker decision shows a check, including a `Member` line the reviewer marked `unsure`. A saved `solo_clean` adds `S` on that mark. A saved `text_mismatch` adds `≠`. `C` confirms the current hint. `S` toggles `solo_clean` when the subject is allowed to be a seed, and writes that bool immediately when the cue already has a speaker decision. `M` toggles `text_mismatch`. Neither key fires while a text box or the speaker grid has focus.

**Queues.** `All cues` shows the folded list. `High` shows every cue whose joined hint confidence is `high`. `Medium` shows every cue whose joined hint confidence is `medium`. `Unsure hints` shows only cues whose joined hint confidence is `unsure`. `Spot-check` shows a sample of 15 `high` hints, or every high hint when the show has fewer than 15. The sample is a Fisher-Yates draw seeded by `show.json` `id` (or the show directory) plus `|high|15`, then put back in cue order, so the same show always yields the same lines. Confidence is the hints TSV `confidence` column (the seventh column of the ten-column file) and matches `high`, `medium`, and `unsure` without regard to case. Switching filters keeps the selected row when it is still visible, and keeps the list scroll. In a filtered queue, confirm, fix, and unsure move the selection to the next visible cue. A hint click does that in every queue, including All cues. Follow playback and previous/next stay inside that queue.

**Hint detail.** Hint name, confidence chip, `runner_up`, `ja_text`, `top_cos`, `margin`, `segment`, and `current_tag`. Clicking the hint name accepts that hint and then selects the next visible cue, whether or not a confidence filter is on. That next cue is the following row in the list on screen, the same step a filtered queue already takes after confirm, fix, or unsure. It does not skip lines that already have a decision, and it does not search the full show for an unreviewed cue. Clicking the rest of the row, or its start, still seeks to that line. A cue with no hint, or a Style `Note` row, does not write a decision. `solo_clean` is a checkbox on confirm, fix, and each split part: this cue is a clean solo the diarizer may use as an enrollment seed. It starts unchecked and is stored only on the speaker log. `text_mismatch` means the speaker is right and the translated text is not what was said. It is not an ASS field.

**Status.** Last append path and any write error. The ASS path keeps a read-only badge.

**Save & export review.** The cue-list bar has one button, **Save & export review**. It flushes a held retime, writes `review/review_summary.json` and `review/review_lines.tsv`, and, when `possible_overlaps.tsv` was loaded, also writes `review/overlaps_review.tsv`. It then zips those files with `review_decisions.jsonl`, `review_decisions.history.jsonl`, `speaker_decisions.jsonl`, and `overlaps_review.jsonl` when that file exists. The zip is `<show-id>_review<N>_<YYYYMMDD>.zip` in `review/`. `<show-id>` is `show.json` `id`, or the folder name when `id` is absent, and that same string is `show_id` in the summary. N starts at 1 and skips any earlier review number already in that folder, whatever the date. The status line shows the zip path. `reviewed` is 1 when the cue list shows the speaker check: a speaker decision for that line, either half of a split, or an insert that has a speaker. Notes are counted as `non_speech_lines` and are left out of the speech coverage figures. Summary counts are taken from the TSV rows; `split_events`, `merge_events`, `insert_events`, and `delete_events` are the ops. Formats are in [docs/review-export.md](docs/review-export.md).

Confidence chips: `high` green, `medium` amber, `unsure` red. A cue with no joined hint has no chip.

## ASS read

UTF-8, with or without BOM. The reader uses Dialogue lines only. Script Info and Styles stay in the file and are not rewritten.

Dialogue fields, in order:

`Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text`

Text is the remainder of the line after the ninth comma, so commas inside Text are part of Text.

Times use `H:MM:SS.cc` (centiseconds). Examples: `0:00:01.00`, `1:02:03.40`.

| Style | Kind | On screen |
| --- | --- | --- |
| `Default` | Speech | Bottom dialogue |
| `Note` | Note | Top note. Text includes `{\an8}` and that tag is preserved |

Any other Style is kept as-is, shown with its Style name, and edited with the speech controls.

Name is an English full name from `show.json`, or one of `Crowd`, `All`, `Member`, `Note`.

**Cue identity** is the original Start string, copied verbatim from the ASS line. Edits do not change the identity. Displayed times can change.

**Canonical times** are used for new timestamps and for joining hints: hours with no leading zero except `0` itself, two-digit minutes, seconds, and centiseconds, dot before centiseconds (`0:01:02.30`). Two strings are the same instant when their canonical forms match. The identity field still stores the verbatim original Start.

The in-memory fold applies the canonical subtitle file in file order for display. The fold is not written back to the ASS.

## One export header

Both canonical files start with the same metadata record. It has no `op` and no `action`. `at` stays on each op and decision (ISO-8601 UTC) and is not in the header.

```json
{"record":"header","show_id":"250423","ass_file":"250423.en.ass","ass_sha256":"<hex>","hints_file":"diarization/speaker_hints.json","hints_sha256":"<hex>"}
```

| Field | Meaning |
| --- | --- |
| `show_id` | `show.json` `id`, or null |
| `ass_file` | `show.json` `ass` (the relative path the decisions were made against), or null |
| `ass_sha256` | SHA-256 of that ASS file's bytes, lowercase hex, or null |
| `hints_file` | Pack-relative hints file actually loaded (JSON when it parses, otherwise the TSV), or null |
| `hints_sha256` | SHA-256 of that hints file, lowercase hex, or null |

All five values are always written. Null means the pack had no `show.json` id, no ASS path, or no hints file. A file with no header is a first-version log: the reader still applies it. When `ass_sha256` is present and does not match the opened ASS, the app does not apply that file and does not append to it. The status line names the file, the ASS path in the header, and both hashes. One side can be refused while the other still applies.

## Subtitle patch

`<show>/review/review_decisions.jsonl` is the only subtitle file to apply. It lives in `review/` with the speaker decisions, not as a rewrite of the ASS. A `review_decisions.jsonl` still next to the ASS is moved into `review/` on the first read, unless `review/` already has the file. The writer rewrites it as:

1. The header above, then
2. Collapsed ops, in the order they first survived.

`<show>/review/review_decisions.history.jsonl` is the raw audit log. A held `Q`/`W`/`E`/`R` is one history line, written on release. Button clicks append one line each. The history file is not the apply file. The first time the writer sees a header-less `review_decisions.jsonl`, it copies those lines into the history file and then rewrites the canonical file.

Collapse keeps the last `retime`, the last `set_text`, and the last `set_speaker` for a cue. The cue key is `cue_id` when present. A line that has only `start` uses that start's `cue_id` when the log associates the start with exactly one `cue_id`, so an older line and a new line for the same cue collapse together. Otherwise the key is `start`. `note`, `merge`, `split`, `insert`, `delete`, and `purge` are kept in the collapsed log the app reloads. A `delete` does not drop earlier notes. A `delete_note` removes one kept `note` for that cue (`note_index` is the note's place in the current list, and `comment` is the text) and is left out of the canonical file. The history line stays. Editing a line note appends `delete_note` for the old text and a new `note`. The canonical file then applies active purges: a purged insert is omitted entirely, and a purged original cue keeps its `delete` only. `purge` and `undo_purge` themselves are history only.

UTF-8 JSONL, no BOM, one object per line, `\n` terminated. A file whose first non-whitespace byte is `[` is a JSON array of the same objects; the reader accepts that form. The writer does not emit the array form.

Each object is a `PatchOp`. `at` is optional ISO-8601 UTC. File order is the apply order. `start` is the original ASS Start. `cue_id` is the 0-based Dialogue index (`"0"`, `"1"`, …). An insert uses `insert:<start>`. Split part 0 keeps the parent `cue_id`; the next part is `parent.1`. Apply prefers `cue_id`. If it is missing and more than one cue shares `start`, the op is not applied and the status line says `cue_id is required`. An unknown `cue_id` is reported and is not matched to a different cue with the same start.

| `op` | Required fields | Effect |
| --- | --- | --- |
| `retime` | `start`, `cue_id`, `old_start`, `new_start`, `new_end`, plus preservation fields | Change displayed start and end |
| `merge` | `start`, `cue_id`, `with_start`, `new_start`, `new_end`, `text`, `absorbed_text`, `absorbed_action`, plus preservation fields | Keep the survivor. `text` is the survivor text only. `absorbed_text` is not written into the cue. `absorbed_action` is `drop` |
| `split` | `start`, `cue_id`, `parts` | Replace the cue with parts. Part 0 keeps identity `start`. Later parts are new cues identified by their own `start` |
| `delete` | `start`, `cue_id` | Remove the cue from the live list. It stays available for notes. Include `old_start` when the cue was already retimed |
| `undelete` | `start`, `cue_id` | Restore that deleted cue. A later delete of a different cue stays deleted. `undo_delete` still cancels only the latest delete |
| `purge` | `start`, `cue_id` | Drop that deleted cue from the review. History keeps the op. The canonical file omits a purged insert, and keeps a bare `delete` for an original cue |
| `undo_purge` | `start`, `cue_id` | History only. Cancels the latest `purge`. The cue comes back deleted, with its notes |
| `set_text` | `start`, `cue_id`, `text`, plus preservation fields | Replace Text. Include `old_start` when already retimed |
| `set_speaker` | `start`, `cue_id`, `name`, plus preservation fields | Replace Name. `name` is the bare name. `guest` and `off_cast` are separate booleans when the op sets them |
| `insert` | `start`, `cue_id`, `new_end`, `layer`, `style`, `name`, `margin_l`, `margin_r`, `margin_v`, `effect`, `text` | Add a cue. `cue_id` is `insert:<start>`. No `old_start` |
| `note` | `start`, `cue_id`, `comment` | Append the comment for the reviewer. Text, times, and Name stay |
| `delete_note` | `start`, `cue_id`, `comment`, `note_index` | History only. Removes that line note from the collapsed file. `note_index` 0 is the first note on the cue |

`old_start` is the original Start, the same value as `start`. It is present on `retime`, and on every later editing op for a cue whose displayed timing already differs from the original Start.

Preservation fields are `layer`, `style`, `margin_l`, `margin_r`, `margin_v`, and `effect`, copied from the source Dialogue line. Override tags inside Text travel with `text`. The editor saves the raw Text string and does not strip `{\…}` tags. v1 does not offer a control that changes layer, margins, or effect; the fields are copied so a merge step can keep them.

`parts[]` objects use `start`, `end`, `cue_id`, `name`, `guest`, and `text`. Omitted style, layer, margins, and effect on a part mean "copy from the parent cue".

An `insert` whose `start` matches an existing identity is refused and is not appended.

A subtitle `note` is the line note for Subtitleist (`check audio: …`). It is written only to `review/review_decisions.jsonl` and its history. It is not copied onto the speaker decision. A speaker note is a different comment, for Diarizer, stored only as `note` on the speaker decision. `text_mismatch` is the boolean on the speaker decision and does not carry that comment. An older file that stored the same string in both places still loads.

```jsonl
{"record":"header","show_id":"sample-show","ass_file":"sample.en.ass","ass_sha256":"<hex>","hints_file":"diarization/speaker_hints.json","hints_sha256":"<hex>"}
{"op":"retime","start":"0:00:01.00","cue_id":"0","old_start":"0:00:01.00","new_start":"0:00:01.20","new_end":"0:00:03.40","layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"set_text","start":"0:00:01.00","cue_id":"0","old_start":"0:00:01.00","text":"Hello, everyone.","layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"set_speaker","start":"0:00:03.20","cue_id":"1","name":"Kokoha Fujino","guest":false,"off_cast":false,"layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"merge","start":"0:00:01.00","cue_id":"0","old_start":"0:00:01.00","with_start":"0:00:03.20","with_cue_id":"1","new_start":"0:00:01.20","new_end":"0:00:05.00","text":"Hello, everyone.","absorbed_text":"{\\i1}Over here.{\\i0}","absorbed_action":"drop","layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"split","start":"0:00:08.00","cue_id":"3","parts":[{"start":"0:00:08.00","end":"0:00:09.00","cue_id":"3","name":"Yuka Akiyoshi","guest":false,"text":"From the left."},{"start":"0:00:09.00","end":"0:00:10.00","cue_id":"3.1","name":"Yuka Eura","guest":false,"text":"From the right."}]}
{"op":"note","start":"0:00:01.00","cue_id":"0","comment":"check audio: overlap"}
{"op":"delete","start":"0:00:05.00","cue_id":"2"}
{"op":"insert","start":"0:00:12.00","cue_id":"insert:0:00:12.00","new_end":"0:00:14.00","layer":0,"style":"Default","name":"MC","guest":true,"margin_l":0,"margin_r":0,"margin_v":0,"effect":"","text":"Cheer."}
```

Fold rules for the cue list:

1. Start from Dialogue cues in file order. Identity is the verbatim Start. `cue_id` is the dialogue index.
2. `retime` changes displayed start and end. Identity stays.
3. `set_text` and `set_speaker` change Text and Name. A `name` that starts with `Guest:` is stored as the bare name with the guest flag set.
4. `note` appends `comment` for the detail pane. It does not change Text, times, or Name. `delete_note` removes the note at `note_index` when the comment matches, otherwise the last note with that comment.
5. `delete` removes the cue from the live list and keeps it as a deleted line. A later `note` or `delete_note` still applies to it. `undelete` puts that cue back. `purge` removes it from the deleted list as well. `undo_purge` puts that purged cue back on the deleted list. Any other later op for that identity is an error on the status line until the cue is restored.
6. `merge` sets the survivor to `text` (not `text` plus `absorbed_text`) and removes the cue named by `with_cue_id` or `with_start`. One merge line is the whole operation; the writer does not also append `delete`.
7. `split` removes the parent row. Part 0 inherits identity `start` and the parent `cue_id`. Each later part is a new cue.
8. `insert` appends a cue with identity `start`.

Displayed list order is displayed start, then original file order. An op whose cue is gone is a warning on the status line (`No cue with cue_id …` or `No cue with start …`). That is the orphan case. It is separate from an ASS hash mismatch, which refuses the whole file.

Right-click on **Merge next** appends `undo_merge` and cancels the latest merge still in the log. Right-click on **Delete** appends `undo_delete` for the latest delete. **Delete permanently** is shown only while the Deleted lines filter is active. Right-click on it appends `undo_purge` for the latest purge. Each button has its own stack, so undoing a merge never removes a delete, and undoing a purge never removes a delete. A later edit on the surviving cue, including a delete of that cue, stays in effect: undoing the merge brings the absorbed cue back and leaves the survivor deleted until **Delete** is undone. Speaker decisions stay keyed by cue identity, so a restored cue shows the same speaker decision it had. An undo with an empty stack writes nothing and sets the status line to `No merge to undo.`, `No delete to undo.`, or `No purge to undo.`

## Diarizer hints

Optional `possible_overlaps.tsv` sits next to the hints file (the opened folder, otherwise `diarization/`). When that file is absent the overlap review is not shown. When it is present, an **Overlap review** checkbox appears and the panel stays closed until it is checked. Rows that share `cue_start` and `cue_end` are one item. Each distinct detected change stays visible with its `source_mode`. A name already on the cue is not changed by this panel. The subtitle and speaker JSONL files are not written by loading or reviewing overlaps.

The reviewer records a verdict (`real_overlap`, `speaker_change`, or `no_second_voice`), who the line belongs to (a cast full name, `both`, or a typed name), who started the line and was cut off (the same choices, or empty), whether to stack a second subtitle (`yes` or `no`), and an optional note. The line-belongs-to hint is `Who actually said the words in the subtitle`. That state is `review/overlaps_review.jsonl`. An older line without `cut_off_speaker` loads as empty. **Export overlaps** writes `review/overlaps_review.tsv` and includes only items that have a verdict. Columns, in order: `cue_start`, `cue_end`, `change_time`, `second_voice`, `source_modes`, `verdict`, `line_speaker`, `cut_off_speaker`, `stack_sub`, `note`. `source_modes` is comma-joined in file order (`bankonly,sameshow`). When change times or second-voice strings differ, the distinct values are joined with ` | `. Play seeks to `change_time` minus one second. Open line seeks to the cue whose start and end match.

Optional. The opened folder is checked first, for `speaker_hints.json` and `speaker_hints.tsv` next to the ASS. `diarization/` is used only when the opened folder has neither file. When both a JSON twin and a TSV exist in the chosen place, the JSON is used if it parses, and the TSV is the fallback. Missing hints leave the hint column empty and leave the rest of the UI available. A hints file that is present but missing a required column disables hints and reports the column name.

TSV header, tab-separated, in this order:

```
start	end	segment	current_tag	ja_text	hint_name	confidence	top_cos	margin	runner_up
```

Extra columns are ignored. `confidence` is `high`, `medium`, or `unsure`. `segment` is an opaque id; a JSON number is accepted and stored as a string. Empty `top_cos`, `margin`, and `runner_up` are null.

Join key: canonical Start. The first hint wins when two hints share a start, and the status line counts the duplicate. Hints that match no cue increment an unmatched count and do not become cue rows.

`current_tag` and `ja_text` are context for the reviewer. They are not written back. The Name column shows the folded ASS Name. The hint column shows `hint_name` independently.

## Speaker decisions

The only speaker export Diarizer should join is `<show>/review/speaker_decisions.jsonl`. The writer creates `review/` on the first speaker action and rewrites that file as:

1. The same header as the subtitle file, then
2. Exactly one decision per cue, the latest one, in cue order when the cue list is known.

`review/speaker_decisions.history.jsonl` is the append-only raw log of every speaker action, including confirms that a later fix replaced. It is not the join file. The first time the writer sees an old header-less `speaker_decisions.jsonl`, it copies those lines into the history file and then rewrites the canonical file. The reader still accepts a header-less file and a JSON array, and the latest line for a `cue_start` wins. `cue_start` is the cue identity (verbatim original Start). `cue_id` is the same dialogue index as on the subtitle op.

`review/review_decisions.jsonl` is the subtitle patch only. It uses `op`, never `action`. Confirm and fix also write `set_speaker` there so the cue list and Subtitleist can change Name. That mirror is not a second speaker format: it has no `solo_clean`, `hint_was`, `confidence_was`, or `text_mismatch`. Do not join it to hints. Apply the collapsed subtitle file, not the history file.

| `action` | Fields | Meaning |
| --- | --- | --- |
| `confirm` | `cue_start`, `cue_id`, `cue_end`, `speaker`, `guest`, `off_cast`, `solo_clean`, `text_mismatch`, `hint_was`, `confidence_was` | Reviewer agrees with the hint. `speaker` is the hint resolved to a full name. `hint_was` stays the hint string. Hint accuracy is `action == confirm`, not string equality |
| `fix` | `cue_start`, `cue_id`, `cue_end`, `speaker`, `guest`, `off_cast`, `solo_clean`, `text_mismatch`, `hint_was`, `confidence_was` | Choose a different speaker. `speaker` is the bare name. `guest` is true only from the Guest box. `off_cast` is true when the name is not a member and not a guest |
| `unsure` | `cue_start`, `cue_id`, `cue_end`, `solo_clean`, `text_mismatch`, `hint_was`, `confidence_was` | Reviewer does not assign a speaker. No `speaker` or `parts`. `solo_clean` is false |
| `split` | `cue_start`, `cue_id`, `cue_end`, `solo_clean`, `text_mismatch`, `parts`, `hint_was`, `confidence_was` | More than one speaker. The decision's own `solo_clean` is false. Each part has `start`, `end`, `cue_id`, `speaker`, `guest`, `solo_clean` |

`speaker` is the canonical English full name (`members[].name`), or the bare guest name. A unique `nickname`, or a unique given name, resolves to that full name. Kokoha does not: two members share it, so the string is left as written and the picker keeps both full names. `speaker_display` is the nickname when it differs from `speaker`, and is omitted otherwise. Older lines used `name`; the reader accepts `name` as an alias when `speaker` is absent, on the decision and on each part. New lines write `speaker` only. A stored `Guest:` prefix is read as the bare name with `guest` true; new lines do not write that prefix. `guest` and `off_cast` are always present on a decision that has a speaker. `cue_end`, `hint_was`, and `confidence_was` are always present. `hint_was` and `confidence_was` are the hint shown at decision time, JSON null when the cue had no hint. They are copied onto the decision so a later retime does not require joining hints again. `solo_clean` and `text_mismatch` are always present booleans. `note` is the speaker note for Diarizer. It is omitted when there is none. It is not the subtitle line note, and `text_mismatch` does not store that comment. `at` is optional. Other null properties are omitted. `solo_clean` is false for `All`, `Multiple`, and `Crowd`.

`S` on a cue that already has a decision rewrites that cue's line with the new `solo_clean`. It does not invent a confirm. `S` before the first decision stays on the checkbox and is stored by the next confirm, fix, or split. `M` sets `text_mismatch` on the speaker decision and writes one subtitle `note`. The comment is the line-note box, or `text mismatch` when that box is empty. The comment is not stored on the speaker decision. Turning `M` off clears the boolean and does not write another subtitle note, and it does not remove the line note that `M` added. On a cue with no decision yet, `M` writes `confirm` when the current speaker resolves to the hint, otherwise `fix`, with `text_mismatch` true and no speaker `note`, plus that subtitle `note`. **Add line note** writes only the subtitle `note`. **Update line note** writes `delete_note` for the old text, then a new `note`. **Delete** on a line note writes only `delete_note`. That removes the comment from `review/review_decisions.jsonl` and leaves `text_mismatch` and the speaker `note` untouched, including when the deleted comment is the `M` comment. **Save speaker note** rewrites `note` on the cue's existing speaker decision and does not write a subtitle op. It does not create a decision; the reviewer saves a speaker first. Clearing the box and saving, or **Delete** on the speaker note, appends `{"record":"delete_note","cue_start","cue_id","note","at"}` to `review/speaker_decisions.history.jsonl` and rewrites the canonical decision without `note`. The speaker, `text_mismatch`, and the line note stay. A later confirm, fix, split, or unsure keeps a speaker `note` that is still present. It does not copy the line note across, and it does not put a deleted speaker note back. The cue row shows the two comments with different labels. `Ctrl+Delete` removes the line note being edited, or the last line note. `Ctrl+Shift+Delete` removes the speaker note.

Split at playhead on a speech cue writes this `split` decision and the subtitle `split`. Part 1 is the picked speaker, or the cue Name. Part 2 is the part-2 picker, or part 1 when that picker is empty. An existing `text_mismatch` and speaker `note` are kept on that split line. A Style `Note` cue still splits in the subtitle patch only. This is the one split: speaker `parts[]` and subtitle `parts[]` describe the same cut.

```jsonl
{"record":"header","show_id":"sample-show","ass_file":"sample.en.ass","ass_sha256":"<hex>","hints_file":"diarization/speaker_hints.json","hints_sha256":"abc"}
{"action":"confirm","cue_start":"0:00:08.00","cue_id":"3","cue_end":"0:00:10.00","speaker":"Hiiro Yamano","speaker_display":"Hiiro","guest":false,"off_cast":false,"solo_clean":true,"text_mismatch":false,"hint_was":"Hiiro","confidence_was":"high"}
{"action":"fix","cue_start":"0:00:01.00","cue_id":"0","cue_end":"0:00:03.20","speaker":"MC","guest":true,"off_cast":false,"solo_clean":true,"text_mismatch":true,"note":"sounds like two people","hint_was":"Kokoha Fujino","confidence_was":"medium"}
{"action":"unsure","cue_start":"0:00:10.00","cue_id":"4","cue_end":"0:00:12.00","guest":false,"off_cast":false,"solo_clean":false,"text_mismatch":false,"hint_was":"Yuka Eura","confidence_was":"unsure"}
{"action":"split","cue_start":"0:00:03.20","cue_id":"1","cue_end":"0:00:05.00","guest":false,"off_cast":false,"solo_clean":false,"text_mismatch":false,"hint_was":"Kokoha Fujino","confidence_was":"medium","parts":[{"start":"0:00:03.20","end":"0:00:04.10","cue_id":"1","speaker":"Kokoha Eguchi","guest":false,"solo_clean":true},{"start":"0:00:04.10","end":"0:00:05.00","cue_id":"1.1","speaker":"Multiple","guest":false,"solo_clean":false}]}
```

Speaker actions that change the ASS Name also append a subtitle patch, so Subtitleist can update Name without reading the speaker log. The speaker export remains the canonical record of who was chosen.

| Speaker action | Subtitle patch |
| --- | --- |
| `confirm` | `set_speaker` with the bare `name`, `guest`, and `off_cast` |
| `fix` | `set_speaker` with the bare `name`, `guest`, and `off_cast` |
| `unsure` | none |
| `split` | `split` with the same part times, `cue_id`s, and canonical names. Speaker parts have no Text. The subtitle parts take their text from the editor; part 0 keeps the original Text until the reviewer retypes it |
| `solo_clean` | none. Not an ASS field |
| `text_mismatch` | the boolean only. Turning it on also writes a subtitle `note` whose comment is the line-note box, or `text mismatch`. That comment is not copied onto `note`. Deleting the comment does not clear the boolean |
| line note | a subtitle `note` only. Delete appends `delete_note` to the subtitle history and drops that note from the canonical file |
| speaker note | `note` on the existing speaker decision only. Delete appends `record: delete_note` to the speaker history and omits `note` on the canonical decision |

Retime, set text, merge, delete, and insert write the subtitle patch only. The canonical subtitle file is the collapsed list. The history file keeps every op after drag-coalesce.

## Names that stay distinct

The picker is keyed by the full `members[].name` string. It must not group by given name, nickname, or cosine neighbor.

| Pair | People | Expected `name` when the pack uses official order |
| --- | --- | --- |
| Kokoha | 江口心々華 and 藤野心葉 | `Kokoha Eguchi` and `Kokoha Fujino` |
| Yuka | 秋吉優花 and 江浦優香 | `Yuka Akiyoshi` and `Yuka Eura` |

If a pack's ASS already uses a different full-name spelling, `show.json` `name` wins and is copied verbatim. The two people in each pair still occupy two picker rows. These pairs are data on `DistinctSpeakerPairs` in `HktReview.Domain`.

## Video clock

Seek and cue times are media time on the opened file. Convert `H:MM:SS.cc` to seconds as hours×3600 + minutes×60 + seconds + centiseconds/100. There is no offset control. When the picture and the line disagree, the reviewer retimes the cue.

Speed changes the playback rate only. It does not scale stored timestamps.

A seek while paused is applied once. Play after that seek unpauses without seeking again when the seek already landed. LibVLC often keeps reporting the pre-seek time until playback resumes, so the playhead stays on the requested timestamp. A paused seek that never landed is applied when playback starts.

When playback reaches the end, the player is ended. LibVLC ignores Seek and Play in that state. A click or Play stops and opens the same file again, then seeks once the player is seekable. That restart is not the open warm-up and is not muted. A click lands on the line and stays paused. Play starts from that line. The skip-seek shortcut does not apply until the restarted seek has landed. The trace lines are `player ended` and `player restart-after-end target_ms=…`.

The first open of a file plays with audio muted until a video output exists and buffering has reached 100% (or no buffering event has arrived within 400 ms of that picture), then for another 400 ms, and then unmutes. Pressing Play during the hold unmutes immediately. The player is not paused for this: resuming a just-opened file makes libmp4 seek with a long preroll. A seek does not start another hold. `HKT_REVIEW_NO_WARMUP=1` or `--no-warmup` skips the hold. The trace records `warmup start` and `warmup end`.

**Player trace.** Off unless the process is started with `--trace-player` or `HKT_TRACE_PLAYER=1`, or the **Trace player** checkbox is turned on. The log is `<show>/review/player_trace.log`, rotating to `player_trace.1.log` and `player_trace.2.log` at 2 MB. It records LibVLC log lines, player events (playing, paused, buffering, error, end, sampled time and position, seekable, vout, length), and app events (seek target in milliseconds, rate, play, pause, follow-playback jumps, `resume … skip-seek` when unpause does not seek again, `player ended` and `player restart-after-end target_ms=…` when playback is started again after the end, `warmup start` / `warmup end` on the open hold). The launch arguments are the `vlc-args` line. A LibVLC line that contains `way too late` or `flushing buffers` also writes `audio late #N`, and closing the window writes `audio late summary count=N`. `--trace-player` also starts LibVLC at `--verbose=2` instead of `--quiet`, so native debug lines are in the file. The checkbox still records player and app events when the process was started quietly. Decoding stays `--avcodec-hw=none` unless `HKT_REVIEW_HW_DECODE` says otherwise. The same lines are mirrored to stderr. `HKT_TRACE_PLAYER=0` or `--trace-player=0` leaves the trace off.

## Failures

| Condition | Result |
| --- | --- |
| ASS missing | Cue list and editor stay closed. Video may still play |
| Video missing | Cue list still loads. Transport stays closed |
| Hints missing | Hint column empty |
| `show.json` missing | Picker fallback listed above |
| Patch or decision write fails | Status shows the error. The ASS is not opened for write |
| `ass_sha256` does not match the opened ASS | That file is not applied and is not appended. The status line names the file and both hashes |
| Op names a missing `cue_id`, or a `start` shared by two cues and no `cue_id` | Status error. The op is not applied to a different cue |
| `delete` then a later op on that identity, other than `note`, `delete_note`, `undelete`, or `purge` | Status error. No second line is appended |

## HKT Loremaster

Out of the app for v1. A later read-only hint may look up `assets/hkt48/glossary.json` by speaker Name and show the gloss next to the picker. The UI does not write glossary or lore files.

## Projects

| Project | Holds |
| --- | --- |
| `HktReview.Domain` | Cues, patch ops, the in-memory fold, edit builders, hint join, picker names |
| `HktReview.IO` | ASS reader, JSONL logs, hint loader, session store. Each canonical export is a header plus the collapsed records. Each history file is the raw log |
| `HktReview.App` | Avalonia window, LibVLC clock, cue list, editor |

`dotnet test` covers the fold, both logs, and a view-model pass that appends edits. The ASS bytes stay unchanged.
