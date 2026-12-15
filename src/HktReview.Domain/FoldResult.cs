namespace HktReview.Domain;

public sealed record FoldResult(
    IReadOnlyList<EffectiveCue> Cues,
    IReadOnlyList<string> Warnings,
    IReadOnlySet<string> SpentIdentities,
    int NextOrder,
    IReadOnlyList<EffectiveCue>? Deleted = null)
{
    public IReadOnlyList<EffectiveCue> DeletedCues => Deleted ?? [];
}
