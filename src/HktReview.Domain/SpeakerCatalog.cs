namespace HktReview.Domain;

/// <summary>
/// Speaker picker entries. Full names are kept as separate rows, including
/// the Kokoha pair and the Yuka pair.
/// </summary>
public static class SpeakerCatalog
{
    public static readonly string[] MultiSpeaker = ["All", "Multiple", "Crowd"];

    public static readonly string[] Buckets = ["All", "Multiple", "Crowd", "Unknown"];

    public static bool IsMultiSpeaker(string? name) =>
        name is not null && MultiSpeaker.Contains(name.Trim(), StringComparer.Ordinal);

    /// <summary>
    /// Enrollment seeds are single named speakers. Multi-speaker tags, Unknown,
    /// and the untouched Member placeholder are never seeds.
    /// </summary>
    public static bool AllowsSeed(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmed = name.Trim();
        return !IsMultiSpeaker(trimmed) && trimmed is not ("Unknown" or "Member" or "Note");
    }

    public static IReadOnlyList<string> PickerEntries(ShowManifest? manifest, IEnumerable<string> cueNames)
    {
        var entries = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var trimmed = name.Trim();
            if (seen.Add(trimmed))
            {
                entries.Add(trimmed);
            }
        }

        if (manifest is not null)
        {
            foreach (var member in manifest.Members)
            {
                Add(member.Name);
            }

            foreach (var name in cueNames)
            {
                if (name.StartsWith("Guest:", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!InCast(manifest, name))
                {
                    Add(name);
                }
            }
        }
        else
        {
            foreach (var name in cueNames)
            {
                if (name is "Crowd" or "All" or "Multiple" or "Unknown" or "Member" or "Note")
                {
                    continue;
                }

                if (name.StartsWith("Guest:", StringComparison.Ordinal))
                {
                    continue;
                }

                Add(name);
            }
        }

        foreach (var bucket in Buckets)
        {
            Add(bucket);
        }

        return entries;
    }

    public static string? PairWarning(ShowManifest? manifest)
    {
        if (manifest is null)
        {
            return null;
        }

        var warnings = new List<string>();
        foreach (var pair in DistinctSpeakerPairs.All)
        {
            var present = manifest.Members
                .Where(member => pair.Speakers.Any(speaker => speaker.Japanese == member.Ja))
                .ToList();
            if (present.Count < 2)
            {
                continue;
            }

            var distinctNames = present.Select(member => member.Name).Distinct(StringComparer.Ordinal).Count();
            if (distinctNames < 2)
            {
                warnings.Add($"{pair.GivenName} pair shares one English name");
            }
        }

        return warnings.Count == 0 ? null : string.Join("; ", warnings) + ".";
    }

    /// <summary>
    /// The Guest box is the escape hatch. The stored name has no <c>Guest:</c> prefix.
    /// A value that already starts with <c>Guest:</c> is stripped.
    /// </summary>
    public static (string Name, bool Guest)? ParseGuest(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        var value = typed.Trim();
        if (value.StartsWith("Guest:", StringComparison.Ordinal))
        {
            value = value["Guest:".Length..].Trim();
        }

        return string.IsNullOrEmpty(value) ? null : (value, true);
    }

    public static bool InCast(ShowManifest? manifest, string? name)
    {
        if (manifest is null || string.IsNullOrWhiteSpace(name))
        {
            return true;
        }

        var trimmed = name.Trim();
        if (trimmed is "All" or "Multiple" or "Crowd" or "Unknown" or "Member" or "Note")
        {
            return true;
        }

        return manifest.Members.Any(member => member.Name == trimmed);
    }
}
