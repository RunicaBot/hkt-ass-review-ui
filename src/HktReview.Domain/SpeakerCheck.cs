namespace HktReview.Domain;

/// <summary>
/// Whether the cue list draws a speaker check. The export's <c>reviewed</c> column uses this same test.
/// </summary>
public sealed class SpeakerCheck
{
    private readonly IReadOnlyDictionary<string, SpeakerDecision> _byStart;
    private readonly Dictionary<string, SpeakerDecision> _byCueId;
    private readonly HashSet<string> _splitCueIds;
    private readonly HashSet<string> _insertCueIds;
    private readonly Dictionary<string, List<string>> _extraStarts;

    private SpeakerCheck(
        IReadOnlyDictionary<string, SpeakerDecision> byStart,
        Dictionary<string, SpeakerDecision> byCueId,
        HashSet<string> splitCueIds,
        HashSet<string> insertCueIds,
        Dictionary<string, List<string>> extraStarts)
    {
        _byStart = byStart;
        _byCueId = byCueId;
        _splitCueIds = splitCueIds;
        _insertCueIds = insertCueIds;
        _extraStarts = extraStarts;
    }

    public static SpeakerCheck Build(
        IReadOnlyList<PatchOp> ops,
        IReadOnlyDictionary<string, SpeakerDecision> decisions)
    {
        HashSet<string> splits = [with(StringComparer.Ordinal)];
        HashSet<string> inserts = [with(StringComparer.Ordinal)];
        Dictionary<string, List<string>> extra = [with(StringComparer.Ordinal)];
        foreach (var op in PatchCollapse.WithoutUndone(ops))
        {
            switch (op.Op)
            {
                case PatchOpKind.Split when op.Parts is { Count: > 0 } parts:
                    for (var index = 0; index < parts.Count; index++)
                    {
                        var id = parts[index].CueId
                            ?? (string.IsNullOrEmpty(op.CueId) ? null : index == 0 ? op.CueId : op.CueId + "." + index);
                        if (string.IsNullOrEmpty(id))
                        {
                            continue;
                        }

                        splits.Add(id);
                        Remember(extra, id, op.Start);
                    }

                    break;
                case PatchOpKind.Insert:
                    inserts.Add(string.IsNullOrEmpty(op.CueId) ? "insert:" + op.Start : op.CueId);
                    break;
                case PatchOpKind.Merge:
                    Remember(extra, op.CueId, op.WithStart);
                    break;
            }
        }

        Dictionary<string, SpeakerDecision> byCueId = [with(StringComparer.Ordinal)];
        foreach (var decision in decisions.Values)
        {
            RememberDecision(byCueId, decision.CueId, decision);
            if (decision.Parts is null)
            {
                continue;
            }

            foreach (var part in decision.Parts)
            {
                RememberDecision(byCueId, part.CueId, decision);
            }
        }

        return new SpeakerCheck(decisions, byCueId, splits, inserts, extra);
    }

    public bool Shows(EffectiveCue cue)
    {
        if (cue.Kind != CueKind.Speech)
        {
            return false;
        }

        if (Hit(cue.Identity) || Hit(cue.DisplayStart))
        {
            return true;
        }

        if (cue.CueId.Length > 0 && _byCueId.ContainsKey(cue.CueId))
        {
            return true;
        }

        if (cue.CueId.Length > 0 && _splitCueIds.Contains(cue.CueId))
        {
            return true;
        }

        if (cue.CueId.Length > 0
            && _insertCueIds.Contains(cue.CueId)
            && !string.IsNullOrWhiteSpace(cue.Name))
        {
            return true;
        }

        if (cue.CueId.Length > 0 && _extraStarts.TryGetValue(cue.CueId, out var starts))
        {
            foreach (var start in starts)
            {
                if (Hit(start))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool Hit(string? start) =>
        !string.IsNullOrWhiteSpace(start) && SpeakerDecisions.ForCue(_byStart, start) is not null;

    private static void Remember(Dictionary<string, List<string>> extra, string? cueId, string? start)
    {
        if (string.IsNullOrEmpty(cueId) || string.IsNullOrWhiteSpace(start))
        {
            return;
        }

        if (!extra.TryGetValue(cueId, out var starts))
        {
            starts = [];
            extra.Add(cueId, starts);
        }

        if (!starts.Contains(start, StringComparer.Ordinal))
        {
            starts.Add(start);
        }
    }

    private static void RememberDecision(
        Dictionary<string, SpeakerDecision> byCueId,
        string? cueId,
        SpeakerDecision decision)
    {
        if (!string.IsNullOrEmpty(cueId))
        {
            byCueId[cueId] = decision;
        }
    }
}
