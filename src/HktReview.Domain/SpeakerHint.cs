using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// One row of <c>diarization/speaker_hints.tsv</c> or its JSON twin.
/// Joined to a cue by Start. See SPEC.md.
/// </summary>
public sealed record SpeakerHint
{
    [JsonPropertyName("start")]
    public required string Start { get; init; }

    [JsonPropertyName("end")]
    public required string End { get; init; }

    [JsonPropertyName("segment")]
    [JsonConverter(typeof(JsonFlexibleStringConverter))]
    public required string Segment { get; init; }

    [JsonPropertyName("current_tag")]
    public required string CurrentTag { get; init; }

    [JsonPropertyName("ja_text")]
    public required string JaText { get; init; }

    [JsonPropertyName("hint_name")]
    public required string HintName { get; init; }

    [JsonPropertyName("confidence")]
    public required HintConfidence Confidence { get; init; }

    [JsonPropertyName("top_cos")]
    public double? TopCos { get; init; }

    [JsonPropertyName("margin")]
    public double? Margin { get; init; }

    [JsonPropertyName("runner_up")]
    public string? RunnerUp { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter<HintConfidence>))]
public enum HintConfidence
{
    [JsonStringEnumMemberName("high")]
    High,

    [JsonStringEnumMemberName("medium")]
    Medium,

    [JsonStringEnumMemberName("unsure")]
    Unsure,
}
