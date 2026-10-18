namespace HktReview.Domain;

/// <summary>
/// Drops superseded subtitle ops. The last <c>retime</c>, <c>set_text</c>, and
/// <c>set_speaker</c> for a cue remain. Notes stay. Structural ops stay.
/// </summary>
public static class PatchCollapse
{
    public static IReadOnlyList<PatchOp> Latest(IReadOnlyList<PatchOp> ops)
    {
        var cueIdByStart = new Dictionary<string, string>(StringComparer.Ordinal);
        var ambiguousStarts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var op in ops)
        {
            if (string.IsNullOrEmpty(op.CueId))
            {
                continue;
            }

            if (cueIdByStart.TryGetValue(op.Start, out var known) && known != op.CueId)
            {
                ambiguousStarts.Add(op.Start);
            }
            else
            {
                cueIdByStart[op.Start] = op.CueId;
            }
        }

        var dropped = new HashSet<int>();
        var latest = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < ops.Count; index++)
        {
            var op = ops[index];
            if (op.Op is PatchOpKind.Note or PatchOpKind.Merge or PatchOpKind.Split or PatchOpKind.Insert or PatchOpKind.Delete)
            {
                continue;
            }

            var cueKey = op.CueId;
            if (string.IsNullOrEmpty(cueKey)
                && !ambiguousStarts.Contains(op.Start)
                && cueIdByStart.TryGetValue(op.Start, out var mapped))
            {
                cueKey = mapped;
            }

            var key = (string.IsNullOrEmpty(cueKey) ? op.Start : cueKey) + "\n" + op.Op;
            if (latest.TryGetValue(key, out var previous))
            {
                dropped.Add(previous);
            }

            latest[key] = index;
        }

        var kept = new List<PatchOp>(ops.Count - dropped.Count);
        for (var index = 0; index < ops.Count; index++)
        {
            if (!dropped.Contains(index))
            {
                kept.Add(ops[index]);
            }
        }

        return kept;
    }
}
