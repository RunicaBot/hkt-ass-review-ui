using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// One line of <c>review_decisions.jsonl</c>. Wire names are snake_case.
/// <see cref="Start"/> is the original ASS Start. A retimed cue also carries
/// <see cref="OldStart"/>. This record is the write contract; nothing in this
/// skeleton serializes it yet. See SPEC.md.
/// </summary>
public sealed record PatchOp
{
    [JsonPropertyName("op")]
    public required PatchOpKind Op { get; init; }

    [JsonPropertyName("start")]
    public required string Start { get; init; }

    [JsonPropertyName("old_start")]
    public string? OldStart { get; init; }

    [JsonPropertyName("new_start")]
    public string? NewStart { get; init; }

    [JsonPropertyName("new_end")]
    public string? NewEnd { get; init; }

    [JsonPropertyName("with_start")]
    public string? WithStart { get; init; }

    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("style")]
    public string? Style { get; init; }

    [JsonPropertyName("layer")]
    public int? Layer { get; init; }

    [JsonPropertyName("margin_l")]
    public int? MarginL { get; init; }

    [JsonPropertyName("margin_r")]
    public int? MarginR { get; init; }

    [JsonPropertyName("margin_v")]
    public int? MarginV { get; init; }

    [JsonPropertyName("effect")]
    public string? Effect { get; init; }

    [JsonPropertyName("parts")]
    public IReadOnlyList<PatchPart>? Parts { get; init; }

    [JsonPropertyName("at")]
    public string? At { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter<PatchOpKind>))]
public enum PatchOpKind
{
    [JsonStringEnumMemberName("retime")]
    Retime,

    [JsonStringEnumMemberName("merge")]
    Merge,

    [JsonStringEnumMemberName("split")]
    Split,

    [JsonStringEnumMemberName("delete")]
    Delete,

    [JsonStringEnumMemberName("set_text")]
    SetText,

    [JsonStringEnumMemberName("set_speaker")]
    SetSpeaker,

    [JsonStringEnumMemberName("insert")]
    Insert,
}

/// <summary>
/// One piece of a <c>split</c> patch op. Part 0 keeps the parent cue identity.
/// </summary>
public sealed record PatchPart
{
    [JsonPropertyName("start")]
    public required string Start { get; init; }

    [JsonPropertyName("end")]
    public required string End { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("style")]
    public string? Style { get; init; }

    [JsonPropertyName("layer")]
    public int? Layer { get; init; }

    [JsonPropertyName("margin_l")]
    public int? MarginL { get; init; }

    [JsonPropertyName("margin_r")]
    public int? MarginR { get; init; }

    [JsonPropertyName("margin_v")]
    public int? MarginV { get; init; }

    [JsonPropertyName("effect")]
    public string? Effect { get; init; }
}
