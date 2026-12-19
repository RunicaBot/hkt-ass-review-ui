using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>Inputs for <see cref="ReviewLineExport"/>.</summary>
public sealed class ReviewExportInput
{
    public IReadOnlyList<AssCue> Source { get; init; } = [];

    public IReadOnlyList<PatchOp> Ops { get; init; } = [];

    public IReadOnlyList<EffectiveCue> Cues { get; init; } = [];

    public IReadOnlyDictionary<string, SpeakerDecision> Decisions { get; init; } =
        new Dictionary<string, SpeakerDecision>(StringComparer.Ordinal);

    public IReadOnlyList<OverlapItem> Overlaps { get; init; } = [];

    public IReadOnlyDictionary<string, OverlapReview> OverlapReviews { get; init; } =
        new Dictionary<string, OverlapReview>(StringComparer.Ordinal);

    public string ShowId { get; init; } = "";

    public string SourceAssPath { get; init; } = "";

    public string SourceAssSha256 { get; init; } = "";

    public string AppVersion { get; init; } = "";

    public DateTimeOffset ExportTime { get; init; }

    /// <summary>The N in <c>&lt;show&gt;_reviewN_&lt;date&gt;.zip</c>. The saver assigns it.</summary>
    public int ReviewNumber { get; init; }

    public string ZipName { get; init; } = "";
}

public sealed record ReviewPackage(ReviewSummary Summary, string LinesTsv);

public sealed record ReviewSummary
{
    [JsonPropertyName("show_id")]
    public string ShowId { get; init; } = "";

    [JsonPropertyName("source_ass_path")]
    public string SourceAssPath { get; init; } = "";

    [JsonPropertyName("source_ass_sha256")]
    public string SourceAssSha256 { get; init; } = "";

    [JsonPropertyName("app_version")]
    public string AppVersion { get; init; } = "";

    [JsonPropertyName("export_time")]
    public string ExportTime { get; init; } = "";

    [JsonPropertyName("coverage_mode")]
    public string CoverageMode { get; init; } = "partial";

    [JsonPropertyName("speech_lines_total")]
    public int SpeechLinesTotal { get; init; }

    [JsonPropertyName("speech_lines_reviewed")]
    public int SpeechLinesReviewed { get; init; }

    [JsonPropertyName("speech_lines_unreviewed")]
    public int SpeechLinesUnreviewed { get; init; }

    [JsonPropertyName("coverage_pct")]
    public double CoveragePct { get; init; }

    [JsonPropertyName("all_speech_lines_reviewed")]
    public bool AllSpeechLinesReviewed { get; init; }

    /// <summary>Displayed notes and other non-speech lines. They are not part of <see cref="SpeechLinesTotal"/>.</summary>
    [JsonPropertyName("non_speech_lines")]
    public int NonSpeechLines { get; init; }

    [JsonPropertyName("review_number")]
    public int ReviewNumber { get; init; }

    [JsonPropertyName("zip_name")]
    public string ZipName { get; init; } = "";

    [JsonPropertyName("counts")]
    public required ReviewCounts Counts { get; init; }

    [JsonPropertyName("per_member_final_line_counts")]
    public required IReadOnlyDictionary<string, int> PerMemberFinalLineCounts { get; init; }
}

public sealed record ReviewCounts
{
    [JsonPropertyName("lines_total")]
    public int LinesTotal { get; init; }

    [JsonPropertyName("lines_reviewed")]
    public int LinesReviewed { get; init; }

    [JsonPropertyName("lines_untouched")]
    public int LinesUntouched { get; init; }

    [JsonPropertyName("speaker_changes")]
    public int SpeakerChanges { get; init; }

    [JsonPropertyName("solo_clean_ticks")]
    public int SoloCleanTicks { get; init; }

    [JsonPropertyName("overlaps_marked")]
    public int OverlapsMarked { get; init; }

    [JsonPropertyName("splits")]
    public int Splits { get; init; }

    [JsonPropertyName("merges")]
    public int Merges { get; init; }

    [JsonPropertyName("inserts")]
    public int Inserts { get; init; }

    [JsonPropertyName("deletes")]
    public int Deletes { get; init; }

    /// <summary>Split ops still in effect. One op is two <see cref="Splits"/> rows.</summary>
    [JsonPropertyName("split_events")]
    public int SplitEvents { get; init; }

    /// <summary>Merge ops still in effect. The absorbed cue is not its own row, so this matches <see cref="Merges"/>.</summary>
    [JsonPropertyName("merge_events")]
    public int MergeEvents { get; init; }

    /// <summary>Insert ops still in effect, including one that was later deleted and is now a delete row. A purged insert is not counted.</summary>
    [JsonPropertyName("insert_events")]
    public int InsertEvents { get; init; }

    /// <summary>Delete ops still in effect. A purged line is not counted.</summary>
    [JsonPropertyName("delete_events")]
    public int DeleteEvents { get; init; }
}

/// <summary>One TSV row. <see cref="FinalIdx"/> is empty for a deleted original cue.</summary>
public sealed record ReviewLine(
    string FinalIdx,
    string OrigCueIds,
    string Op,
    string Start,
    string End,
    string OrigSpeaker,
    string FinalSpeaker,
    int Reviewed,
    int SpeakerChanged,
    int SoloClean,
    string GroupFlag,
    string OverlapType,
    string LineSpeaker,
    string CutOffSpeaker,
    string StackedVoices,
    string Note);

/// <summary>
/// Builds <c>review_summary.json</c> and <c>review_lines.tsv</c> from the folded
/// cue list. Structural ops win over a later text or speaker edit on the same row.
/// </summary>
public static class ReviewLineExport
{
    public const string Header =
        "final_idx\torig_cue_ids\top\tstart\tend\torig_speaker\tfinal_speaker\treviewed\tspeaker_changed\tsolo_clean\tgroup_flag\toverlap_type\tline_speaker\tcut_off_speaker\tstacked_voices\tnote";

    /// <summary>The cue-list speaker check. <paramref name="ops"/> supplies splits and inserts.</summary>
    public static bool ShowsSpeakerCheck(
        EffectiveCue cue,
        IReadOnlyDictionary<string, SpeakerDecision> decisions,
        IReadOnlyList<PatchOp> ops) =>
        SpeakerCheck.Build(ops, decisions).Shows(cue);

    public static ReviewPackage Build(ReviewExportInput input)
    {
        var walk = Walk(input.Source, input.Ops);
        var checks = SpeakerCheck.Build(input.Ops, input.Decisions);
        var deleted = CueFold.Apply(input.Source, input.Ops).DeletedCues;
        var rows = new List<ReviewLine>(input.Cues.Count + 4);
        var liveIds = new HashSet<string>(StringComparer.Ordinal);
        var speechTotal = 0;
        var speechReviewed = 0;
        var nonSpeech = 0;
        var index = 0;
        foreach (var cue in input.Cues)
        {
            index++;
            var slot = Match(walk.Slots, cue) ?? Synthetic(cue);
            if (slot.CueId.Length > 0)
            {
                liveIds.Add(slot.CueId);
            }

            var row = Line(input, checks, cue, slot, index.ToString(CultureInfo.InvariantCulture));
            rows.Add(row);
            if (cue.Kind == CueKind.Speech)
            {
                speechTotal++;
                if (row.Reviewed == 1)
                {
                    speechReviewed++;
                }
            }
            else
            {
                nonSpeech++;
            }
        }

        foreach (var slot in walk.Slots.Where(slot => slot.Removed && slot.Op == "delete" && !liveIds.Contains(slot.CueId))
                     .OrderBy(slot => slot.SourceIndex))
        {
            var gone = MatchDeleted(deleted, slot);
            var row = Line(input, checks, cue: null, slot, "");
            var decision = gone is null
                ? SpeakerDecisions.ForCue(input.Decisions, slot.Identity)
                : DecisionFor(input.Decisions, gone, slot);
            rows.Add(row with { Note = Note(gone, decision) });
        }

        var members = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.FinalIdx.Length == 0 || row.FinalSpeaker.Length == 0)
            {
                continue;
            }

            members[row.FinalSpeaker] = members.GetValueOrDefault(row.FinalSpeaker) + 1;
        }

        var ordered = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in members.Keys.Order(StringComparer.Ordinal))
        {
            ordered[name] = members[name];
        }

        var reviewed = rows.Count(row => row.Reviewed == 1);
        var untouched = rows.Count(row => row.Reviewed == 0 && row.Op != "delete");
        var speechUnreviewed = speechTotal - speechReviewed;
        var allSpeech = speechUnreviewed == 0;
        var summary = new ReviewSummary
        {
            ShowId = input.ShowId,
            SourceAssPath = input.SourceAssPath,
            SourceAssSha256 = input.SourceAssSha256,
            AppVersion = input.AppVersion,
            ExportTime = input.ExportTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffK", CultureInfo.InvariantCulture),
            CoverageMode = allSpeech ? "full" : "partial",
            SpeechLinesTotal = speechTotal,
            SpeechLinesReviewed = speechReviewed,
            SpeechLinesUnreviewed = speechUnreviewed,
            CoveragePct = speechTotal == 0
                ? 100
                : Math.Round(100d * speechReviewed / speechTotal, 1, MidpointRounding.AwayFromZero),
            AllSpeechLinesReviewed = allSpeech,
            NonSpeechLines = nonSpeech,
            ReviewNumber = input.ReviewNumber,
            ZipName = input.ZipName,
            Counts = new ReviewCounts
            {
                LinesTotal = rows.Count,
                LinesReviewed = reviewed,
                LinesUntouched = untouched,
                SpeakerChanges = rows.Count(row => row.SpeakerChanged == 1),
                SoloCleanTicks = rows.Count(row => row.SoloClean == 1),
                OverlapsMarked = rows.Count(row => row.OverlapType is "real_overlap" or "speaker_change" or "no_second_voice"),
                Splits = rows.Count(row => row.Op == "split"),
                Merges = rows.Count(row => row.Op == "merge"),
                Inserts = rows.Count(row => row.Op == "insert"),
                Deletes = rows.Count(row => row.Op == "delete"),
                SplitEvents = walk.Splits,
                MergeEvents = walk.Merges,
                InsertEvents = walk.Inserts,
                DeleteEvents = walk.Deletes,
            },
            PerMemberFinalLineCounts = ordered,
        };
        return new ReviewPackage(summary, ToTsv(rows));
    }

    public static string ToTsv(IReadOnlyList<ReviewLine> rows)
    {
        var builder = new StringBuilder();
        builder.Append(Header).Append('\n');
        foreach (var row in rows)
        {
            builder.Append(Field(row.FinalIdx)).Append('\t');
            builder.Append(Field(row.OrigCueIds)).Append('\t');
            builder.Append(Field(row.Op)).Append('\t');
            builder.Append(Field(row.Start)).Append('\t');
            builder.Append(Field(row.End)).Append('\t');
            builder.Append(Field(row.OrigSpeaker)).Append('\t');
            builder.Append(Field(row.FinalSpeaker)).Append('\t');
            builder.Append(row.Reviewed).Append('\t');
            builder.Append(row.SpeakerChanged).Append('\t');
            builder.Append(row.SoloClean).Append('\t');
            builder.Append(Field(row.GroupFlag)).Append('\t');
            builder.Append(Field(row.OverlapType)).Append('\t');
            builder.Append(Field(row.LineSpeaker)).Append('\t');
            builder.Append(Field(row.CutOffSpeaker)).Append('\t');
            builder.Append(Field(row.StackedVoices)).Append('\t');
            builder.Append(Field(row.Note)).Append('\n');
        }

        return builder.ToString();
    }

    private static ReviewLine Line(
        ReviewExportInput input,
        SpeakerCheck checks,
        EffectiveCue? cue,
        Slot slot,
        string finalIdx)
    {
        var decision = cue is null ? null : DecisionFor(input.Decisions, cue, slot);
        var op = slot.Op;
        if (op == "keep" && decision is not null)
        {
            op = "edit";
        }

        var reviewed = cue is not null && checks.Shows(cue);
        var finalSpeaker = cue?.Name.Trim() ?? "";
        var origSpeaker = slot.OrigSpeaker.Trim();
        var changed = origSpeaker.Length > 0
            && finalSpeaker.Length > 0
            && !string.Equals(origSpeaker, finalSpeaker, StringComparison.Ordinal);
        var review = MatchOverlap(input, cue, slot);
        var overlapType = review is { IsReviewed: true }
            ? OverlapVerdicts.Wire(review.Verdict)
            : "none";
        if (overlapType.Length == 0)
        {
            overlapType = "none";
        }

        var groupSource = finalSpeaker.Length > 0 ? finalSpeaker : origSpeaker;
        return new ReviewLine(
            finalIdx,
            string.Join(',', slot.OrigIds),
            op,
            Clock(cue?.DisplayStart ?? slot.SourceStart),
            Clock(cue?.DisplayEnd ?? slot.SourceEnd),
            origSpeaker,
            finalSpeaker,
            reviewed ? 1 : 0,
            changed ? 1 : 0,
            Solo(cue, decision),
            GroupFlag(groupSource),
            overlapType,
            review?.LineSpeaker.Trim() ?? "",
            review?.CutOffSpeaker.Trim() ?? "",
            review?.StackSub.Trim() ?? "",
            Note(cue, decision));
    }

    private static string Note(EffectiveCue? cue, SpeakerDecision? decision)
    {
        if (cue is null)
        {
            return "";
        }

        List<string> parts = [];
        if (cue.Guest && cue.Name.Trim().Length > 0)
        {
            parts.Add("guest: " + cue.Name.Trim());
        }

        foreach (var line in cue.LineNotes)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                parts.Add(line.Trim());
            }
        }

        if (!string.IsNullOrWhiteSpace(decision?.Note))
        {
            parts.Add(decision.Note.Trim());
        }

        return string.Join(" | ", parts);
    }

    private static int Solo(EffectiveCue? cue, SpeakerDecision? decision)
    {
        if (cue is null || decision is null)
        {
            return 0;
        }

        return SpeakerDecisions.SoloFor(decision, cue) ? 1 : 0;
    }

    private static EffectiveCue? MatchDeleted(IReadOnlyList<EffectiveCue> deleted, Slot slot)
    {
        if (slot.CueId.Length > 0)
        {
            var byId = deleted.LastOrDefault(cue => cue.CueId == slot.CueId);
            if (byId is not null)
            {
                return byId;
            }
        }

        var exact = deleted.Where(cue => cue.Identity == slot.Identity).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var same = deleted.Where(cue => AssClock.SameInstant(cue.Identity, slot.Identity)).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    private static SpeakerDecision? DecisionFor(
        IReadOnlyDictionary<string, SpeakerDecision> decisions,
        EffectiveCue cue,
        Slot slot)
    {
        var direct = SpeakerDecisions.ForLine(decisions, cue);
        if (direct is not null)
        {
            return direct;
        }

        if (slot.Op != "split" || slot.RootIdentity.Length == 0)
        {
            return null;
        }

        var parent = SpeakerDecisions.ForCue(decisions, slot.RootIdentity);
        return parent?.Action is SplitSpeaker ? parent : null;
    }

    private static OverlapReview? MatchOverlap(ReviewExportInput input, EffectiveCue? cue, Slot slot)
    {
        if (input.Overlaps.Count == 0 || input.OverlapReviews.Count == 0)
        {
            return null;
        }

        List<OverlapItem> exact = [];
        List<OverlapItem> inside = [];
        List<OverlapItem> starts = [];
        foreach (var item in input.Overlaps)
        {
            if (cue is not null && Span(item, cue.DisplayStart, cue.DisplayEnd))
            {
                exact.Add(item);
            }
            else if (Span(item, slot.SourceStart, slot.SourceEnd))
            {
                exact.Add(item);
            }
            else if (cue is not null && ChangeInside(item, cue))
            {
                inside.Add(item);
            }
            else if (cue is not null
                && (AssClock.SameInstant(item.CueStart, cue.DisplayStart)
                    || AssClock.SameInstant(item.CueStart, slot.Identity)))
            {
                starts.Add(item);
            }
        }

        return Best(input.OverlapReviews, exact)
            ?? Best(input.OverlapReviews, inside)
            ?? Best(input.OverlapReviews, starts);
    }

    private static OverlapReview? Best(
        IReadOnlyDictionary<string, OverlapReview> reviews,
        List<OverlapItem> items)
    {
        OverlapReview? fallback = null;
        foreach (var item in items)
        {
            if (!reviews.TryGetValue(OverlapReview.Key(item.CueStart, item.CueEnd), out var review))
            {
                continue;
            }

            if (review.IsReviewed)
            {
                return review;
            }

            fallback ??= review;
        }

        return fallback;
    }

    private static bool Span(OverlapItem item, string start, string end) =>
        AssClock.SameInstant(item.CueStart, start) && AssClock.SameInstant(item.CueEnd, end);

    private static bool ChangeInside(OverlapItem item, EffectiveCue cue)
    {
        if (!AssClock.TryParse(cue.DisplayStart, out var start) || !AssClock.TryParse(cue.DisplayEnd, out var end))
        {
            return false;
        }

        foreach (var change in item.Changes)
        {
            if (AssClock.TryParse(change.ChangeTime, out var time) && time >= start && time < end)
            {
                return true;
            }
        }

        return false;
    }

    private static string GroupFlag(string name)
    {
        if (name.Equals("Crowd", StringComparison.OrdinalIgnoreCase))
        {
            return "crowd";
        }

        if (name.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            return "all";
        }

        if (name.Equals("Multiple", StringComparison.OrdinalIgnoreCase))
        {
            return "multiple";
        }

        if (name.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return "unknown";
        }

        return "";
    }

    private static string Clock(string text) =>
        AssClock.TryParse(text, out var cs) ? AssClock.Format(cs) : text;

    private static string Field(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }

    private static Slot? Match(List<Slot> slots, EffectiveCue cue)
    {
        if (cue.CueId.Length > 0)
        {
            var byId = slots.LastOrDefault(slot => !slot.Removed && slot.CueId == cue.CueId);
            if (byId is not null)
            {
                return byId;
            }
        }

        var same = slots.Where(slot => !slot.Removed && AssClock.SameInstant(slot.Identity, cue.Identity)).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    private static Slot Synthetic(EffectiveCue cue) => new()
    {
        CueId = cue.CueId,
        Identity = cue.Identity,
        OrigSpeaker = cue.Name,
        OrigIds = cue.CueId.Length == 0 ? [] : [cue.CueId],
        Op = "keep",
        SourceStart = cue.Identity,
        SourceEnd = cue.OriginalEnd,
        RootIdentity = cue.Identity,
    };

    private static WalkResult Walk(IReadOnlyList<AssCue> source, IReadOnlyList<PatchOp> ops)
    {
        List<Slot> slots = [with(capacity: source.Count)];
        for (var index = 0; index < source.Count; index++)
        {
            var cue = source[index];
            var id = string.IsNullOrEmpty(cue.CueId) ? index.ToString(CultureInfo.InvariantCulture) : cue.CueId;
            slots.Add(new Slot
            {
                CueId = id,
                Identity = cue.Start,
                OrigSpeaker = cue.Name,
                OrigIds = [id],
                Op = "keep",
                SourceStart = cue.Start,
                SourceEnd = cue.End,
                RootIdentity = cue.Start,
                SourceIndex = index,
            });
        }

        var splits = 0;
        var merges = 0;
        var inserts = 0;
        var deletes = 0;
        var nextInsert = source.Count;
        var active = PatchCollapse.WithoutUndone(ops);
        HashSet<string> purgedIds = [with(StringComparer.Ordinal)];
        foreach (var op in active)
        {
            if (op.Op == PatchOpKind.Purge && !string.IsNullOrEmpty(op.CueId))
            {
                purgedIds.Add(op.CueId);
            }
        }

        foreach (var op in active)
        {
            switch (op.Op)
            {
                case PatchOpKind.Delete:
                    if (Find(slots, op) is { } deleted)
                    {
                        deleted.Removed = true;
                        deleted.Touched = true;
                        if (purgedIds.Contains(deleted.CueId))
                        {
                            deleted.Op = "purged";
                        }
                        else
                        {
                            deleted.Op = "delete";
                            deletes++;
                        }
                    }

                    break;
                case PatchOpKind.Purge:
                    break;
                case PatchOpKind.Merge:
                    if (Find(slots, op) is { } survivor)
                    {
                        survivor.Op = "merge";
                        survivor.Touched = true;
                        var absorbed = FindAbsorbed(slots, op);
                        if (absorbed is not null)
                        {
                            foreach (var id in absorbed.OrigIds)
                            {
                                if (!survivor.OrigIds.Contains(id, StringComparer.Ordinal))
                                {
                                    survivor.OrigIds.Add(id);
                                }
                            }

                            absorbed.Removed = true;
                            absorbed.Op = "merged-away";
                        }

                        merges++;
                    }

                    break;
                case PatchOpKind.Split:
                    if (Find(slots, op) is { } parent && op.Parts is { Count: > 0 } parts)
                    {
                        parent.Removed = true;
                        parent.Op = "split-source";
                        for (var index = 0; index < parts.Count; index++)
                        {
                            var part = parts[index];
                            slots.Add(new Slot
                            {
                                CueId = part.CueId ?? (index == 0 ? parent.CueId : parent.CueId + "." + index),
                                Identity = index == 0 ? parent.Identity : part.Start,
                                OrigSpeaker = parent.OrigSpeaker,
                                OrigIds = [.. parent.OrigIds],
                                Op = "split",
                                Touched = true,
                                SourceStart = part.Start,
                                SourceEnd = part.End,
                                RootIdentity = parent.RootIdentity,
                                SourceIndex = parent.SourceIndex,
                            });
                        }

                        splits++;
                    }

                    break;
                case PatchOpKind.Insert:
                    if (!string.IsNullOrWhiteSpace(op.NewEnd) && !string.IsNullOrWhiteSpace(op.Text))
                    {
                        var id = string.IsNullOrEmpty(op.CueId) ? "insert:" + op.Start : op.CueId;
                        if (purgedIds.Contains(id))
                        {
                            break;
                        }

                        slots.Add(new Slot
                        {
                            CueId = id,
                            Identity = op.Start,
                            OrigSpeaker = "",
                            OrigIds = [],
                            Op = "insert",
                            Touched = true,
                            SourceStart = op.Start,
                            SourceEnd = op.NewEnd,
                            RootIdentity = op.Start,
                            SourceIndex = nextInsert++,
                        });
                        inserts++;
                    }

                    break;
                case PatchOpKind.Retime:
                case PatchOpKind.SetText:
                case PatchOpKind.SetSpeaker:
                case PatchOpKind.Note:
                case PatchOpKind.DeleteNote:
                    if (Find(slots, op) is { } edited)
                    {
                        edited.Touched = true;
                        if (edited.Op == "keep")
                        {
                            edited.Op = "edit";
                        }
                    }

                    break;
            }
        }

        return new WalkResult(slots, splits, merges, inserts, deletes);
    }

    private static Slot? Find(List<Slot> slots, PatchOp op)
    {
        if (!string.IsNullOrEmpty(op.CueId))
        {
            return slots.FirstOrDefault(slot => !slot.Removed && slot.CueId == op.CueId);
        }

        return FindByStart(slots, op.Start);
    }

    private static Slot? FindAbsorbed(List<Slot> slots, PatchOp op)
    {
        if (!string.IsNullOrEmpty(op.WithCueId))
        {
            var byId = slots.FirstOrDefault(slot => !slot.Removed && slot.CueId == op.WithCueId);
            if (byId is not null)
            {
                return byId;
            }
        }

        return string.IsNullOrWhiteSpace(op.WithStart) ? null : FindByStart(slots, op.WithStart);
    }

    private static Slot? FindByStart(List<Slot> slots, string start)
    {
        var exact = slots.Where(slot => !slot.Removed && slot.Identity == start).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        if (exact.Count != 0)
        {
            return null;
        }

        var matches = slots.Where(slot => !slot.Removed && AssClock.SameInstant(slot.Identity, start)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private sealed class Slot
    {
        public string CueId { get; init; } = "";

        public string Identity { get; init; } = "";

        public string OrigSpeaker { get; init; } = "";

        public List<string> OrigIds { get; init; } = [];

        public string Op { get; set; } = "keep";

        public bool Removed { get; set; }

        public bool Touched { get; set; }

        public string SourceStart { get; init; } = "";

        public string SourceEnd { get; init; } = "";

        public string RootIdentity { get; init; } = "";

        public int SourceIndex { get; init; }
    }

    private sealed record WalkResult(List<Slot> Slots, int Splits, int Merges, int Inserts, int Deletes);
}
