using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// One speaker decision. The canonical file keeps the latest line per cue.
/// See SPEC.md.
/// </summary>
public sealed record SpeakerDecision
{
    [JsonPropertyName("action")]
    public required SpeakerAction Action { get; init; }

    [JsonPropertyName("cue_start")]
    public required string CueStart { get; init; }

    [JsonPropertyName("cue_id")]
    public string? CueId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("cue_end")]
    public string? CueEnd { get; init; }

    /// <summary>Canonical English full name. <see cref="LegacyName"/> is the old key.</summary>
    [JsonPropertyName("speaker")]
    public string? Speaker { get; init; }

    [JsonPropertyName("speaker_display")]
    public string? SpeakerDisplay { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("guest")]
    public bool Guest { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("off_cast")]
    public bool OffCast { get; init; }

    [JsonPropertyName("name")]
    public string? LegacyName { get; init; }

    [JsonIgnore]
    public string? Name => Speaker ?? LegacyName;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("hint_was")]
    public string? HintWas { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("confidence_was")]
    public HintConfidence? ConfidenceWas { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("solo_clean")]
    public bool SoloClean { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("text_mismatch")]
    public bool TextMismatch { get; init; }

    [JsonPropertyName("note")]
    public string? Note { get; init; }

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

    [JsonPropertyName("speaker_display")]
    public string? SpeakerDisplay { get; init; }

    [JsonPropertyName("cue_id")]
    public string? CueId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("guest")]
    public bool Guest { get; init; }

    [JsonPropertyName("name")]
    public string? LegacyName { get; init; }

    [JsonIgnore]
    public string Name => Speaker ?? LegacyName ?? "";

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    [JsonPropertyName("solo_clean")]
    public bool SoloClean { get; init; }
}

/// <summary>
/// History-only line in <c>speaker_decisions.history.jsonl</c>. The canonical
/// file keeps the decision and omits <c>note</c>.
/// </summary>
public sealed record SpeakerNoteDeletion
{
    [JsonPropertyName("record")]
    public string Record { get; init; } = "delete_note";

    [JsonPropertyName("cue_start")]
    public required string CueStart { get; init; }

    [JsonPropertyName("cue_id")]
    public string? CueId { get; init; }

    [JsonPropertyName("note")]
    public string? Note { get; init; }

    [JsonPropertyName("at")]
    public string? At { get; init; }
}
