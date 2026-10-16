using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// One append-only line of <c>review/speaker_decisions.jsonl</c>.
/// The latest line for a <see cref="CueStart"/> wins. See SPEC.md.
/// </summary>
public sealed record SpeakerDecision
{
    [JsonPropertyName("action")]
    public required SpeakerAction Action { get; init; }

    [JsonPropertyName("cue_start")]
    public required string CueStart { get; init; }

    [JsonPropertyName("cue_end")]
    public string? CueEnd { get; init; }

    /// <summary>Written on new lines. <see cref="LegacyName"/> is the old key.</summary>
    [JsonPropertyName("speaker")]
    public string? Speaker { get; init; }

    [JsonPropertyName("name")]
    public string? LegacyName { get; init; }

    [JsonIgnore]
    public string? Name => Speaker ?? LegacyName;

    [JsonPropertyName("hint_was")]
    public string? HintWas { get; init; }

    [JsonPropertyName("confidence_was")]
    public HintConfidence? ConfidenceWas { get; init; }

    [JsonPropertyName("solo_clean")]
    public bool? SoloClean { get; init; }

    [JsonPropertyName("parts")]
    public IReadOnlyList<SpeakerPart>? Parts { get; init; }

    [JsonPropertyName("at")]
    public string? At { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter<SpeakerAction>))]
public enum SpeakerAction
{
    [JsonStringEnumMemberName("confirm")]
    Confirm,

    [JsonStringEnumMemberName("fix")]
    Fix,

    [JsonStringEnumMemberName("unsure")]
    Unsure,

    [JsonStringEnumMemberName("split")]
    Split,
}

public sealed record SpeakerPart
{
    [JsonPropertyName("start")]
    public required string Start { get; init; }

    [JsonPropertyName("end")]
    public required string End { get; init; }

    [JsonPropertyName("speaker")]
    public string? Speaker { get; init; }

    [JsonPropertyName("name")]
    public string? LegacyName { get; init; }

    [JsonIgnore]
    public string Name => Speaker ?? LegacyName ?? "";

    [JsonPropertyName("solo_clean")]
    public bool SoloClean { get; init; }
}
