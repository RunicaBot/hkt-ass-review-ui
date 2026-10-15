using HktReview.Domain;

namespace HktReview.IO;

public sealed class SubtitlePatchLog : ISubtitlePatchLog
{
    public IReadOnlyList<PatchOp> Read(string showDirectory)
    {
        var path = Path.Combine(showDirectory, ShowPaths.SubtitlePatch);
        return JsonlLog.Read<PatchOp>(path);
    }

    public void Append(string showDirectory, PatchOp op)
    {
        var path = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SubtitlePatch));
        JsonlLog.Append(path, op);
    }
}
