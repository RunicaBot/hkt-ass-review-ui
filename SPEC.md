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
- Edits: retime, merge, split, delete, set text, set speaker, insert.
- Optional diarizer hints, joined on Start.
- Speaker picker: `show.json` members, `Guest:<name>`, Crowd, All, Unknown.
- Kokoha pair and Yuka pair stay distinct.
- Subtitle decisions append to `<show>/review_decisions.jsonl`.
- Speaker decisions append to `<show>/review/speaker_decisions.jsonl`.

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
| SDK / TFM | .NET 10 (`net10.0`) |
| UI | Avalonia 11.3 or newer |
| Video | LibVLCSharp.Avalonia 3.10.x |
| JSON | `System.Text.Json`, snake_case property names, string enums |
| Solution | `HktReview.Domain`, `HktReview.IO`, `HktReview.App` |

Avalonia plus LibVLC is the v1 host because one desktop process can open a local video, seek on the file's own clock, and append patch files next to the pack. WPF and WinUI stay out of v1 because they are Windows-only. A browser player would still need a local host to write the patches; that host can be added later on top of Domain and IO without a second copy of the file contracts.

LibVLC on Linux uses the system `libvlc`. Windows and macOS builds reference the VideoLAN native NuGet packages. Decoding defaults to software (`--avcodec-hw=none`) because VA-API and VDPAU drop frames after a seek. `HKT_REVIEW_HW_DECODE` re-enables it. Name is drawn in the cue list, not over the video, so the Avalonia airspace limit on overlays does not affect v1.

`HktReview.App` is the Avalonia window. Domain and IO do not reference Avalonia or LibVLC.

## Show directory

The feedback pack is the show workdir. Video is bound from local storage and is not copied into the pack.

```
<show>/
  show.json
  <ass path from show.json>          # read-only
  review_decisions.jsonl             # subtitle patch; created on first edit
  diarization/
    speaker_hints.tsv                # optional
    speaker_hints.json               # optional twin
  review/
    speaker_decisions.jsonl          # canonical speaker export; one final line per cue
    speaker_decisions.history.jsonl  # raw speaker log; not the Diarizer join file
```

`samples/one-show` is a pack with no video and no decision logs.

`show.json`:

| Field | Required | Meaning |
| --- | --- | --- |
| `title` | yes | Window title |
| `ass` | yes | ASS path relative to the show directory |
| `members` | yes | `{ "name", "ja", "nickname?" }`. `name` is the canonical English full name written into ASS Name and into `speaker`. `nickname` is the short label shown in the picker |
| `id` | no | Stable id for the session store, the spot-check sample, and the speaker-export header |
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

**Cue list.** One row per displayed cue, including top notes. Columns are start, end, Name, raw Text, hint name, confidence. Name is always present, including Crowd, All, Member, Note, Unknown, and `Guest:…`. An empty Name renders as an empty cell with a warning chip. Click seeks to the displayed start, including a second click on the row that is already selected. Clicking the Name cell of a speech cue also opens the speaker grid. The active row is the cue whose displayed interval contains the playhead. On overlap, the earlier displayed start wins, then list order.

**Cue editor.** Raw Text is the ASS Text field, override tags included. The list shows that same raw string so tags stay visible. Actions: set in to playhead, set out to playhead, nudge the whole cue ±0.10 s and ±0.01 s (one centisecond), nudge only the start or only the end by those same steps, split at playhead, merge with the next displayed cue, delete, insert at playhead, set speaker. Start −/+0.10 is `Q`/`W`. End −/+0.10 is `E`/`R`. Shift uses the 0.01 s step. A nudge that would put the start at or after the end, or before zero, is refused. Either nudge appends a `retime` with both `new_start` and `new_end`. Insert of a top note uses Style `Note`, Name `Note`, and a Text that contains `{\an8}`.

**Speaker picker.** Shown for speech cues. Hidden for Style `Note`. Entries are every `members[].name` in file order, then `All`, `Multiple`, `Crowd`, `Unknown`, and a Guest box. The opened menu is a grid of those entries, in that order, wide enough to show several columns at the current window size. A unique `nickname` is the button text; the value stored is still `members[].name`. A search box filters without reordering and also matches that nickname. Arrow keys move through the grid, Enter picks, and Esc closes. `Guest:` is prefixed to the trimmed text (`Guest:MC`). A value that already starts with `Guest:` is kept as typed. `Member` and `Note` are legal Name values already stored on cues; they are not extra picker rows.

`All`, `Multiple`, and `Crowd` are stored like any other speaker (ASS Name and the speaker log). They are never enrollment seeds: `solo_clean` is false even if the checkbox was on. `Unknown`, `Member`, and `Note` are not seeds either. A single named speaker, including `Guest:…`, defaults `solo_clean` to true.

An untouched `Member` line (Name is `Member` and that cue has no speaker decision) is drawn in amber with a dot. A cue with any speaker decision shows a check, including a `Member` line the reviewer marked `unsure`. A saved `solo_clean` adds `S` on that mark. A saved `text_mismatch` adds `≠`. `C` confirms the current hint. `S` toggles `solo_clean` when the subject is allowed to be a seed, and writes that bool immediately when the cue already has a speaker decision. `M` toggles `text_mismatch`. Neither key fires while a text box or the speaker grid has focus.

**Queues.** `All cues` shows the folded list. `Unsure hints` shows only cues whose joined hint confidence is `unsure`. `Spot-check` shows a sample of 15 `high` hints, or every high hint when the show has fewer than 15. The sample is a Fisher-Yates draw seeded by `show.json` `id` (or the show directory) plus `|high|15`, then put back in cue order, so the same show always yields the same lines. In either queue, confirm, fix, and unsure move the selection to the next visible cue.

**Hint detail.** Hint name, confidence chip, `runner_up`, `ja_text`, `top_cos`, `margin`, `segment`, and `current_tag`. `solo_clean` is a checkbox on confirm, fix, and each split part: this cue is a clean solo the diarizer may use as an enrollment seed. It is stored only on the speaker log. `text_mismatch` means the speaker is right and the translated text is not what was said. It is not an ASS field.

**Status.** Last append path and any write error. The ASS path keeps a read-only badge.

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

The in-memory fold applies `review_decisions.jsonl` in file order for display. The fold is not written back to the ASS.

## Subtitle patch

Path: `<show>/review_decisions.jsonl`, next to the working files inside the show directory. It is a sibling of the ASS, not a rewrite of the ASS.

The v1 writer appends UTF-8 JSONL (no BOM, one object per line, `\n` terminated). It creates the file on the first edit and does not rewrite earlier lines. A file whose first non-whitespace byte is `[` is a JSON array of the same objects; the reader accepts that form so a hand-edited array still folds. The writer does not emit the array form.

Each object is a `PatchOp`. `at` is optional ISO-8601 UTC. File order is the apply order.

| `op` | Required fields | Effect |
| --- | --- | --- |
| `retime` | `start`, `old_start`, `new_start`, `new_end`, plus preservation fields | Change displayed start and end |
| `merge` | `start`, `with_start`, `new_start`, `new_end`, `text`, plus preservation fields | Keep `start`, drop `with_start`, set the combined text and range |
| `split` | `start`, `parts` | Replace the cue with parts. Part 0 keeps identity `start`. Later parts are new cues identified by their own `start` |
| `delete` | `start` | Remove the cue. Include `old_start` when the cue was already retimed |
| `set_text` | `start`, `text`, plus preservation fields | Replace Text. Include `old_start` when already retimed |
| `set_speaker` | `start`, `name`, plus preservation fields | Replace Name. Include `old_start` when already retimed |
| `insert` | `start`, `new_end`, `layer`, `style`, `name`, `margin_l`, `margin_r`, `margin_v`, `effect`, `text` | Add a cue that has no original Dialogue line. `start` is its identity. No `old_start` |

`old_start` is the original Start, the same value as `start`. It is present on `retime`, and on every later op for a cue whose displayed timing already differs from the original Start.

Preservation fields are `layer`, `style`, `margin_l`, `margin_r`, `margin_v`, and `effect`, copied from the source Dialogue line. Override tags inside Text travel with `text`. The editor saves the raw Text string and does not strip `{\…}` tags. v1 does not offer a control that changes layer, margins, or effect; the fields are copied so a merge step can keep them.

`parts[]` objects use `start`, `end`, `name`, and `text`. Omitted style, layer, margins, and effect on a part mean "copy from the parent cue".

An `insert` whose `start` matches an existing identity is refused and is not appended.

```jsonl
{"op":"retime","start":"0:00:01.00","old_start":"0:00:01.00","new_start":"0:00:01.20","new_end":"0:00:03.40","layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"set_text","start":"0:00:01.00","old_start":"0:00:01.00","text":"Hello, everyone.","layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"set_speaker","start":"0:00:03.20","name":"Kokoha Fujino","layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"merge","start":"0:00:01.00","old_start":"0:00:01.00","with_start":"0:00:03.20","new_start":"0:00:01.20","new_end":"0:00:05.00","text":"Hello, everyone. {\\i1}Over here.{\\i0}","layer":0,"style":"Default","margin_l":0,"margin_r":0,"margin_v":0,"effect":""}
{"op":"split","start":"0:00:08.00","parts":[{"start":"0:00:08.00","end":"0:00:09.00","name":"Yuka Akiyoshi","text":"From the left."},{"start":"0:00:09.00","end":"0:00:10.00","name":"Yuka Eura","text":"From the right."}]}
{"op":"delete","start":"0:00:05.00"}
{"op":"insert","start":"0:00:12.00","new_end":"0:00:13.50","layer":0,"style":"Default","name":"Crowd","margin_l":0,"margin_r":0,"margin_v":0,"effect":"","text":"Cheer."}
```

Fold rules for the cue list:

1. Start from Dialogue cues in file order. Identity is the verbatim Start.
2. `retime` changes displayed start and end. Identity stays.
3. `set_text` and `set_speaker` change Text and Name.
4. `delete` removes the cue. A later op for that identity is an error on the status line.
5. `merge` updates the survivor and removes the cue whose identity is `with_start`. One merge line is the whole operation; the writer does not also append `delete`.
6. `split` removes the parent row. Part 0 inherits identity `start`. Each later part is a new cue.
7. `insert` appends a cue with identity `start`.

Displayed list order is displayed start, then original file order.

## Diarizer hints

Optional. When both files exist, the JSON twin is used if it parses, and the TSV is the fallback. A missing `diarization/` directory leaves the hint column empty and leaves the rest of the UI available. A hints file that is present but missing a required column disables hints and reports the column name.

TSV header, tab-separated, in this order:

```
start	end	segment	current_tag	ja_text	hint_name	confidence	top_cos	margin	runner_up
```

Extra columns are ignored. `confidence` is `high`, `medium`, or `unsure`. `segment` is an opaque id; a JSON number is accepted and stored as a string. Empty `top_cos`, `margin`, and `runner_up` are null.

Join key: canonical Start. The first hint wins when two hints share a start, and the status line counts the duplicate. Hints that match no cue increment an unmatched count and do not become cue rows.

`current_tag` and `ja_text` are context for the reviewer. They are not written back. The Name column shows the folded ASS Name. The hint column shows `hint_name` independently.

## Speaker decisions

The only speaker export Diarizer should join is `<show>/review/speaker_decisions.jsonl`. The writer creates `review/` on the first speaker action and rewrites that file as:

1. A header line, then
2. Exactly one decision per cue, the latest one, in cue order when the cue list is known.

`review/speaker_decisions.history.jsonl` is the append-only raw log of every speaker action, including confirms that a later fix replaced. It is not the join file. The first time the writer sees an old header-less `speaker_decisions.jsonl`, it copies those lines into the history file and then rewrites the canonical file. The reader still accepts a header-less file and a JSON array, and the latest line for a `cue_start` wins. `cue_start` is the cue identity (verbatim original Start).

The header is the first line. It has no `action`:

```json
{"record":"header","show_id":"250510","hints_file":"diarization/speaker_hints.json","hints_sha256":"<hex>"}
```

`show_id` is `show.json` `id`, or null. `hints_file` is the pack-relative hints file actually loaded (JSON when it parses, otherwise the TSV), or null when the pack has no hints. `hints_sha256` is the SHA-256 of that file's bytes, lowercase hex, or null. A decisions file from another show fails this check before any cue join.

`review_decisions.jsonl` is the subtitle patch only. It uses `op`, never `action`. Confirm and fix also append `set_speaker` there so the cue list and Subtitleist can change Name. That mirror is not a second speaker format: it has no `solo_clean`, `hint_was`, `confidence_was`, or `text_mismatch`. Do not join it to hints.

| `action` | Fields | Meaning |
| --- | --- | --- |
| `confirm` | `cue_start`, `cue_end`, `speaker`, `solo_clean`, `text_mismatch`, `hint_was`, `confidence_was` | Reviewer agrees with the hint. `speaker` is the hint resolved to a full name. `hint_was` stays the hint string. Hint accuracy is `action == confirm`, not string equality |
| `fix` | `cue_start`, `cue_end`, `speaker`, `solo_clean`, `text_mismatch`, `hint_was`, `confidence_was` | Choose a different speaker |
| `unsure` | `cue_start`, `cue_end`, `solo_clean`, `text_mismatch`, `hint_was`, `confidence_was` | Reviewer does not assign a speaker. No `speaker` or `parts`. `solo_clean` is false |
| `split` | `cue_start`, `cue_end`, `solo_clean`, `text_mismatch`, `parts`, `hint_was`, `confidence_was` | More than one speaker. The decision's own `solo_clean` is false. Each part has `start`, `end`, `speaker`, `solo_clean` |

`speaker` is the canonical English full name (`members[].name`). A unique `nickname`, or a unique given name, resolves to that full name. Kokoha does not: two members share it, so the string is left as written and the picker keeps both full names. `speaker_display` is the nickname when it differs from `speaker`, and is omitted otherwise. Older lines used `name`; the reader accepts `name` as an alias when `speaker` is absent, on the decision and on each part. New lines write `speaker` only. `cue_end`, `hint_was`, and `confidence_was` are always present. `hint_was` and `confidence_was` are the hint shown at decision time, JSON null when the cue had no hint. They are copied onto the decision so a later retime does not require joining hints again. `solo_clean` and `text_mismatch` are always present booleans. `at` is optional. Other null properties are omitted. `solo_clean` is false for `All`, `Multiple`, and `Crowd`.

`S` on a cue that already has a decision rewrites that cue's line with the new `solo_clean`. It does not invent a confirm. `S` before the first decision stays on the checkbox and is stored by the next confirm, fix, or split. `M` sets `text_mismatch`. On a cue with no decision yet, `M` writes `confirm` when the current speaker resolves to the hint, otherwise `fix` with the current speaker.

Split at playhead on a speech cue writes this `split` decision and the subtitle `split`. Part 1 is the picked speaker, or the cue Name. Part 2 is the part-2 picker, or part 1 when that picker is empty. An existing `text_mismatch` is kept on that split line. A note still splits in the subtitle patch only.

```jsonl
{"record":"header","show_id":"sample-show","hints_file":"diarization/speaker_hints.json","hints_sha256":"abc"}
{"action":"confirm","cue_start":"0:00:08.00","cue_end":"0:00:10.00","speaker":"Hiiro Yamano","speaker_display":"Hiiro","solo_clean":true,"text_mismatch":false,"hint_was":"Hiiro","confidence_was":"high"}
{"action":"fix","cue_start":"0:00:01.00","cue_end":"0:00:03.20","speaker":"Kokoha Fujino","solo_clean":false,"text_mismatch":true,"hint_was":"Kokoha Fujino","confidence_was":"medium"}
{"action":"unsure","cue_start":"0:00:10.00","cue_end":"0:00:12.00","solo_clean":false,"text_mismatch":false,"hint_was":"Yuka Eura","confidence_was":"unsure"}
{"action":"split","cue_start":"0:00:03.20","cue_end":"0:00:05.00","solo_clean":false,"text_mismatch":false,"hint_was":"Kokoha Fujino","confidence_was":"medium","parts":[{"start":"0:00:03.20","end":"0:00:04.10","speaker":"Kokoha Eguchi","solo_clean":true},{"start":"0:00:04.10","end":"0:00:05.00","speaker":"Multiple","solo_clean":false}]}
```

Speaker actions that change the ASS Name also append a subtitle patch, so Subtitleist can update Name without reading the speaker log. The speaker export remains the canonical record of who was chosen.

| Speaker action | Subtitle patch |
| --- | --- |
| `confirm` | `set_speaker` with the canonical full `name` |
| `fix` | `set_speaker` with the canonical full `name` |
| `unsure` | none |
| `split` | `split` with the same part times and canonical names. Speaker parts have no Text. The subtitle parts take their text from the editor; part 0 keeps the original Text until the reviewer retypes it |
| `solo_clean` | none. Not an ASS field |
| `text_mismatch` | none. Not an ASS field |

Retime, set text, merge, delete, and insert write the subtitle patch only. The subtitle patch stays append-only, in file order, and is not collapsed.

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

## Failures

| Condition | Result |
| --- | --- |
| ASS missing | Cue list and editor stay closed. Video may still play |
| Video missing | Cue list still loads. Transport stays closed |
| Hints missing | Hint column empty |
| `show.json` missing | Picker fallback listed above |
| Patch or decision append fails | Status shows the error. The ASS is not opened for write |
| `delete` then a later op on that identity | Status error. No second line is appended |

## HKT Loremaster

Out of the app for v1. A later read-only hint may look up `assets/hkt48/glossary.json` by speaker Name and show the gloss next to the picker. The UI does not write glossary or lore files.

## Projects

| Project | Holds |
| --- | --- |
| `HktReview.Domain` | Cues, patch ops, the in-memory fold, edit builders, hint join, picker names |
| `HktReview.IO` | ASS reader, JSONL logs, hint loader, session store. The subtitle patch is append-only. The speaker export is rewritten to one line per cue |
| `HktReview.App` | Avalonia window, LibVLC clock, cue list, editor |

`dotnet test` covers the fold, both logs, and a view-model pass that appends edits. The ASS bytes stay unchanged.
