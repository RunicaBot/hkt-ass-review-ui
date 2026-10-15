namespace HktReview.Domain;

/// <summary>
/// People who share a given name. The picker, hint column, and decision log
/// keep every full name. They must not collapse a pair into one row.
/// <see cref="ShowMember.Name"/> from <c>show.json</c> is the string that is
/// written; <see cref="DistinctSpeaker.OfficialEnglish"/> is the expected
/// spelling when the pack follows official given-name family-name order.
/// </summary>
public sealed record DistinctSpeaker(string Japanese, string OfficialEnglish);

public sealed record DistinctSpeakerPair(string GivenName, IReadOnlyList<DistinctSpeaker> Speakers);

public static class DistinctSpeakerPairs
{
    public static readonly DistinctSpeakerPair Kokoha = new(
        "Kokoha",
        [
            new DistinctSpeaker("江口心々華", "Kokoha Eguchi"),
            new DistinctSpeaker("藤野心葉", "Kokoha Fujino"),
        ]);

    public static readonly DistinctSpeakerPair Yuka = new(
        "Yuka",
        [
            new DistinctSpeaker("秋吉優花", "Yuka Akiyoshi"),
            new DistinctSpeaker("江浦優香", "Yuka Eura"),
        ]);

    public static IReadOnlyList<DistinctSpeakerPair> All { get; } = [Kokoha, Yuka];
}
