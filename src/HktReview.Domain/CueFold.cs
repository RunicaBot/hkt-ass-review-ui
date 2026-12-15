namespace HktReview.Domain;

/// <summary>
/// Applies <c>review_decisions.jsonl</c> in file order for display.
/// The ASS file is not a parameter and is not written.
/// </summary>
public static class CueFold
{
    public static FoldResult Apply(IReadOnlyList<AssCue> cues, IReadOnlyList<PatchOp> ops)
    {
        var working = new List<MutableCue>();
        for (var index = 0; index < cues.Count; index++)
        {
            working.Add(MutableCue.From(cues[index], index));
        }

        var warnings = new List<string>();
        HashSet<string> spent = [with(StringComparer.Ordinal)];
        var nextOrder = cues.Count;
        var purged = new List<MutableCue>();

        foreach (var op in PatchCollapse.WithoutUndone(ops))
        {
            switch (op.Op)
            {
                case PatchOpKind.Retime:
                    Retime(working, spent, op, warnings);
                    break;
                case PatchOpKind.SetText:
                    Mutate(working, spent, op, warnings, cue =>
                    {
                        if (op.Text is not null)
                        {
                            cue.Text = op.Text;
                        }
                    });
                    break;
                case PatchOpKind.SetSpeaker:
                    Mutate(working, spent, op, warnings, cue =>
                    {
                        if (op.Name is not null)
                        {
                            var name = op.Name;
                            var guest = op.Guest == true;
                            if (name.StartsWith("Guest:", StringComparison.Ordinal))
                            {
                                guest = true;
                                name = name["Guest:".Length..].Trim();
                            }

                            cue.Name = name;
                            cue.Guest = guest;
                        }
                    });
                    break;
                case PatchOpKind.Note:
                    Mutate(working, spent, op, warnings, cue =>
                    {
                        if (!string.IsNullOrWhiteSpace(op.Comment))
                        {
                            cue.Notes.Add(op.Comment);
                        }
                    }, includeDeleted: true);
                    break;
                case PatchOpKind.DeleteNote:
                    Mutate(working, spent, op, warnings, cue =>
                    {
                        var index = -1;
                        if (op.NoteIndex is int requested
                            && requested >= 0
                            && requested < cue.Notes.Count
                            && (string.IsNullOrEmpty(op.Comment) || cue.Notes[requested] == op.Comment))
                        {
                            index = requested;
                        }
                        else if (!string.IsNullOrEmpty(op.Comment))
                        {
                            index = cue.Notes.FindLastIndex(note => note == op.Comment);
                        }

                        if (index < 0)
                        {
                            warnings.Add($"delete_note did not match a line note on {op.Start}.");
                            return;
                        }

                        cue.Notes.RemoveAt(index);
                    }, includeDeleted: true);
                    break;
                case PatchOpKind.Delete:
                    Delete(working, spent, op, warnings);
                    break;
                case PatchOpKind.Merge:
                    Merge(working, spent, op, warnings);
                    break;
                case PatchOpKind.Split:
                    Split(working, spent, op, warnings);
                    break;
                case PatchOpKind.Insert:
                    Insert(working, spent, op, warnings, ref nextOrder);
                    break;
                case PatchOpKind.Purge:
                    Purge(working, spent, op, warnings, purged);
                    break;
            }
        }

        var displayed = working
            .Where(cue => !cue.Removed)
            .Select(cue => cue.ToEffective())
            .OrderBy(cue => AssClock.TryParse(cue.DisplayStart, out var cs) ? cs : int.MaxValue)
            .ThenBy(cue => cue.Order)
            .ThenBy(cue => cue.SubOrder)
            .ToList();
        var deleted = working
            .Where(cue => cue.Deleted && !cue.Purged)
            .Select(cue => cue.ToEffective())
            .OrderBy(cue => AssClock.TryParse(cue.DisplayStart, out var cs) ? cs : int.MaxValue)
            .ThenBy(cue => cue.Order)
            .ThenBy(cue => cue.SubOrder)
            .ToList();
        var purgedCues = purged.Select(cue => cue.ToEffective()).ToList();

        return new FoldResult(displayed, warnings, spent, nextOrder, deleted, purgedCues);
    }

    private static void Purge(
        List<MutableCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        List<MutableCue> purged)
    {
        var cue = Find(cues, spent, op, warnings, includeDeleted: true);
        if (cue is null || cue.Purged)
        {
            return;
        }

        cue.Removed = true;
        cue.Deleted = true;
        cue.Purged = true;
        if (cue.CueId.StartsWith("insert:", StringComparison.Ordinal))
        {
            Forget(spent, cue.Identity);
        }
        else
        {
            Remember(spent, cue.Identity);
        }

        purged.Add(cue);
    }

    private static void Retime(List<MutableCue> cues, HashSet<string> spent, PatchOp op, List<string> warnings)
    {
        var cue = Find(cues, spent, op, warnings);
        if (cue is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(op.NewStart))
        {
            cue.DisplayStart = op.NewStart;
        }

        if (!string.IsNullOrWhiteSpace(op.NewEnd))
        {
            cue.DisplayEnd = op.NewEnd;
        }

        cue.WasRetimed = !AssClock.SameInstant(cue.DisplayStart, cue.Identity)
            || !AssClock.SameInstant(cue.DisplayEnd, cue.SourceEnd);
        ApplyPreservation(cue, op);
    }

    private static void Mutate(
        List<MutableCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        Action<MutableCue> change,
        bool includeDeleted = false)
    {
        var cue = Find(cues, spent, op, warnings, includeDeleted);
        if (cue is null)
        {
            return;
        }

        change(cue);
        ApplyPreservation(cue, op);
        if (op.OldStart is not null)
        {
            cue.WasRetimed = true;
        }
    }

    private static void Delete(List<MutableCue> cues, HashSet<string> spent, PatchOp op, List<string> warnings)
    {
        var cue = Find(cues, spent, op, warnings);
        if (cue is null)
        {
            return;
        }

        cue.Removed = true;
        cue.Deleted = true;
        Remember(spent, cue.Identity);
    }

    private static void Merge(List<MutableCue> cues, HashSet<string> spent, PatchOp op, List<string> warnings)
    {
        var survivor = Find(cues, spent, op, warnings);
        if (survivor is null)
        {
            return;
        }

        MutableCue? consumed = null;
        if (!string.IsNullOrWhiteSpace(op.WithStart))
        {
            consumed = string.IsNullOrEmpty(op.WithCueId)
                ? Find(cues, spent, op.WithStart, warnings)
                : cues.FirstOrDefault(cue => !cue.Removed && cue.CueId == op.WithCueId)
                    ?? Find(cues, spent, op.WithStart, warnings);
        }

        if (!string.IsNullOrWhiteSpace(op.NewStart))
        {
            survivor.DisplayStart = op.NewStart;
        }

        if (!string.IsNullOrWhiteSpace(op.NewEnd))
        {
            survivor.DisplayEnd = op.NewEnd;
        }

        if (op.Text is not null)
        {
            survivor.Text = op.Text;
        }

        ApplyPreservation(survivor, op);
        survivor.WasRetimed = survivor.WasRetimed
            || op.OldStart is not null
            || !AssClock.SameInstant(survivor.Identity, survivor.DisplayStart);

        if (consumed is not null)
        {
            consumed.Removed = true;
            Remember(spent, consumed.Identity);
        }
    }

    private static void Split(List<MutableCue> cues, HashSet<string> spent, PatchOp op, List<string> warnings)
    {
        var parent = Find(cues, spent, op, warnings);
        if (parent is null)
        {
            return;
        }

        if (op.Parts is null || op.Parts.Count == 0)
        {
            warnings.Add($"Split {op.Start} has no parts.");
            return;
        }

        parent.Removed = true;
        for (var index = 0; index < op.Parts.Count; index++)
        {
            var part = op.Parts[index];
            var identity = index == 0 ? parent.Identity : part.Start;
            var child = new MutableCue
            {
                Identity = identity,
                CueId = part.CueId ?? (index == 0 ? parent.CueId : parent.CueId + "." + index),
                Order = parent.Order,
                SubOrder = index,
                Layer = part.Layer ?? parent.Layer,
                DisplayStart = part.Start,
                DisplayEnd = part.End,
                SourceEnd = part.End,
                Style = part.Style ?? parent.Style,
                Name = BareName(part.Name ?? parent.Name, part.Guest, out var guest),
                Guest = guest || (part.Guest is null && parent.Guest && part.Name is null),
                MarginL = part.MarginL ?? parent.MarginL,
                MarginR = part.MarginR ?? parent.MarginR,
                MarginV = part.MarginV ?? parent.MarginV,
                Effect = part.Effect ?? parent.Effect,
                Text = part.Text ?? parent.Text,
                WasRetimed = index == 0
                    && (parent.WasRetimed || !AssClock.SameInstant(parent.Identity, part.Start)),
            };
            child.Kind = KindFor(child.Style);
            cues.Add(child);
        }
    }

    private static void Insert(
        List<MutableCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        ref int nextOrder)
    {
        if (string.IsNullOrWhiteSpace(op.NewEnd) || string.IsNullOrWhiteSpace(op.Text))
        {
            warnings.Add($"Insert {op.Start} is missing an end or text.");
            return;
        }

        if (IsSpent(spent, op.Start) || cues.Any(cue => !cue.Removed && SameIdentity(cue.Identity, op.Start)))
        {
            warnings.Add($"Insert {op.Start} matches an existing cue.");
            return;
        }

        var style = op.Style ?? "Default";
        cues.Add(new MutableCue
        {
            Identity = op.Start,
            CueId = string.IsNullOrEmpty(op.CueId) ? "insert:" + op.Start : op.CueId,
            Order = nextOrder++,
            Guest = op.Guest == true || (op.Name?.StartsWith("Guest:", StringComparison.Ordinal) ?? false),
            SubOrder = 0,
            Layer = op.Layer ?? 0,
            DisplayStart = op.Start,
            DisplayEnd = op.NewEnd,
            SourceEnd = op.NewEnd,
            Style = style,
            Name = BareName(op.Name ?? "", op.Guest, out _),
            MarginL = op.MarginL ?? 0,
            MarginR = op.MarginR ?? 0,
            MarginV = op.MarginV ?? 0,
            Effect = op.Effect ?? "",
            Text = op.Text,
            Kind = KindFor(style),
            WasRetimed = false,
        });
    }

    private static MutableCue? Find(
        List<MutableCue> cues,
        HashSet<string> spent,
        PatchOp op,
        List<string> warnings,
        bool includeDeleted = false)
    {
        if (!string.IsNullOrEmpty(op.CueId))
        {
            var byId = cues.FirstOrDefault(cue => !cue.Removed && cue.CueId == op.CueId);
            if (byId is not null)
            {
                return byId;
            }

            if (includeDeleted)
            {
                var deleted = cues.FirstOrDefault(cue => cue.Deleted && cue.CueId == op.CueId);
                if (deleted is not null)
                {
                    return deleted;
                }
            }

            warnings.Add($"No cue with cue_id {op.CueId} (start {op.Start}).");
            return null;
        }

        if (includeDeleted)
        {
            var deleted = cues.FirstOrDefault(cue =>
                cue.Deleted && (cue.Identity == op.Start || AssClock.SameInstant(cue.Identity, op.Start)));
            if (deleted is not null)
            {
                return deleted;
            }
        }

        return Find(cues, spent, op.Start, warnings);
    }

    private static MutableCue? Find(List<MutableCue> cues, HashSet<string> spent, string start, List<string> warnings)
    {
        if (IsSpent(spent, start))
        {
            warnings.Add($"No cue with start {start}.");
            return null;
        }

        var exact = cues.Where(cue => !cue.Removed && cue.Identity == start).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        if (exact.Count > 1)
        {
            warnings.Add($"More than one cue starts at {start}; cue_id is required.");
            return null;
        }

        var matches = cues
            .Where(cue => !cue.Removed && AssClock.SameInstant(cue.Identity, start))
            .ToList();
        if (matches.Count == 1)
        {
            return matches[0];
        }

        warnings.Add(matches.Count > 1
            ? $"More than one cue starts at {start}; cue_id is required."
            : $"No cue with start {start}.");
        return null;
    }

    private static string BareName(string name, bool? guest, out bool isGuest)
    {
        isGuest = guest == true;
        if (name.StartsWith("Guest:", StringComparison.Ordinal))
        {
            isGuest = true;
            return name["Guest:".Length..].Trim();
        }

        return name;
    }

    private static void ApplyPreservation(MutableCue cue, PatchOp op)
    {
        if (op.Layer is int layer)
        {
            cue.Layer = layer;
        }

        if (op.Style is not null)
        {
            cue.Style = op.Style;
            cue.Kind = KindFor(op.Style);
        }

        if (op.MarginL is int marginL)
        {
            cue.MarginL = marginL;
        }

        if (op.MarginR is int marginR)
        {
            cue.MarginR = marginR;
        }

        if (op.MarginV is int marginV)
        {
            cue.MarginV = marginV;
        }

        if (op.Effect is not null)
        {
            cue.Effect = op.Effect;
        }
    }

    private static bool IsSpent(HashSet<string> spent, string start) =>
        spent.Contains(start) || (AssClock.TryParse(start, out var cs) && spent.Contains(AssClock.Format(cs)));

    private static bool SameIdentity(string identity, string start) =>
        identity == start || AssClock.SameInstant(identity, start);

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

    private static CueKind KindFor(string style) =>
        style == "Note" ? CueKind.Note : CueKind.Speech;

    private sealed class MutableCue
    {
        public required string Identity { get; init; }

        public string CueId { get; init; } = "";

        public int Order { get; init; }

        public int SubOrder { get; init; }

        public int Layer { get; set; }

        public required string DisplayStart { get; set; }

        public required string DisplayEnd { get; set; }

        public required string SourceEnd { get; init; }

        public required string Style { get; set; }

        public required string Name { get; set; }

        public bool Guest { get; set; }

        public List<string> Notes { get; } = [];

        public int MarginL { get; set; }

        public int MarginR { get; set; }

        public int MarginV { get; set; }

        public required string Effect { get; set; }

        public required string Text { get; set; }

        public CueKind Kind { get; set; }

        public bool WasRetimed { get; set; }

        public bool Removed { get; set; }

        public bool Deleted { get; set; }

        public bool Purged { get; set; }

        public static MutableCue From(AssCue cue, int order) => new()
        {
            Identity = cue.Start,
            CueId = string.IsNullOrEmpty(cue.CueId) ? order.ToString() : cue.CueId,
            Order = order,
            SubOrder = 0,
            Layer = cue.Layer,
            DisplayStart = cue.Start,
            DisplayEnd = cue.End,
            SourceEnd = cue.End,
            Style = cue.Style,
            Name = cue.Name,
            MarginL = cue.MarginL,
            MarginR = cue.MarginR,
            MarginV = cue.MarginV,
            Effect = cue.Effect,
            Text = cue.Text,
            Kind = cue.Kind,
            WasRetimed = false,
        };

        public EffectiveCue ToEffective() => new(
            Identity,
            Order,
            SubOrder,
            Layer,
            DisplayStart,
            DisplayEnd,
            Style,
            Name,
            MarginL,
            MarginR,
            MarginV,
            Effect,
            Text,
            Kind,
            WasRetimed,
            CueId,
            Guest,
            string.Join("\n", Notes),
            Notes.ToArray(),
            SourceEnd,
            Deleted);
    }
}
