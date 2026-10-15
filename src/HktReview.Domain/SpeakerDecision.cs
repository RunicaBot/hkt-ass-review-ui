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

    [JsonPropertyName("name")]
    public string? Name { get; init; }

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

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("solo_clean")]
    public bool SoloClean { get; init; }
}
