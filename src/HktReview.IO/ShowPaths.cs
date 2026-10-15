namespace HktReview.IO;

/// <summary>
/// Paths relative to the show workdir (the unpacked feedback pack).
/// The ASS path itself comes from <c>show.json</c> and is read-only.
/// </summary>
public static class ShowPaths
{
    public const string Manifest = "show.json";

    public const string SubtitlePatch = "review_decisions.jsonl";

    public const string HintDirectory = "diarization";

    public const string HintTsv = "diarization/speaker_hints.tsv";

    public const string HintJson = "diarization/speaker_hints.json";

    public const string ReviewDirectory = "review";

    public const string SpeakerDecisions = "review/speaker_decisions.jsonl";
}
