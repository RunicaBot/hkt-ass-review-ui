namespace HktReview.Domain;

/// <summary>
/// Subtitle ops for the session, appended one edit at a time.
/// <see cref="Materialize"/> is <see cref="PatchCollapse.Latest"/> and runs when a snapshot
/// is written, not on the click. <see cref="Last"/> answers undo without walking the file.
/// </summary>
public sealed class CollapsedLog
{
    private readonly List<PatchOp> _ops = [];
    private readonly HashSet<int> _undone = [];
    private readonly Stack<int> _merges = new();
    private readonly Stack<int> _deletes = new();
    private readonly Stack<int> _purges = new();

    public static CollapsedLog From(IReadOnlyList<PatchOp> ops)
    {
        var log = new CollapsedLog();
        foreach (var op in ops)
        {
            log.Add(op);
        }

        return log;
    }

    public void Add(PatchOp op)
    {
        var index = _ops.Count;
        _ops.Add(op);
        switch (op.Op)
        {
            case PatchOpKind.Merge:
                _merges.Push(index);
                break;
            case PatchOpKind.Delete:
                _deletes.Push(index);
                break;
            case PatchOpKind.Purge:
                _purges.Push(index);
                break;
            case PatchOpKind.UndoMerge:
                if (_merges.Count > 0)
                {
                    _undone.Add(_merges.Pop());
                }

                break;
            case PatchOpKind.UndoDelete:
                if (_deletes.Count > 0)
                {
                    _undone.Add(_deletes.Pop());
                }

                break;
            case PatchOpKind.UndoPurge:
                if (_purges.Count > 0)
                {
                    _undone.Add(_purges.Pop());
                }

                break;
            case PatchOpKind.Undelete:
                if (PatchCollapse.TakeMatching(_ops, _deletes, op) is int matched)
                {
                    _undone.Add(matched);
                }

                break;
        }
    }

    public PatchOp? Last(PatchOpKind kind)
    {
        var stack = kind switch
        {
            PatchOpKind.Merge => _merges,
            PatchOpKind.Purge => _purges,
            _ => _deletes,
        };
        while (stack.Count > 0)
        {
            var index = stack.Peek();
            if (!_undone.Contains(index))
            {
                return _ops[index];
            }

            stack.Pop();
        }

        return null;
    }

    public List<PatchOp> Materialize() => PatchCollapse.Latest(_ops).ToList();
}
