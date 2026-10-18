namespace HktReview.Domain;

/// <summary>
/// Canonical speaker string for the export, plus the nickname shown in the picker.
/// </summary>
public readonly record struct SpeakerLabel(string Speaker, string? Display, bool Guest = false);

/// <summary>
/// Resolves a hint, nickname, or given name to <c>members[].name</c>.
/// An ambiguous nickname such as Kokoha is left unchanged.
/// </summary>
public static class SpeakerNames
{
    public static SpeakerLabel Resolve(ShowManifest? manifest, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new SpeakerLabel("", null);
        }

        var trimmed = raw.Trim();
        var guest = false;
        if (trimmed.StartsWith("Guest:", StringComparison.Ordinal))
        {
            guest = true;
            trimmed = trimmed["Guest:".Length..].Trim();
        }

        var label = ResolveBare(manifest, trimmed);
        return guest ? label with { Guest = true } : label;
    }

    private static SpeakerLabel ResolveBare(ShowManifest? manifest, string trimmed)
    {
        if (manifest is null || IsFixed(trimmed))
        {
            return new SpeakerLabel(trimmed, null);
        }

        var exact = manifest.Members.Where(member => member.Name == trimmed).ToList();
        if (exact.Count == 1)
        {
            return LabelFor(exact[0]);
        }

        if (exact.Count > 1)
        {
            return new SpeakerLabel(trimmed, null);
        }

        var nick = manifest.Members.Where(member => Nickname(member) == trimmed).ToList();
        if (nick.Count == 1)
        {
            return LabelFor(nick[0]);
        }

        if (nick.Count > 1)
        {
            return new SpeakerLabel(trimmed, null);
        }

        var given = manifest.Members.Where(member => GivenName(member.Name) == trimmed).ToList();
        if (given.Count == 1)
        {
            return LabelFor(given[0]);
        }

        return new SpeakerLabel(trimmed, null);
    }

    /// <summary>
    /// Button text for a stored full name. Ambiguous nicknames stay off the button.
    /// </summary>
    public static IReadOnlyDictionary<string, string> PickerLabels(ShowManifest? manifest)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (manifest is null)
        {
            return labels;
        }

        foreach (var member in manifest.Members)
        {
            var nick = Nickname(member);
            if (nick is null || nick == member.Name)
            {
                continue;
            }

            var collisions = manifest.Members.Count(other =>
                Nickname(other) == nick || GivenName(other.Name) == nick);
            if (collisions == 1)
            {
                labels[member.Name] = nick;
            }
        }

        return labels;
    }

    private static SpeakerLabel LabelFor(ShowMember member)
    {
        var nick = Nickname(member);
        return nick is null || nick == member.Name
            ? new SpeakerLabel(member.Name, null)
            : new SpeakerLabel(member.Name, nick);
    }

    private static string? Nickname(ShowMember member)
    {
        var nick = member.Nickname?.Trim();
        return string.IsNullOrEmpty(nick) ? null : nick;
    }

    public static string GivenName(string name)
    {
        var token = name.Trim().Split(' ', 2)[0];
        var paren = token.IndexOf('(');
        return paren > 0 ? token[..paren].Trim() : token;
    }

    private static bool IsFixed(string name) =>
        name is "All" or "Multiple" or "Crowd" or "Unknown" or "Member" or "Note"
        || name.StartsWith("Guest:", StringComparison.Ordinal);
}
