namespace HktReview.Domain;

public static class HintJoin
{
    public static HintJoinResult Index(IReadOnlyList<SpeakerHint> hints, IReadOnlyList<EffectiveCue> cues)
    {
        Dictionary<string, SpeakerHint> map = [with(StringComparer.Ordinal)];
        var duplicates = 0;
        var unreadable = 0;
        foreach (var hint in hints)
        {
            if (!AssClock.TryParse(hint.Start, out var centiseconds))
            {
                unreadable++;
                continue;
            }

            var key = AssClock.Format(centiseconds);
            if (!map.TryAdd(key, hint))
            {
                duplicates++;
            }
        }

        HashSet<string> used = [with(StringComparer.Ordinal)];
        foreach (var cue in cues)
        {
            if (AssClock.TryParse(cue.Identity, out var centiseconds))
            {
                used.Add(AssClock.Format(centiseconds));
            }
        }

        var unmatched = map.Keys.Count(key => !used.Contains(key));
        return new HintJoinResult(map, duplicates, unmatched + unreadable);
    }

    public static SpeakerHint? ForCue(IReadOnlyDictionary<string, SpeakerHint> byCanonicalStart, EffectiveCue cue)
    {
        if (!AssClock.TryParse(cue.Identity, out var centiseconds))
        {
            return null;
        }

        byCanonicalStart.TryGetValue(AssClock.Format(centiseconds), out var hint);
        return hint;
    }
}

public sealed record HintJoinResult(
    IReadOnlyDictionary<string, SpeakerHint> ByCanonicalStart,
    int DuplicateCount,
    int UnmatchedCount);
