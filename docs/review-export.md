# Review export

**Save & export review** is the only export button. It sits on the cue-list bar. One press flushes a held retime, then writes:

- `review/review_summary.json`
- `review/review_lines.tsv`
- `review/overlaps_review.tsv` only when `possible_overlaps.tsv` was loaded. The columns are unchanged, and unreviewed overlap items are still left out.
- `<show-id>_review<N>_<YYYYMMDD>.zip` in `review/`

The zip holds those files (the overlaps TSV only when it was written) plus `review_decisions.jsonl`, `review_decisions.history.jsonl`, `speaker_decisions.jsonl`, and `overlaps_review.jsonl` when that file is already on disk. Entries are the file names, not a `review/` folder. N starts at 1. Any zip already in `review/` whose name ends in `_review<N>_<YYYYMMDD>.zip` counts, including a different date, and the new file uses the next N. A file that is already there is not replaced. The status line shows the zip's path.

Confirm, fix, text, line notes, retimes, split, merge, insert, delete, and overlap marks update the cue list before any file is written. A text or note edit refreshes that row. A retime, including a held nudge released onto the line and a right-click reset of one timestamp, moves that row. Split, merge, insert, and delete touch only the rows they add or remove. History lines are appended, in order, by one background writer. `review_decisions.jsonl`, `speaker_decisions.jsonl`, and `overlaps_review.jsonl` are the current rows, so each is rewritten as a whole file, about 200 ms after the last edit, and a burst of edits becomes one rewrite. The rewrite goes to a temporary file and is then moved into place. Save & export review, closing the window, and opening another show flush that queue first, so the zip and the next show see the edits. A crash can drop edits still in the queue, a few hundred milliseconds of them, and can leave a partial last line in a history file. That partial line is ignored. The next open reads the history files, so a canonical file that is one rewrite behind is not what the app loads. A write that fails is reported on the status line.

`<show-id>` is `show.json` `id` when that field is set, otherwise the pack folder name (`250322` for a folder of that name). The same string is `show_id` in the summary and the prefix of the zip. Characters that cannot appear in a file name become `_`.

`reviewed` is the speaker check in the unnamed column between Name and Text. The check is drawn when any of these is true:

- a speaker decision matches this cue's identity, its displayed start, or its cue id (so a retime does not drop a decision that was stored on the other of those two times, and a merge survivor keeps a decision that was stored on an absorbed cue)
- the row is either half of a split
- the row is an insert with a speaker name

A speech insert also writes a speaker decision. Its `cue_id` is the insert id (`insert:` plus the original start). That id does not change when the line is retimed, and solo clean and the speaker note are stored on that decision. The insert op still carries the name for the subtitle file. A split half uses the split's speaker decision; the second half is matched by its part `cue_id`, not by the new start time.

Selecting a line, or editing only its text or time, does not draw the check. An original ASS line with no speaker decision and no split or insert stays unchecked. The app does not write `review_views.jsonl`. An older copy of that file is ignored.

A Style `Note` line cannot take a speaker decision, so it does not get a check. Those displayed lines are `non_speech_lines`. They stay in the TSV with `reviewed` 0 and are left out of `speech_lines_total`, so they are not part of the coverage percentage. A deleted cue is not on the live list, so its row has `reviewed` 0 and is not a speech line or a non-speech line. The cue list's **Deleted lines** filter shows only those lines. Notes added there are stored with the other notes and copied onto that delete row.

**Delete permanently** is shown on the editor bar only while the Deleted lines filter is active, and it is enabled while a deleted line is selected. On the other filters the button is not in the bar. It sits after Insert note, so the other buttons stay where they are. It appends `purge` to `review_decisions.history.jsonl`. The line leaves the Deleted lines view. It is not a TSV row, and it is left out of `counts.deletes`, `delete_events`, `inserts`, `insert_events`, and `lines_total`. A purged insert is removed from the canonical subtitle file and from `speaker_decisions.jsonl`, as if the insert never happened. A purged original ASS cue keeps one `delete` in the canonical subtitle file, with no notes and no speaker decision, so Subtitleist still drops the line and the review has no delete row. Both history files keep every line. Right-click **Delete permanently** appends `undo_purge` and brings back the last purged line, still deleted, with its notes and speaker decision. Repeated right-clicks walk back in that order.

`coverage_mode` is `full` when every displayed speech line has a check, and `partial` otherwise. With no speech lines it is `full` and `coverage_pct` is 100.

## review/review_summary.json

UTF-8 JSON object.

| Field | Meaning |
| --- | --- |
| `show_id` | `show.json` `id`, or the pack folder name when `id` is absent. Same string as the zip prefix |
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
| `counts.lines_total` | TSV data rows, including notes and deletes. A purged line is not a row |
| `counts.lines_reviewed` | TSV rows with `reviewed` 1 |
| `counts.lines_untouched` | TSV rows that still have a `final_idx` and `reviewed` 0. Deletes are not included. `lines_reviewed + lines_untouched + deletes` equals `lines_total` |
| `counts.speaker_changes` | TSV rows with `speaker_changed` 1 |
| `counts.solo_clean_ticks` | TSV rows with `solo_clean` 1 |
| `counts.overlaps_marked` | TSV rows whose `overlap_type` is `real_overlap`, `speaker_change`, or `no_second_voice` |
| `counts.splits` / `merges` / `inserts` / `deletes` | TSV rows with that `op` |
| `counts.split_events` | Split ops still in effect after undos. One event is two `splits` rows |
| `counts.merge_events` | Merge ops still in effect. Each leaves one survivor row, so this matches `merges`. The absorbed cue is not a row |
| `counts.insert_events` | Insert ops still in effect, including an insert that was later deleted. `inserts` counts only rows whose `op` is still `insert`. A purged insert is not counted |
| `counts.delete_events` | Delete ops still in effect. This matches `deletes`. A purged line is not counted |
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
| `reviewed` | `1` when the cue list shows the speaker check, `0` otherwise. That is a matching speaker decision, either half of a split, or an insert that has a speaker. A note, a delete, and an original line with no decision are `0` |
| `speaker_changed` | `1` when both speaker cells are non-empty and differ. An insert is `0` |
| `solo_clean` | `1` when the speaker decision for this cue id, or the matching split part, has `solo_clean`. An insert uses the decision written with the insert |
| `group_flag` | `crowd`, `all`, `multiple`, or `unknown` when the final speaker is that group. Otherwise empty. A delete uses the original speaker |
| `overlap_type` | `none`, or the overlap review verdict `real_overlap`, `speaker_change`, or `no_second_voice`. An empty verdict stays `none` |
| `line_speaker` | Overlap review "line belongs to", or empty |
| `cut_off_speaker` | Overlap review "started but cut off", or empty |
| `stacked_voices` | The overlap review's `stack_sub` (`yes` / `no`) when that review matched this row. There is no separate voice list, so this column is that flag. Empty when the row has no overlap review |
| `note` | Line notes and the speaker note, joined with ` \| `. A guest line is prefixed with `guest: ` and the bare name. A delete row uses the same join for the notes that belonged to that cue, including a deleted insert (`cue_id` `insert:…`). Tabs, CR, LF, and backslashes are escaped as `\t`, `\r`, `\n`, and `\\` |

An overlap review matches a row when the cue start and end are the same instant, when a change time falls inside the displayed span (the later piece owns a time that sits on a split), or when the overlap starts at this row's start. A delete row matches on its original ASS span.
