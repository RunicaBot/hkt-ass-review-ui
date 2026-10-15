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

    void Append(string showDirectory, PatchOp op);
}

/// <summary>
/// Loads speaker hints. Prefers the JSON twin when it parses; otherwise the TSV.
/// A missing hints directory returns an empty list.
/// </summary>
public interface ISpeakerHintSource
{
    IReadOnlyList<SpeakerHint> Load(string showDirectory);
}

/// <summary>
/// Appends one speaker decision to <see cref="ShowPaths.SpeakerDecisions"/>.
/// Creates <c>review/</c> on first append. Earlier lines stay on disk.
/// </summary>
public interface ISpeakerDecisionLog
{
    IReadOnlyList<SpeakerDecision> Read(string showDirectory);

    void Append(string showDirectory, SpeakerDecision decision);
}
