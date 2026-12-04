namespace HktReview.IO;

/// <summary>
/// Paths relative to the show workdir (the unpacked feedback pack).
/// The ASS path itself comes from <c>show.json</c> and is read-only.
/// </summary>
public static class ShowPaths
{
    public const string Manifest = "show.json";

    public const string SubtitlePatch = "review/review_decisions.jsonl";

    /// <summary>Append-only raw subtitle ops. Not the file Subtitleist should apply.</summary>
    public const string SubtitleHistory = "review/review_decisions.history.jsonl";

    /// <summary>Older packs wrote the subtitle files next to the ASS. Read once, then move them into <c>review/</c>.</summary>
    public const string LegacySubtitlePatch = "review_decisions.jsonl";

    public const string LegacySubtitleHistory = "review_decisions.history.jsonl";

    public const string HintDirectory = "diarization";

    public const string HintFileNameTsv = "speaker_hints.tsv";

    public const string HintFileNameJson = "speaker_hints.json";

    public const string HintTsv = "diarization/speaker_hints.tsv";

    public const string HintJson = "diarization/speaker_hints.json";

    public const string ReviewDirectory = "review";

    public const string SpeakerDecisions = "review/speaker_decisions.jsonl";

    /// <summary>Append-only raw speaker log. Not the file Diarizer should join.</summary>
    public const string SpeakerHistory = "review/speaker_decisions.history.jsonl";

    /// <summary>Rotating LibVLC and transport trace. Not an apply file.</summary>
    public const string PlayerTrace = "review/player_trace.log";

    /// <summary>Cue ids the reviewer selected. Not an apply file.</summary>
    public const string ReviewViews = "review/review_views.jsonl";

    public const string ReviewSummary = "review/review_summary.json";

    public const string ReviewLines = "review/review_lines.tsv";
}
