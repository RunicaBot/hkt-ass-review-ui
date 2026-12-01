namespace HktReview.Domain;

/// <summary>
/// One detected handoff inside a cue. Several of these can share a cue when
/// sameshow and bankonly disagree.
/// </summary>
public sealed record OverlapChange(
    string From,
    string To,
    string SecondVoice,
    string ChangeTime,
    string SourceMode);

/// <summary>
/// One cue's overlap rows, grouped by cue_start and cue_end.
/// </summary>
public sealed record OverlapItem(
    string CueStart,
    string CueEnd,
    string Segment,
    string Text,
    string JaText,
    string MainSpeaker,
    string MainConfidence,
    IReadOnlyList<OverlapChange> Changes);

/// <summary>What the reviewer recorded for one grouped overlap item.</summary>
public sealed record OverlapReview(
    string CueStart,
    string CueEnd,
    string Verdict,
    string LineSpeaker,
    string CutOffSpeaker,
    string StackSub,
    string Note)
{
    public bool IsReviewed => Verdict is "real_overlap" or "speaker_change" or "no_second_voice";

    public static string Key(string cueStart, string cueEnd) => cueStart + "\n" + cueEnd;
}

/// <summary>One raw row of possible_overlaps.tsv before grouping.</summary>
public sealed record OverlapRaw(
    string CueStart,
    string CueEnd,
    string Segment,
    string Text,
    string JaText,
    string MainSpeaker,
    string MainConfidence,
    string SecondVoice,
    string ChangeFrom,
    string ChangeTo,
    string ChangeTime,
    string SourceMode);

public static class OverlapGrouping
{
    public static IReadOnlyList<OverlapItem> Group(IReadOnlyList<OverlapRaw> rows)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, List<OverlapRaw>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var key = OverlapReview.Key(row.CueStart, row.CueEnd);
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups.Add(key, list);
                order.Add(key);
            }

            list.Add(row);
        }

        var items = new List<OverlapItem>(order.Count);
        foreach (var key in order)
        {
            var list = groups[key];
            var first = list[0];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var changes = new List<OverlapChange>();
            foreach (var row in list)
            {
                var identity = string.Join(
                    "\n",
                    row.ChangeFrom,
                    row.ChangeTo,
                    row.SecondVoice,
                    row.ChangeTime,
                    row.SourceMode);
                if (!seen.Add(identity))
                {
                    continue;
                }

                changes.Add(new OverlapChange(
                    row.ChangeFrom,
                    row.ChangeTo,
                    row.SecondVoice,
                    row.ChangeTime,
                    row.SourceMode));
            }

            items.Add(new OverlapItem(
                first.CueStart,
                first.CueEnd,
                first.Segment,
                first.Text,
                first.JaText,
                first.MainSpeaker,
                first.MainConfidence,
                changes));
        }

        return items;
    }
}

public static class OverlapExport
{
    public const string Header =
        "cue_start\tcue_end\tchange_time\tsecond_voice\tsource_modes\tverdict\tline_speaker\tcut_off_speaker\tstack_sub\tnote";

    /// <summary>
    /// One row per reviewed item. Unreviewed items are omitted.
    /// Distinct change times and second-voice strings are joined with " | ".
    /// Source modes are comma-joined in file order, without spaces.
    /// </summary>
    public static string Tsv(IReadOnlyList<OverlapItem> items, IReadOnlyDictionary<string, OverlapReview> reviews)
    {
        var lines = new List<string> { Header };
        foreach (var item in items)
        {
            if (!reviews.TryGetValue(OverlapReview.Key(item.CueStart, item.CueEnd), out var review) || !review.IsReviewed)
            {
                continue;
            }

            lines.Add(string.Join(
                "\t",
                Field(item.CueStart),
                Field(item.CueEnd),
                Field(JoinPiped(item.Changes.Select(change => change.ChangeTime))),
                Field(JoinPiped(item.Changes.Select(change => change.SecondVoice))),
                Field(JoinModes(item.Changes.Select(change => change.SourceMode))),
                Field(review.Verdict),
                Field(review.LineSpeaker),
                Field(review.CutOffSpeaker),
                Field(review.StackSub),
                Field(review.Note)));
        }

        return string.Join("\n", lines) + "\n";
    }

    public static double PlaySeconds(string changeTime)
    {
        var seconds = AssClock.ToSeconds(changeTime) - 1;
        return seconds < 0 ? 0 : seconds;
    }

    public static string JoinPiped(IEnumerable<string> values) =>
        string.Join(" | ", Distinct(values));

    public static string JoinModes(IEnumerable<string> values) =>
        string.Join(",", Distinct(values));

    private static IEnumerable<string> Distinct(IEnumerable<string> values)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (value.Length == 0 || !seen.Add(value))
            {
                continue;
            }

            yield return value;
        }
    }

    private static string Field(string? value)
    {
        var text = value ?? "";
        if (text.Contains('\t') || text.Contains('\n') || text.Contains('\r') || text.Contains('"'))
        {
            return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return text;
    }
}
