# Review export

**Save & export review** is the only export button. It sits on the cue-list bar. One press flushes a held retime, then writes:

- `review/review_summary.json`
- `review/review_lines.tsv`
- `review/overlaps_review.tsv` only when `possible_overlaps.tsv` was loaded. The columns are unchanged, and unreviewed overlap items are still left out.
- `<show-id>_review<N>_<YYYYMMDD>.zip` in `review/`

The zip holds those files (the overlaps TSV only when it was written) plus `review_decisions.jsonl`, `review_decisions.history.jsonl`, `speaker_decisions.jsonl`, and `overlaps_review.jsonl` when that file is already on disk. Entries are the file names, not a `review/` folder. N starts at 1. Any zip already in `review/` whose name ends in `_review<N>_<YYYYMMDD>.zip` counts, including a different date, and the new file uses the next N. A file that is already there is not replaced. The status line shows the zip's path.

`<show-id>` is `show.json` `id`, or the folder name when the id is empty. Characters that cannot appear in a file name become `_`.

`reviewed` is the speaker check in the unnamed column between Name and Text. That check is drawn when a speaker decision is stored for the cue's identity (`confirm`, `fix`, `unsure`, or `split`). Selecting a line, retiming it, or editing its text does not draw the check and does not set `reviewed`. The app does not write `review_views.jsonl`. An older copy of that file is ignored.

A Style `Note` line cannot take a speaker decision, so it does not get a check. Those displayed lines are `non_speech_lines`. They stay in the TSV with `reviewed` 0 and are left out of `speech_lines_total`, so they are not part of the coverage percentage. A deleted cue is not on the list, so its row has `reviewed` 0 and is not a speech line or a non-speech line.

`coverage_mode` is `full` when every displayed speech line has a check, and `partial` otherwise. With no speech lines it is `full` and `coverage_pct` is 100.

## review/review_summary.json

UTF-8 JSON object.

| Field | Meaning |
| --- | --- |
| `show_id` | `show.json` `id`, or empty |
| `source_ass_path` | ASS path relative to the pack, the same path the JSONL header stores |
| `source_ass_sha256` | SHA-256 of that file |
| `app_version` | Assembly version, plus `+` and the first 7 hex digits of the git revision when the build embedded one |
| `export_time` | Local export time, ISO 8601 with a numeric offset (`2026-12-04T16:56:00.0000000+09:00`) |
| `coverage_mode` | `full` when every displayed speech line is checkmarked, otherwise `partial` |
| `speech_lines_total` | Displayed speech lines. Notes are not included |
| `speech_lines_reviewed` | Displayed speech lines whose check is showing |
| `speech_lines_unreviewed` | `speech_lines_total` minus `speech_lines_reviewed` |
| `coverage_pct` | `speech_lines_reviewed / speech_lines_total`, as a percent rounded to one decimal. 100 when there are no speech lines |
| `all_speech_lines_reviewed` | True when `speech_lines_unreviewed` is 0 |
| `non_speech_lines` | Displayed notes and other non-speech lines. Not part of the coverage figures |
| `review_number` | The N in the zip name |
| `zip_name` | The zip file name, without a directory |
| `counts.lines_total` | TSV rows, including deleted cues and notes |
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
| `reviewed` | `1` when the cue list shows the speaker check for this line, `0` otherwise. The check is a speaker decision on this cue's identity. A note, a delete, and a speech line with no decision are `0` |
| `speaker_changed` | `1` when both speaker cells are non-empty and differ. An insert is `0` |
| `solo_clean` | `1` when the speaker decision, or the matching split part, has `solo_clean` |
| `group_flag` | `crowd`, `all`, `multiple`, or `unknown` when the final speaker is that group. Otherwise empty. A delete uses the original speaker |
| `overlap_type` | `none`, or the overlap review verdict `real_overlap`, `speaker_change`, or `no_second_voice`. An empty verdict stays `none` |
| `line_speaker` | Overlap review "line belongs to", or empty |
| `cut_off_speaker` | Overlap review "started but cut off", or empty |
| `stacked_voices` | The overlap review's `stack_sub` (`yes` / `no`) when that review matched this row. There is no separate voice list, so this column is that flag. Empty when the row has no overlap review |
| `note` | Line notes and the speaker note, joined with ` \| `. A guest line is prefixed with `guest: ` and the bare name. Tabs, CR, LF, and backslashes are escaped as `\t`, `\r`, `\n`, and `\\` |

An overlap review matches a row when the cue start and end are the same instant, when a change time falls inside the displayed span (the later piece owns a time that sits on a split), or when the overlap starts at this row's start. A delete row matches on its original ASS span.
