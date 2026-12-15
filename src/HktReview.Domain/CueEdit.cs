namespace HktReview.Domain;

/// <summary>
/// Applies one subtitle op to the cues already on screen.
/// The result matches <see cref="CueFold.Apply"/> for that op appended to the history
/// that produced <paramref name="cues"/>.
/// </summary>
public static class CueEdit
{
    public static CueEditResult Apply(List<EffectiveCue> cues, HashSet<string> spent, PatchOp op, ref int nextOrder)
    {
        var warnings = new List<string>();
        var removed = new List<string>();
        var upserts = new List<EffectiveCue>();
        var archived = new List<EffectiveCue>();
        switch (op.Op)
        {
            case PatchOpKind.UndoMerge:
            case PatchOpKind.UndoDelete:
            case PatchOpKind.Purge:
            case PatchOpKind.UndoPurge:
                return new CueEditResult(warnings, removed, upserts, Refold: true);
            case PatchOpKind.Retime:
            case PatchOpKind.SetText:
            case PatchOpKind.SetSpeaker:
            case PatchOpKind.Note:
            case PatchOpKind.DeleteNote:
                Touch(cues, spent, op, warnings, upserts);
                break;
            case PatchOpKind.Delete:
                Remove(cues, spent, op, warnings, removed, archived);
                break;
            case PatchOpKind.Merge:
                Merge(cues, spent, op, warnings, removed, upserts);
                break;
            case PatchOpKind.Split:
                Split(cues, spent, op, warnings, upserts);
                break;
            case PatchOpKind.Insert:
                Insert(cues, spent, op, warnings, upserts, ref nextOrder);
                break;
        }

        return new CueEditResult(warnings, removed, upserts, Refold: false, archived);
    }

    /// <summary>
    /// Applies a line-note op to a deleted cue. Returns false when this op is not for one of them.
    /// </summary>
    public static bool TryApplyToDeleted(
        List<EffectiveCue> deleted,
        PatchOp op,
        out EffectiveCue updated,
        List<string> warnings)
    {
        updated = null!;
        var index = FindDeleted(deleted, op);
        if (index < 0)
        {
            return false;
        }

        var cue = deleted[index];
        if (op.Op == PatchOpKind.Note)
        {
            cue = AppendNote(cue, op.Comment);
        }
        else if (op.Op == PatchOpKind.DeleteNote)
        {
            cue = RemoveNote(cue, op, warnings);
        }
        else
        {
            return false;
        }

        deleted[index] = cue;
        updated = cue;
        return true;
    }

    /// <summary>
    /// Puts a deleted cue back into the live list and frees its identity.
    /// </summary>
    public static bool TryRestore(
        List<EffectiveCue> live,
        List<EffectiveCue> deleted,
        HashSet<string> spent,
        PatchOp op,
        out EffectiveCue restored,
        List<string> warnings)
    {
        restored = null!;
        var index = FindDeleted(deleted, op);
        if (index < 0)
        {
            warnings.Add(string.IsNullOrEmpty(op.CueId)
                ? $"No deleted cue with start {op.Start}."
                : $"No deleted cue with cue_id {op.CueId}.");
            return false;
        }

        var cue = deleted[index] with { Deleted = false };
        deleted.RemoveAt(index);
        Forget(spent, cue.Identity);
        var target = 0;
        while (target < live.Count && Compare(live[target], cue) <= 0)
        {
            target++;
        }

        live.Insert(target, cue);
        restored = cue;
        return true;
    }

    /// <summary>
    /// Takes a deleted cue out of the review list. An insert's identity becomes free.
    /// An original cue stays spent so the subtitle delete still holds.
    /// </summary>
    public static bool TryPurge(
        List<EffectiveCue> deleted,
        HashSet<string> spent,
        PatchOp op,
        out EffectiveCue purged,
        List<string> warnings)
    {
        purged = null!;
        var index = FindDeleted(deleted, op);
        if (index < 0)
        {
            warnings.Add(string.IsNullOrEmpty(op.CueId)
                ? $"No deleted cue with start {op.Start}."
                : $"No deleted cue with cue_id {op.CueId}.");
            return false;
        }

        purged = deleted[index];
        deleted.RemoveAt(index);
        if (purged.CueId.StartsWith("insert:", StringComparison.Ordinal))
        {
            Forget(spent, purged.Identity);
        }

        return true;
    }

    /// <summary>
    /// Puts the newest purged cue back on the deleted list. An insert whose time is now taken stays purged.
    /// </summary>
    public static bool TryUndoPurge(
        List<EffectiveCue> deleted,
        List<EffectiveCue> purged,
        HashSet<string> spent,
        out EffectiveCue restored,
        List<string> warnings)
    {
        restored = null!;
        if (purged.Count == 0)
        {
            warnings.Add("No purged line.");
            return false;
        }

        var cue = purged[^1];
        if (cue.CueId.StartsWith("insert:", StringComparison.Ordinal) && IsSpent(spent, cue.Identity))
        {
            warnings.Add($"Cannot restore the purged insert at {cue.Identity}; that time is in use.");
            return false;
        }

        purged.RemoveAt(purged.Count - 1);
        if (cue.CueId.StartsWith("insert:", StringComparison.Ordinal))
        {
            Remember(spent, cue.Identity);
        }

        var target = 0;
        while (target < deleted.Count && Compare(deleted[target], cue) <= 0)
        {
            target++;
        }

        deleted.Insert(target, cue);
        restored = cue;
        return true;
    }

    public static int IndexOf(IReadOnlyList<EffectiveCue> cues, EffectiveCue cue)
    {
        for (var i = 0; i < cues.Count; i++)
        {
            if (cues[i].Identity == cue.Identity && cues[i].SubOrder == cue.SubOrder)
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindDeleted(List<EffectiveCue> deleted, PatchOp op)
    {
        if (!string.IsNullOrEmpty(op.CueId))
        {
            var byId = deleted.FindIndex(cue => cue.CueId == op.CueId);
            if (byId >= 0)
            {
                return byId;
            }
        }

        var exact = deleted.FindIndex(cue => cue.Identity == op.Start);
        if (exact >= 0)
        {
            return exact;
        }

        return deleted.FindIndex(cue => AssClock.SameInstant(cue.Identity, op.Start));
    }

    private static void Touch(
        List<EffectiveCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        List<EffectiveCue> upserts)
    {
        var index = Find(cues, spent, op, warnings);
        if (index < 0)
        {
            return;
        }

        var cue = cues[index];
        cue = op.Op switch
        {
            PatchOpKind.Retime => Retimed(cue, op),
            PatchOpKind.SetText => cue with { Text = op.Text ?? cue.Text },
            PatchOpKind.SetSpeaker => Rename(cue, op.Name, op.Guest),
            PatchOpKind.Note => AppendNote(cue, op.Comment),
            PatchOpKind.DeleteNote => RemoveNote(cue, op, warnings),
            _ => cue,
        };
        cue = Preserve(cue, op);
        if (op.Op != PatchOpKind.Retime && op.OldStart is not null)
        {
            cue = cue with { WasRetimed = true };
        }

        cues[index] = cue;
        if (op.Op == PatchOpKind.Retime)
        {
            Place(cues, index);
            upserts.Add(cues[cues.FindIndex(item => item.Identity == cue.Identity && item.SubOrder == cue.SubOrder)]);
        }
        else
        {
            upserts.Add(cue);
        }
    }

    private static void Remove(
        List<EffectiveCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        List<string> removed,
        List<EffectiveCue> archived)
    {
        var index = Find(cues, spent, op, warnings);
        if (index < 0)
        {
            return;
        }

        var cue = cues[index] with { Deleted = true };
        Remember(spent, cue.Identity);
        removed.Add(cue.Identity);
        archived.Add(cue);
        cues.RemoveAt(index);
    }

    private static void Merge(
        List<EffectiveCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        List<string> removed,
        List<EffectiveCue> upserts)
    {
        var index = Find(cues, spent, op, warnings);
        if (index < 0)
        {
            return;
        }

        var survivor = cues[index];
        if (!string.IsNullOrWhiteSpace(op.NewStart))
        {
            survivor = survivor with { DisplayStart = op.NewStart };
        }

        if (!string.IsNullOrWhiteSpace(op.NewEnd))
        {
            survivor = survivor with { DisplayEnd = op.NewEnd };
        }

        if (op.Text is not null)
        {
            survivor = survivor with { Text = op.Text };
        }

        survivor = Preserve(survivor, op);
        survivor = survivor with
        {
            WasRetimed = survivor.WasRetimed
                || op.OldStart is not null
                || !AssClock.SameInstant(survivor.Identity, survivor.DisplayStart),
        };
        cues[index] = survivor;
        Place(cues, cues.FindIndex(item => item.Identity == survivor.Identity && item.SubOrder == survivor.SubOrder));
        upserts.Add(cues.First(item => item.Identity == survivor.Identity && item.SubOrder == survivor.SubOrder));

        var absorbed = FindAbsorbed(cues, spent, op, warnings);
        if (absorbed >= 0)
        {
            Remember(spent, cues[absorbed].Identity);
            removed.Add(cues[absorbed].Identity);
            cues.RemoveAt(absorbed);
        }
    }

    private static void Split(
        List<EffectiveCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        List<EffectiveCue> upserts)
    {
        var index = Find(cues, spent, op, warnings);
        if (index < 0)
        {
            return;
        }

        if (op.Parts is not { Count: > 0 } parts)
        {
            warnings.Add($"Split {op.Start} has no parts.");
            return;
        }

        var parent = cues[index];
        cues.RemoveAt(index);
        for (var partIndex = 0; partIndex < parts.Count; partIndex++)
        {
            var part = parts[partIndex];
            var name = Bare(part.Name ?? parent.Name, part.Guest, out var guest);
            if (part.Guest is null && parent.Guest && part.Name is null)
            {
                guest = true;
            }

            var child = parent with
            {
                Identity = partIndex == 0 ? parent.Identity : part.Start,
                CueId = part.CueId ?? (partIndex == 0 ? parent.CueId : parent.CueId + "." + partIndex),
                SubOrder = partIndex,
                Layer = part.Layer ?? parent.Layer,
                DisplayStart = part.Start,
                DisplayEnd = part.End,
                SourceEnd = part.End,
                Style = part.Style ?? parent.Style,
                Name = name,
                Guest = guest,
                MarginL = part.MarginL ?? parent.MarginL,
                MarginR = part.MarginR ?? parent.MarginR,
                MarginV = part.MarginV ?? parent.MarginV,
                Effect = part.Effect ?? parent.Effect,
                Text = part.Text ?? parent.Text,
                Kind = (part.Style ?? parent.Style) == "Note" ? CueKind.Note : CueKind.Speech,
                WasRetimed = partIndex == 0
                    && (parent.WasRetimed || !AssClock.SameInstant(parent.Identity, part.Start)),
                Notes = "",
                LineNoteList = [],
            };
            cues.Add(child);
            upserts.Add(child);
        }

        for (var i = 0; i < upserts.Count; i++)
        {
            var at = cues.FindIndex(item => item.Identity == upserts[i].Identity && item.SubOrder == upserts[i].SubOrder);
            if (at >= 0)
            {
                Place(cues, at);
            }
        }
    }

    private static void Insert(
        List<EffectiveCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        List<EffectiveCue> upserts,
        ref int nextOrder)
    {
        if (string.IsNullOrWhiteSpace(op.NewEnd) || string.IsNullOrWhiteSpace(op.Text))
        {
            warnings.Add($"Insert {op.Start} is missing an end or text.");
            return;
        }

        if (IsSpent(spent, op.Start) || cues.Any(cue => cue.Identity == op.Start || AssClock.SameInstant(cue.Identity, op.Start)))
        {
            warnings.Add($"Insert {op.Start} matches an existing cue.");
            return;
        }

        var style = op.Style ?? "Default";
        var order = nextOrder++;
        var cue = new EffectiveCue(
            op.Start,
            order,
            0,
            op.Layer ?? 0,
            op.Start,
            op.NewEnd,
            style,
            Bare(op.Name ?? "", op.Guest, out _),
            op.MarginL ?? 0,
            op.MarginR ?? 0,
            op.MarginV ?? 0,
            op.Effect ?? "",
            op.Text,
            style == "Note" ? CueKind.Note : CueKind.Speech,
            false,
            string.IsNullOrEmpty(op.CueId) ? "insert:" + op.Start : op.CueId,
            op.Guest == true || (op.Name?.StartsWith("Guest:", StringComparison.Ordinal) ?? false),
            "",
            [],
            op.NewEnd);
        cues.Add(cue);
        Place(cues, cues.Count - 1);
        upserts.Add(cues.First(item => item.Identity == cue.Identity));
    }

    private static int FindAbsorbed(List<EffectiveCue> cues, HashSet<string> spent, PatchOp op, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(op.WithStart))
        {
            return -1;
        }

        if (!string.IsNullOrEmpty(op.WithCueId))
        {
            var byId = cues.FindIndex(cue => cue.CueId == op.WithCueId);
            if (byId >= 0)
            {
                return byId;
            }
        }

        return FindStart(cues, spent, op.WithStart, warnings);
    }

    private static int Find(List<EffectiveCue> cues, HashSet<string> spent, PatchOp op, List<string> warnings)
    {
        if (!string.IsNullOrEmpty(op.CueId))
        {
            var byId = cues.FindIndex(cue => cue.CueId == op.CueId);
            if (byId >= 0)
            {
                return byId;
            }

            warnings.Add($"No cue with cue_id {op.CueId} (start {op.Start}).");
            return -1;
        }

        return FindStart(cues, spent, op.Start, warnings);
    }

    private static int FindStart(List<EffectiveCue> cues, HashSet<string> spent, string start, List<string> warnings)
    {
        if (IsSpent(spent, start))
        {
            warnings.Add($"No cue with start {start}.");
            return -1;
        }

        var exact = -1;
        var exactCount = 0;
        var fuzzy = -1;
        var fuzzyCount = 0;
        for (var i = 0; i < cues.Count; i++)
        {
            if (cues[i].Identity == start)
            {
                exact = i;
                exactCount++;
            }
            else if (AssClock.SameInstant(cues[i].Identity, start))
            {
                fuzzy = i;
                fuzzyCount++;
            }
        }

        if (exactCount == 1)
        {
            return exact;
        }

        if (exactCount > 1 || fuzzyCount > 1)
        {
            warnings.Add($"More than one cue starts at {start}; cue_id is required.");
            return -1;
        }

        if (fuzzyCount == 1)
        {
            return fuzzy;
        }

        warnings.Add($"No cue with start {start}.");
        return -1;
    }

    private static EffectiveCue Rename(EffectiveCue cue, string? name, bool? guest)
    {
        if (name is null)
        {
            return cue;
        }

        var bare = Bare(name, guest, out var isGuest);
        return cue with { Name = bare, Guest = isGuest };
    }

    private static EffectiveCue AppendNote(EffectiveCue cue, string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
        {
            return cue;
        }

        var notes = cue.LineNotes.ToList();
        notes.Add(comment);
        return cue with { LineNoteList = notes, Notes = string.Join("\n", notes) };
    }

    private static EffectiveCue RemoveNote(EffectiveCue cue, PatchOp op, List<string> warnings)
    {
        var notes = cue.LineNotes.ToList();
        var index = -1;
        if (op.NoteIndex is int requested
            && requested >= 0
            && requested < notes.Count
            && (string.IsNullOrEmpty(op.Comment) || notes[requested] == op.Comment))
        {
            index = requested;
        }
        else if (!string.IsNullOrEmpty(op.Comment))
        {
            index = notes.FindLastIndex(note => note == op.Comment);
        }

        if (index < 0)
        {
            warnings.Add($"delete_note did not match a line note on {op.Start}.");
            return cue;
        }

        notes.RemoveAt(index);
        return cue with { LineNoteList = notes, Notes = string.Join("\n", notes) };
    }

    private static EffectiveCue Preserve(EffectiveCue cue, PatchOp op)
    {
        var style = op.Style ?? cue.Style;
        return cue with
        {
            Layer = op.Layer ?? cue.Layer,
            Style = style,
            Kind = op.Style is null ? cue.Kind : op.Style == "Note" ? CueKind.Note : CueKind.Speech,
            MarginL = op.MarginL ?? cue.MarginL,
            MarginR = op.MarginR ?? cue.MarginR,
            MarginV = op.MarginV ?? cue.MarginV,
            Effect = op.Effect ?? cue.Effect,
        };
    }

    private static EffectiveCue Retimed(EffectiveCue cue, PatchOp op)
    {
        var start = string.IsNullOrWhiteSpace(op.NewStart) ? cue.DisplayStart : op.NewStart;
        var end = string.IsNullOrWhiteSpace(op.NewEnd) ? cue.DisplayEnd : op.NewEnd;
        var sourceEnd = string.IsNullOrEmpty(cue.SourceEnd) ? cue.DisplayEnd : cue.SourceEnd;
        return cue with
        {
            DisplayStart = start,
            DisplayEnd = end,
            WasRetimed = !AssClock.SameInstant(start, cue.Identity) || !AssClock.SameInstant(end, sourceEnd),
        };
    }

    private static bool IsSpent(HashSet<string> spent, string start) =>
        spent.Contains(start) || (AssClock.TryParse(start, out var cs) && spent.Contains(AssClock.Format(cs)));

    private static void Place(List<EffectiveCue> cues, int index)
    {
        var cue = cues[index];
        cues.RemoveAt(index);
        var target = 0;
        while (target < cues.Count && Compare(cues[target], cue) <= 0)
        {
            target++;
        }

        cues.Insert(target, cue);
    }

    private static int Compare(EffectiveCue left, EffectiveCue right)
    {
        var leftStart = AssClock.TryParse(left.DisplayStart, out var leftCs) ? leftCs : int.MaxValue;
        var rightStart = AssClock.TryParse(right.DisplayStart, out var rightCs) ? rightCs : int.MaxValue;
        var byStart = leftStart.CompareTo(rightStart);
        if (byStart != 0)
        {
            return byStart;
        }

        var byOrder = left.Order.CompareTo(right.Order);
        if (byOrder != 0)
        {
            return byOrder;
        }

        return left.SubOrder.CompareTo(right.SubOrder);
    }

    private static string Bare(string name, bool? guest, out bool isGuest)
    {
        isGuest = guest == true;
        if (name.StartsWith("Guest:", StringComparison.Ordinal))
        {
            isGuest = true;
            return name["Guest:".Length..].Trim();
        }

        return name;
    }

    private static void Remember(HashSet<string> spent, string identity)
    {
        spent.Add(identity);
        if (AssClock.TryParse(identity, out var cs))
        {
            spent.Add(AssClock.Format(cs));
        }
    }

    private static void Forget(HashSet<string> spent, string identity)
    {
        spent.Remove(identity);
        if (AssClock.TryParse(identity, out var cs))
        {
            spent.Remove(AssClock.Format(cs));
        }
    }
}

public sealed record CueEditResult(
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Removed,
    IReadOnlyList<EffectiveCue> Upserts,
    bool Refold,
    IReadOnlyList<EffectiveCue>? Archived = null)
{
    public IReadOnlyList<EffectiveCue> ArchivedCues => Archived ?? [];
}
