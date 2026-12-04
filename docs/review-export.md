# Review export

`Export review` writes two files next to the existing logs. It does not change `review_decisions.jsonl`, `speaker_decisions.jsonl`, their history files, or `overlaps_review.tsv`.

The checkbox **I checked every line** is the only input to `coverage_mode`. Leave it off and the file says `partial`. Check it and the file says `full`. The app does not infer this from how many lines were opened or edited, and it does not remember the box after the pack is opened again.

Selecting a cue appends `review/review_views.jsonl` (`cue_id`, `start`). That file is how a line stays "viewed" after the pack is reopened. Following playback does not write it. A pack saved before this file existed has no view record, so a line counts as reviewed only when it was edited: a subtitle op (retime, text, speaker, note) or a speaker decision.

## review/review_summary.json

UTF-8 JSON object.

| Field | Meaning |
| --- | --- |
| `show_id` | `show.json` `id`, or empty |
| `source_ass_path` | ASS path relative to the pack, the same path the JSONL header stores |
| `source_ass_sha256` | SHA-256 of that file |
| `app_version` | Assembly version, plus `+` and the first 7 hex digits of the git revision when the build embedded one |
| `export_time` | Local export time, ISO 8601 with a numeric offset (`2026-12-04T16:56:00.0000000+09:00`) |
| `coverage_mode` | `full` or `partial`, from the checkbox only |
| `counts.lines_total` | TSV rows, including deleted cues |
| `counts.lines_reviewed` | Rows with `reviewed` 1 |
| `counts.lines_untouched` | Rows with `reviewed` 0. The two counts add up to `lines_total` |
| `counts.speaker_changes` | Rows with `speaker_changed` 1 |
| `counts.solo_clean_ticks` | Rows with `solo_clean` 1 |
| `counts.overlaps_marked` | Rows whose `overlap_type` is `real_overlap`, `speaker_change`, or `no_second_voice` |
| `counts.splits` / `merges` / `inserts` / `deletes` | How many of those ops remain after undos. A split is one op and two rows |
| `per_member_final_line_counts` | `{speaker: count}` over rows that still have a `final_idx`. Deletes are not counted |

## review/review_lines.tsv

UTF-8, no BOM, header row, one tab-separated row per final line. A deleted original cue is an extra row with an empty `final_idx`. A cue absorbed by a merge is not a delete row; its id is listed on the survivor.

Times are `H:MM:SS.cc` (hours without a leading zero, two-digit minutes, seconds, and centiseconds). That is the same form `AssClock` writes into `new_start` / `new_end`. A final row uses the displayed times. A delete row uses the original ASS times.

`orig_cue_ids` is the original dialogue index (`0`, `1`, …). A merge lists the survivor and then each absorbed id, comma-separated (`0,1`). Every piece of a split repeats the parent id. An insert has no ASS line, so `orig_cue_ids` is empty. The insert's own id (`insert:…`) stays on the subtitle log.

| Column | Meaning |
| --- | --- |
| `final_idx` | 1-based position in the displayed list. Empty on a delete |
| `orig_cue_ids` | Original cue ids, as above |
| `op` | `keep`, `edit`, `split`, `merge`, `insert`, or `delete`. A structural op stays even if the text or speaker was also changed |
| `start`, `end` | Displayed times, or the ASS times on a delete |
| `orig_speaker` | ASS Name. Empty on an insert. A split piece keeps the parent's ASS name |
| `final_speaker` | Name on the displayed line. Empty on a delete |
| `reviewed` | `1` if this cue was selected (`review_views.jsonl`) or edited (subtitle op or speaker decision). `0` if it was left alone. Older packs with no view file are `1` only for edits |
| `speaker_changed` | `1` when both speaker cells are non-empty and differ. An insert is `0` |
| `solo_clean` | `1` when the speaker decision, or the matching split part, has `solo_clean` |
| `group_flag` | `crowd`, `all`, `multiple`, or `unknown` when the final speaker is that group. Otherwise empty. A delete uses the original speaker |
| `overlap_type` | `none`, or the overlap review verdict `real_overlap`, `speaker_change`, or `no_second_voice`. An empty verdict stays `none` |
| `line_speaker` | Overlap review "line belongs to", or empty |
| `cut_off_speaker` | Overlap review "started but cut off", or empty |
| `stacked_voices` | The overlap review's `stack_sub` (`yes` / `no`) when that review matched this row. There is no separate voice list, so this column is that flag. Empty when the row has no overlap review |
| `note` | Line notes and the speaker note, joined with ` \| `. A guest line is prefixed with `guest: ` and the bare name. Tabs, CR, LF, and backslashes are escaped as `\t`, `\r`, `\n`, and `\\` |

An overlap review matches a row when the cue start and end are the same instant, when a change time falls inside the displayed span (the later piece owns a time that sits on a split), or when the overlap starts at this row's start. A delete row matches on its original ASS span.
