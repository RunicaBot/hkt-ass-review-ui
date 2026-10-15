using HktReview.Domain;

namespace HktReview.IO;

internal static class PlanningStub
{
    public const string Message =
        "Planning stub. See SPEC.md. This build does not read or write show files.";
}

public sealed class ShowManifestReader : IShowManifestReader
{
    public ShowManifest Read(string showDirectory) =>
        throw new NotImplementedException(PlanningStub.Message);
}

public sealed class AssDialogueReader : IAssDialogueReader
{
    public IReadOnlyList<AssCue> Read(string assPath) =>
        throw new NotImplementedException(PlanningStub.Message);
}

public sealed class SubtitlePatchLog : ISubtitlePatchLog
{
    public void Append(string showDirectory, PatchOp op) =>
        throw new NotImplementedException(PlanningStub.Message);
}

public sealed class SpeakerHintSource : ISpeakerHintSource
{
    public IReadOnlyList<SpeakerHint> Load(string showDirectory) =>
        throw new NotImplementedException(PlanningStub.Message);
}

public sealed class SpeakerDecisionLog : ISpeakerDecisionLog
{
    public void Append(string showDirectory, SpeakerDecision decision) =>
        throw new NotImplementedException(PlanningStub.Message);
}
