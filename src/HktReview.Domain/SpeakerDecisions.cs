namespace HktReview.Domain;

public static class SpeakerDecisions
{
    public static IReadOnlyDictionary<string, SpeakerDecision> LatestByCue(IReadOnlyList<SpeakerDecision> lines)
    {
        Dictionary<string, SpeakerDecision> map = [with(StringComparer.Ordinal)];
        foreach (var line in lines)
        {
            map[line.CueStart] = line;
        }

        return map;
    }

    public static SpeakerDecision? ForCue(IReadOnlyDictionary<string, SpeakerDecision> latest, string identity)
    {
        if (latest.TryGetValue(identity, out var exact))
        {
            return exact;
        }

        SpeakerDecision? found = null;
        var matches = 0;
        foreach (var (key, decision) in latest)
        {
            if (!AssClock.SameInstant(key, identity))
            {
                continue;
            }

            found = decision;
            matches++;
        }

        return matches == 1 ? found : null;
    }

    /// <summary>
    /// The decision for this cue. A cue id match wins, including a split part's id,
    /// so a retime of the displayed start does not hide the decision.
    /// </summary>
    public static SpeakerDecision? ForLine(IReadOnlyDictionary<string, SpeakerDecision> latest, EffectiveCue cue)
    {
        if (cue.CueId.Length > 0)
        {
            SpeakerDecision? byId = null;
            foreach (var decision in latest.Values)
            {
                if (string.Equals(decision.CueId, cue.CueId, StringComparison.Ordinal)
                    || (decision.Parts?.Any(part => string.Equals(part.CueId, cue.CueId, StringComparison.Ordinal)) ?? false))
                {
                    byId = decision;
                }
            }

            if (byId is not null)
            {
                return byId;
            }
        }

        return ForCue(latest, cue.Identity);
    }

    public static SpeakerPart? PartFor(SpeakerDecision decision, EffectiveCue cue)
    {
        if (decision.Parts is not { Count: > 0 } parts)
        {
            return null;
        }

        var byId = parts.FirstOrDefault(part =>
            !string.IsNullOrEmpty(part.CueId) && string.Equals(part.CueId, cue.CueId, StringComparison.Ordinal));
        if (byId is not null)
        {
            return byId;
        }

        return parts.FirstOrDefault(part =>
            AssClock.SameInstant(part.Start, cue.Identity) || AssClock.SameInstant(part.Start, cue.DisplayStart));
    }

    public static bool SoloFor(SpeakerDecision? decision, EffectiveCue cue)
    {
        if (decision is null)
        {
            return false;
        }

        if (decision.Action is SplitSpeaker)
        {
            return PartFor(decision, cue)?.SoloClean == true;
        }

        return decision.SoloClean;
    }
}
