using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// One line of <c>review_decisions.jsonl</c>. Wire names are snake_case.
/// <see cref="Start"/> is the original ASS Start. A retimed cue also carries
/// <see cref="OldStart"/>. See SPEC.md.
/// </summary>
public sealed record PatchOp
{
    [JsonPropertyName("op")]
    public required PatchOpKind Op { get; init; }

    [JsonPropertyName("start")]
    public required string Start { get; init; }

    /// <summary>Original dialogue index, or <c>insert:…</c> / <c>parent.1</c> for cues the ASS did not have.</summary>
    [JsonPropertyName("cue_id")]
    public string? CueId { get; init; }

    [JsonPropertyName("old_start")]
    public string? OldStart { get; init; }

    [JsonPropertyName("new_start")]
    public string? NewStart { get; init; }

    [JsonPropertyName("new_end")]
    public string? NewEnd { get; init; }

    [JsonPropertyName("with_start")]
    public string? WithStart { get; init; }

    [JsonPropertyName("with_cue_id")]
    public string? WithCueId { get; init; }

    /// <summary>On a merge, the survivor text only. The absorbed line is <see cref="AbsorbedText"/>.</summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("absorbed_text")]
    public string? AbsorbedText { get; init; }

    /// <summary><c>drop</c> on a merge: the absorbed cue is removed and its text is not written into the ASS.</summary>
    [JsonPropertyName("absorbed_action")]
    public string? AbsorbedAction { get; init; }

    [JsonPropertyName("comment")]
    public string? Comment { get; init; }

    /// <summary>On <c>delete_note</c>, which line note to remove. Zero is the first note on that cue.</summary>
    [JsonPropertyName("note_index")]
    public int? NoteIndex { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("guest")]
    public bool? Guest { get; init; }

    [JsonPropertyName("off_cast")]
    public bool? OffCast { get; init; }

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

    [JsonStringEnumMemberName("note")]
    Note,

    [JsonStringEnumMemberName("delete_note")]
    DeleteNote,

    [JsonStringEnumMemberName("undo_merge")]
    UndoMerge,

    [JsonStringEnumMemberName("undo_delete")]
    UndoDelete,

    /// <summary>Restores one deleted cue, matched by cue id or start. Unlike <see cref="UndoDelete"/>, it does not pop the latest delete.</summary>
    [JsonStringEnumMemberName("undelete")]
    Undelete,

    /// <summary>
    /// Drops a deleted cue from the review. History keeps the op.
    /// The canonical file drops an insert entirely and keeps a bare <c>delete</c> for an original cue.
    /// </summary>
    [JsonStringEnumMemberName("purge")]
    Purge,

    /// <summary>Cancels the latest <see cref="Purge"/> still in the log. The cue comes back deleted.</summary>
    [JsonStringEnumMemberName("undo_purge")]
    UndoPurge,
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

    [JsonPropertyName("cue_id")]
    public string? CueId { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("guest")]
    public bool? Guest { get; init; }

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
