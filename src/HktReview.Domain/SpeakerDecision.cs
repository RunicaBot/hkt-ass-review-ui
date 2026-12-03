using System.Text.Json;
using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// One speaker decision. The canonical file keeps the latest line per cue.
/// See SPEC.md.
/// </summary>
public sealed record SpeakerDecision
{
    [JsonPropertyName("action")]
    [JsonConverter(typeof(SpeakerActionJsonConverter))]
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

public readonly record struct ConfirmSpeaker;

public readonly record struct FixedSpeaker;

public readonly record struct UnsureSpeaker;

public readonly record struct SplitSpeaker;

/// <summary>
/// Speaker decision kind. <c>speaker_decisions.jsonl</c> still stores
/// <c>confirm</c>, <c>fix</c>, <c>unsure</c>, or <c>split</c>.
/// </summary>
public union SpeakerAction(ConfirmSpeaker, FixedSpeaker, UnsureSpeaker, SplitSpeaker);

public sealed class SpeakerActionJsonConverter : JsonConverter<SpeakerAction>
{
    public override SpeakerAction Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Speaker action must be a string.");
        }

        return reader.GetString() switch
        {
            "confirm" => new ConfirmSpeaker(),
            "fix" => new FixedSpeaker(),
            "unsure" => new UnsureSpeaker(),
            "split" => new SplitSpeaker(),
            var other => throw new JsonException($"Unknown speaker action '{other}'."),
        };
    }

    public override void Write(Utf8JsonWriter writer, SpeakerAction value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            ConfirmSpeaker => "confirm",
            FixedSpeaker => "fix",
            UnsureSpeaker => "unsure",
            SplitSpeaker => "split",
        });
    }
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
