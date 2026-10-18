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
    string Notes = "")
{
    public string? OldStart => WasRetimed ? Identity : null;

    public bool NameMissing => string.IsNullOrWhiteSpace(Name);

    public double DisplayStartSeconds => AssClock.ToSeconds(DisplayStart);

    public double DisplayEndSeconds => AssClock.ToSeconds(DisplayEnd);
}
