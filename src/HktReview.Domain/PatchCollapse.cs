namespace HktReview.Domain;

/// <summary>
/// Drops superseded subtitle ops. The last <c>retime</c>, <c>set_text</c>, and
/// <c>set_speaker</c> for a cue remain. A <c>delete_note</c> removes one kept
/// <c>note</c> and is itself omitted. Other notes and structural ops stay.
/// </summary>
public static class PatchCollapse
{
    /// <summary>
    /// Drops each <c>undo_merge</c>, <c>undo_delete</c>, or <c>undo_purge</c> together
    /// with the latest merge, delete, or purge that was still active. The stacks never cross.
    /// </summary>
    public static IReadOnlyList<PatchOp> WithoutUndone(IReadOnlyList<PatchOp> ops)
    {
        var merge = new Stack<int>();
        var delete = new Stack<int>();
        var purge = new Stack<int>();
        var dropped = new HashSet<int>();
        for (var index = 0; index < ops.Count; index++)
        {
            switch (ops[index].Op)
            {
                case PatchOpKind.Merge:
                    merge.Push(index);
                    break;
                case PatchOpKind.Delete:
                    delete.Push(index);
                    break;
                case PatchOpKind.Purge:
                    purge.Push(index);
                    break;
                case PatchOpKind.UndoMerge:
                    dropped.Add(index);
                    if (merge.Count > 0)
                    {
                        dropped.Add(merge.Pop());
                    }

                    break;
                case PatchOpKind.UndoDelete:
                    dropped.Add(index);
                    if (delete.Count > 0)
                    {
                        dropped.Add(delete.Pop());
                    }

                    break;
                case PatchOpKind.UndoPurge:
                    dropped.Add(index);
                    if (purge.Count > 0)
                    {
                        dropped.Add(purge.Pop());
                    }

                    break;
                case PatchOpKind.Undelete:
                    dropped.Add(index);
                    if (TakeMatching(ops, delete, ops[index]) is int matched)
                    {
                        dropped.Add(matched);
                    }

                    break;
            }
        }

        if (dropped.Count == 0)
        {
            return ops;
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

    /// <summary>
    /// Pops the newest delete that names the same cue as <paramref name="undo"/>.
    /// Newer deletes of other cues stay on the stack.
    /// </summary>
    public static int? TakeMatching(IReadOnlyList<PatchOp> ops, Stack<int> stack, PatchOp undo)
    {
        var held = new Stack<int>();
        int? found = null;
        while (stack.Count > 0)
        {
            var index = stack.Pop();
            if (SameCue(ops[index], undo))
            {
                found = index;
                break;
            }

            held.Push(index);
        }

        while (held.Count > 0)
        {
            stack.Push(held.Pop());
        }

        return found;
    }

    public static bool SameCue(PatchOp delete, PatchOp undo)
    {
        if (!string.IsNullOrEmpty(undo.CueId) && !string.IsNullOrEmpty(delete.CueId))
        {
            return string.Equals(undo.CueId, delete.CueId, StringComparison.Ordinal);
        }

        return string.Equals(delete.Start, undo.Start, StringComparison.Ordinal)
            || AssClock.SameInstant(delete.Start, undo.Start);
    }

    public static IReadOnlyList<PatchOp> Latest(IReadOnlyList<PatchOp> ops)
    {
        ops = WithoutUndone(ops).ToList();
        Dictionary<string, string> cueIdByStart = [with(StringComparer.Ordinal)];
        HashSet<string> ambiguousStarts = [with(StringComparer.Ordinal)];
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

        string CueKey(PatchOp op)
        {
            var cueKey = op.CueId;
            if (string.IsNullOrEmpty(cueKey)
                && !ambiguousStarts.Contains(op.Start)
                && cueIdByStart.TryGetValue(op.Start, out var mapped))
            {
                cueKey = mapped;
            }

            return string.IsNullOrEmpty(cueKey) ? op.Start : cueKey;
        }

        var dropped = new HashSet<int>();
        Dictionary<string, int> latest = [with(StringComparer.Ordinal)];
        Dictionary<string, List<int>> notes = [with(StringComparer.Ordinal)];
        for (var index = 0; index < ops.Count; index++)
        {
            var op = ops[index];
            if (op.Op == PatchOpKind.DeleteNote)
            {
                dropped.Add(index);
                var noteKey = CueKey(op);
                if (!notes.TryGetValue(noteKey, out var active) || active.Count == 0)
                {
                    continue;
                }

                var remove = -1;
                if (op.NoteIndex is int requested
                    && requested >= 0
                    && requested < active.Count
                    && (string.IsNullOrEmpty(op.Comment) || ops[active[requested]].Comment == op.Comment))
                {
                    remove = requested;
                }
                else if (!string.IsNullOrEmpty(op.Comment))
                {
                    for (var i = active.Count - 1; i >= 0; i--)
                    {
                        if (ops[active[i]].Comment == op.Comment)
                        {
                            remove = i;
                            break;
                        }
                    }
                }

                if (remove >= 0)
                {
                    dropped.Add(active[remove]);
                    active.RemoveAt(remove);
                }

                continue;
            }

            if (op.Op == PatchOpKind.Note)
            {
                var noteKey = CueKey(op);
                if (!notes.TryGetValue(noteKey, out var active))
                {
                    active = [];
                    notes[noteKey] = active;
                }

                active.Add(index);
                continue;
            }

            if (op.Op is PatchOpKind.Merge or PatchOpKind.Split or PatchOpKind.Insert or PatchOpKind.Delete or PatchOpKind.Purge)
            {
                continue;
            }

            var key = CueKey(op) + "\n" + op.Op;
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

    /// <summary>
    /// The subtitle file Subtitleist applies. Active purges are omitted.
    /// A purged insert loses every op. A purged original cue keeps one <c>delete</c> and loses its notes.
    /// </summary>
    public static IReadOnlyList<PatchOp> Canonical(IReadOnlyList<PatchOp> ops)
    {
        var latest = Latest(ops);
        var purges = new List<PatchOp>();
        foreach (var op in latest)
        {
            if (op.Op == PatchOpKind.Purge)
            {
                purges.Add(op);
            }
        }

        if (purges.Count == 0)
        {
            return latest;
        }

        var kept = new List<PatchOp>(latest.Count);
        foreach (var op in latest)
        {
            if (op.Op == PatchOpKind.Purge)
            {
                continue;
            }

            PatchOp? purge = null;
            foreach (var candidate in purges)
            {
                if (SameCue(candidate, op))
                {
                    purge = candidate;
                    break;
                }
            }

            if (purge is null)
            {
                kept.Add(op);
                continue;
            }

            var inserted = purge.CueId?.StartsWith("insert:", StringComparison.Ordinal) == true
                || op.CueId?.StartsWith("insert:", StringComparison.Ordinal) == true
                || op.Op == PatchOpKind.Insert;
            if (inserted || op.Op != PatchOpKind.Delete)
            {
                continue;
            }

            kept.Add(op);
        }

        return kept;
    }
}
