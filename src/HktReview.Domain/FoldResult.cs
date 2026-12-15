namespace HktReview.Domain;

public sealed record FoldResult(
    IReadOnlyList<EffectiveCue> Cues,
    IReadOnlyList<string> Warnings,
    IReadOnlySet<string> SpentIdentities,
    int NextOrder,
    IReadOnlyList<EffectiveCue>? Deleted = null,
    IReadOnlyList<EffectiveCue>? Purged = null)
{
    public IReadOnlyList<EffectiveCue> DeletedCues => Deleted ?? [];

    /// <summary>Purged cues in the order they were purged. The last one is the newest.</summary>
    public IReadOnlyList<EffectiveCue> PurgedCues => Purged ?? [];
}
