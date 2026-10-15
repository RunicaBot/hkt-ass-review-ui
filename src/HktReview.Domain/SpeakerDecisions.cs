namespace HktReview.Domain;

public static class SpeakerDecisions
{
    public static IReadOnlyDictionary<string, SpeakerDecision> LatestByCue(IReadOnlyList<SpeakerDecision> lines)
    {
        var map = new Dictionary<string, SpeakerDecision>(StringComparer.Ordinal);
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
}
