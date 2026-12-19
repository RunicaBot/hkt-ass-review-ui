namespace HktReview.Domain;

/// <summary>
/// One cue after the subtitle patch has been folded in memory.
/// <see cref="Identity"/> is the original Start and does not move.
/// </summary>
public sealed record EffectiveCue(
    string Identity,
    int Order,
    int SubOrder,
    int Layer,
    string DisplayStart,
    string DisplayEnd,
    string Style,
    string Name,
    int MarginL,
    int MarginR,
    int MarginV,
    string Effect,
    string Text,
    CueKind Kind,
    bool WasRetimed,
    string CueId = "",
    bool Guest = false,
    string Notes = "",
    IReadOnlyList<string>? LineNoteList = null,
    string SourceEnd = "",
    bool Deleted = false)
{
    /// <summary>Line notes in order. A note is one string; the joined <see cref="Notes"/> uses newlines only as separators.</summary>
    public IReadOnlyList<string> LineNotes =>
        LineNoteList ?? (string.IsNullOrEmpty(Notes) ? [] : Notes.Split('\n'));

    public string? OldStart => WasRetimed ? Identity : null;

    /// <summary>End from the ASS line, or the end this cue was created with.</summary>
    public string OriginalEnd => string.IsNullOrEmpty(SourceEnd) ? DisplayEnd : SourceEnd;

    public bool NameMissing => string.IsNullOrWhiteSpace(Name);

    public double DisplayStartSeconds => AssClock.ToSeconds(DisplayStart);

    public double DisplayEndSeconds => AssClock.ToSeconds(DisplayEnd);
}
