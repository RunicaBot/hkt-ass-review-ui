using HktReview.Domain;

namespace HktReview.IO;

/// <summary>Reads <c>show.json</c>. Does not create or modify the pack.</summary>
public interface IShowManifestReader
{
    ShowManifest Read(string showDirectory);
}

/// <summary>
/// Reads ASS Dialogue lines. The implementation leaves the file byte-for-byte
/// unchanged. Text after the ninth comma is the Text field.
/// </summary>
public interface IAssDialogueReader
{
    IReadOnlyList<AssCue> Read(string assPath);
}

/// <summary>
/// Appends one subtitle decision to <see cref="ShowPaths.SubtitlePatch"/>.
/// Creates the file on first append. Does not rewrite earlier lines and does
/// not open the ASS for writing.
/// </summary>
public interface ISubtitlePatchLog
{
    IReadOnlyList<PatchOp> Read(string showDirectory);

    ExportHeader? ReadHeader(string showDirectory);

    void Append(string showDirectory, PatchOp op, ExportContext? context = null);
}

/// <summary>
/// Loads speaker hints. Prefers the JSON twin when it parses; otherwise the TSV.
/// A missing hints directory returns an empty list.
/// </summary>
public interface ISpeakerHintSource
{
    IReadOnlyList<SpeakerHint> Load(string showDirectory);

    /// <summary>Pack-relative path of the hints file that <see cref="Load"/> used, or null.</summary>
    string? LoadedRelativePath(string showDirectory);
}

/// <summary>
/// Writes the canonical speaker export at <see cref="ShowPaths.SpeakerDecisions"/>
/// and appends the raw line to <see cref="ShowPaths.SpeakerHistory"/>.
/// </summary>
public interface ISpeakerDecisionLog
{
    IReadOnlyList<SpeakerDecision> Read(string showDirectory);

    ExportHeader? ReadHeader(string showDirectory);

    void Append(string showDirectory, SpeakerDecision decision, ExportContext? context = null);

    /// <summary>
    /// Canonical file lines for the latest decision per cue. The background writer uses this
    /// instead of rereading the history on every click.
    /// </summary>
    IReadOnlyList<string> CanonicalLines(IReadOnlyList<SpeakerDecision> latestInWriteOrder, ExportContext context);

    /// <summary>
    /// Appends a <c>delete_note</c> audit line and rewrites the canonical decision without <c>note</c>.
    /// </summary>
    void AppendNoteDeletion(string showDirectory, SpeakerDecision decision, ExportContext? context = null);

    /// <summary>
    /// Rewrites the canonical speaker file from <paramref name="latestInWriteOrder"/>,
    /// leaving out a decision for a cue that is currently purged.
    /// </summary>
    void ReplaceCanonical(string showDirectory, IReadOnlyList<SpeakerDecision> latestInWriteOrder, ExportContext? context = null);
}
