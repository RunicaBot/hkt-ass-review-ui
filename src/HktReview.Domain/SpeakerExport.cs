using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// One metadata record. It is the first line of both
/// <c>review/speaker_decisions.jsonl</c> and <c>review_decisions.jsonl</c>.
/// </summary>
public sealed record ExportHeader
{
    [JsonPropertyName("record")]
    public string Record { get; init; } = "header";

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("show_id")]
    public string? ShowId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("ass_file")]
    public string? AssFile { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("ass_sha256")]
    public string? AssSha256 { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("hints_file")]
    public string? HintsFile { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("hints_sha256")]
    public string? HintsSha256 { get; init; }
}

/// <summary>Values stamped into <see cref="ExportHeader"/> when a log is rewritten.</summary>
public sealed record ExportContext
{
    public string? ShowId { get; init; }

    public string? AssFile { get; init; }

    public string? AssSha256 { get; init; }

    public string? HintsFile { get; init; }

    public string? HintsSha256 { get; init; }

    public IReadOnlyList<string>? CueOrder { get; init; }

    public ExportHeader Header() => new()
    {
        ShowId = ShowId,
        AssFile = AssFile,
        AssSha256 = AssSha256,
        HintsFile = HintsFile,
        HintsSha256 = HintsSha256,
    };
}
