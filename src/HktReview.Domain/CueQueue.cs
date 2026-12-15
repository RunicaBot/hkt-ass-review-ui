namespace HktReview.Domain;

/// <summary>
/// Which cues the list shows. Spot-check is a seeded sample so the same show
/// always yields the same high-confidence lines.
/// </summary>
public enum CueQueueMode
{
    All,
    High,
    Medium,
    Unsure,
    SpotCheck,
    Deleted,
}

public static class CueQueue
{
    public const int SpotCheckSize = 15;

    public static IReadOnlyList<int> VisibleIndexes(
        IReadOnlyList<EffectiveCue> cues,
        Func<EffectiveCue, SpeakerHint?> hintFor,
        CueQueueMode mode,
        string seedKey)
    {
        if (mode == CueQueueMode.All)
        {
            return Enumerable.Range(0, cues.Count).ToArray();
        }

        var wanted = mode switch
        {
            CueQueueMode.Unsure => HintConfidence.Unsure,
            CueQueueMode.Medium => HintConfidence.Medium,
            _ => HintConfidence.High,
        };
        var matched = new List<int>();
        for (var i = 0; i < cues.Count; i++)
        {
            var hint = hintFor(cues[i]);
            if (hint is not null && hint.Confidence == wanted)
            {
                matched.Add(i);
            }
        }

        // High and Medium show every matching line. Only Spot-check samples.
        if (mode != CueQueueMode.SpotCheck || matched.Count <= SpotCheckSize)
        {
            return matched;
        }

        return Sample(matched, SpotCheckSize, StableSeed(seedKey + "|high|" + SpotCheckSize));
    }

    public static int StableSeed(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var b in System.Text.Encoding.UTF8.GetBytes(text))
            {
                hash ^= b;
                hash *= 16777619;
            }

            return (int)hash;
        }
    }

    private static IReadOnlyList<int> Sample(List<int> indexes, int count, int seed)
    {
        var copy = indexes.ToList();
        var random = new Random(seed);
        for (var i = copy.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }

        return copy.Take(count).OrderBy(index => index).ToArray();
    }
}
