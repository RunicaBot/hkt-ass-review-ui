using HktReview.Domain;

namespace HktReview.IO;

public sealed class SpeakerDecisionLog : ISpeakerDecisionLog
{
    public IReadOnlyList<SpeakerDecision> Read(string showDirectory)
    {
        var path = Path.Combine(showDirectory, ShowPaths.SpeakerDecisions);
        return JsonlLog.Read<SpeakerDecision>(path);
    }

    public void Append(string showDirectory, SpeakerDecision decision)
    {
        var path = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerDecisions));
        JsonlLog.Append(path, decision);
    }
}
