namespace HktReview.Domain;

/// <summary>
/// Values stamped on the first line of <c>review/speaker_decisions.jsonl</c>.
/// </summary>
public sealed record SpeakerExportContext
{
    public string? ShowId { get; init; }

    public string? HintsFile { get; init; }

    public string? HintsSha256 { get; init; }

    public IReadOnlyList<string>? CueOrder { get; init; }
}
