using System.Globalization;

namespace HktReview.Domain;

/// <summary>
/// Builds patch and speaker-decision records. It does not touch files.
/// </summary>
public static class ReviewEditor
{
    public static EditResult Retime(EffectiveCue cue, string newStart, string newEnd)
    {
        if (!AssClock.TryParse(newStart, out var startCs) || !AssClock.TryParse(newEnd, out var endCs))
        {
            return EditResult.Fail("Times must be H:MM:SS.cc.");
        }

        if (endCs <= startCs)
        {
            return EditResult.Fail("The out point has to be after the in point.");
        }

        return Done(Id(cue, Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.Retime,
            Start = cue.Identity,
            OldStart = cue.Identity,
            NewStart = AssClock.Format(startCs),
            NewEnd = AssClock.Format(endCs),
            At = Stamp(),
        })));
    }

    public static EditResult Shift(EffectiveCue cue, double deltaSeconds)
    {
        var start = AssClock.ToSeconds(cue.DisplayStart) + deltaSeconds;
        var end = AssClock.ToSeconds(cue.DisplayEnd) + deltaSeconds;
        if (start < 0)
        {
            return EditResult.Fail("The cue would start before 0:00:00.00.");
        }

        return Retime(cue, AssClock.FromSeconds(start), AssClock.FromSeconds(end));
    }

    /// <summary>
    /// Moves one edge. The other edge stays. Refuses a start that is not before the end.
    /// </summary>
    public static EditResult NudgeEdge(EffectiveCue cue, bool start, double deltaSeconds)
    {
        var newStart = AssClock.ToSeconds(cue.DisplayStart) + (start ? deltaSeconds : 0);
        var newEnd = AssClock.ToSeconds(cue.DisplayEnd) + (start ? 0 : deltaSeconds);
        if (newStart < 0)
        {
            return EditResult.Fail("The cue would start before 0:00:00.00.");
        }

        if (newEnd <= newStart)
        {
            return EditResult.Fail("The out point has to be after the in point.");
        }

        return Retime(cue, AssClock.FromSeconds(newStart), AssClock.FromSeconds(newEnd));
    }

    /// <summary>
    /// Puts one edge back to the ASS time, or the time the cue was created with.
    /// The other edge stays. An edge that already matches is not written.
    /// </summary>
    public static EditResult ResetEdge(EffectiveCue cue, bool start)
    {
        var original = start ? cue.Identity : cue.OriginalEnd;
        var current = start ? cue.DisplayStart : cue.DisplayEnd;
        if (AssClock.SameInstant(current, original))
        {
            return EditResult.Fail(start ? "Start time not modified." : "End time not modified.");
        }

        return Retime(cue, start ? original : cue.DisplayStart, start ? cue.DisplayEnd : original);
    }

    public static EditResult SetText(EffectiveCue cue, string text) =>
        Done(Id(cue, WithOldStart(cue, Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.SetText,
            Start = cue.Identity,
            Text = text,
            At = Stamp(),
        }))));

    public static EditResult SetSpeaker(EffectiveCue cue, string name, bool guest = false, bool offCast = false)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return EditResult.Fail("Pick a speaker.");
        }

        var bare = name.Trim();
        if (bare.StartsWith("Guest:", StringComparison.Ordinal))
        {
            guest = true;
            bare = bare["Guest:".Length..].Trim();
        }

        return Done(Id(cue, WithOldStart(cue, Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.SetSpeaker,
            Start = cue.Identity,
            Name = bare,
            Guest = guest,
            OffCast = offCast,
            At = Stamp(),
        }))));
    }

    public static EditResult AddNote(EffectiveCue cue, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
        {
            return EditResult.Fail("Enter the note.");
        }

        return Done(Id(cue, new PatchOp
        {
            Op = PatchOpKind.Note,
            Start = cue.Identity,
            OldStart = cue.OldStart,
            Comment = comment.Trim(),
            At = Stamp(),
        }));
    }

    public static EditResult DeleteNote(EffectiveCue cue, string comment, int index)
    {
        var lines = cue.LineNotes;
        if (string.IsNullOrWhiteSpace(comment) || index < 0 || index >= lines.Count || lines[index] != comment)
        {
            return EditResult.Fail("That line note is no longer on this cue.");
        }

        return Done(Id(cue, new PatchOp
        {
            Op = PatchOpKind.DeleteNote,
            Start = cue.Identity,
            OldStart = cue.OldStart,
            Comment = comment,
            NoteIndex = index,
            At = Stamp(),
        }));
    }

    public static EditResult Undo(PatchOp target, PatchOpKind undoKind) =>
        Done(new PatchOp
        {
            Op = undoKind,
            Start = target.Start,
            CueId = target.CueId,
            WithStart = target.WithStart,
            WithCueId = target.WithCueId,
            At = Stamp(),
        });

    public static EditResult Delete(EffectiveCue cue) =>
        Done(Id(cue, new PatchOp
        {
            Op = PatchOpKind.Delete,
            Start = cue.Identity,
            OldStart = cue.OldStart,
            At = Stamp(),
        }));

    /// <summary>
    /// Drops this deleted cue from the review. The history line stays.
    /// An insert is removed from the canonical subtitle file. An original cue keeps a bare delete.
    /// </summary>
    public static EditResult Purge(EffectiveCue cue) =>
        Done(Id(cue, new PatchOp
        {
            Op = PatchOpKind.Purge,
            Start = cue.Identity,
            At = Stamp(),
        }));

    /// <summary>Restores this deleted cue. The op names the cue, so an older delete can come back while a later one stays.</summary>
    public static EditResult Undelete(EffectiveCue cue) =>
        Done(Id(cue, new PatchOp
        {
            Op = PatchOpKind.Undelete,
            Start = cue.Identity,
            At = Stamp(),
        }));

    /// <summary>
    /// A speaker note for a deleted line that has no decision yet. No subtitle patch is written.
    /// A concrete name is a fix. A placeholder name is unsure, so the note still has a home.
    /// </summary>
    public static SpeakerEditResult SpeakerNoteForDeleted(
        EffectiveCue cue,
        string note,
        ShowManifest? manifest = null,
        SpeakerHint? hint = null)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker note.");
        }

        if (string.IsNullOrWhiteSpace(note))
        {
            return SpeakerEditResult.Fail("Enter the speaker note.");
        }

        var trimmed = note.Trim();
        var name = cue.Name.Trim();
        var placeholder = name.Length == 0 || name is "Member" or "Note" or "Unknown";
        if (placeholder)
        {
            return new SpeakerEditResult(
                new SpeakerDecision
                {
                    Action = new UnsureSpeaker(),
                    CueStart = cue.Identity,
                    CueId = Blank(cue.CueId),
                    CueEnd = EndOf(cue),
                    Note = trimmed,
                    SoloClean = false,
                    TextMismatch = false,
                    HintWas = hint?.HintName,
                    ConfidenceWas = hint?.Confidence,
                    At = Stamp(),
                },
                null,
                null);
        }

        var label = SpeakerNames.Resolve(manifest, name);
        if (cue.Guest)
        {
            label = label with { Guest = true };
        }

        var offCast = !label.Guest && !SpeakerCatalog.InCast(manifest, label.Speaker);
        return new SpeakerEditResult(
            new SpeakerDecision
            {
                Action = new FixedSpeaker(),
                CueStart = cue.Identity,
                CueId = Blank(cue.CueId),
                CueEnd = EndOf(cue),
                Speaker = label.Speaker,
                SpeakerDisplay = label.Display,
                Guest = label.Guest,
                OffCast = offCast,
                SoloClean = false,
                TextMismatch = false,
                Note = trimmed,
                HintWas = hint?.HintName,
                ConfidenceWas = hint?.Confidence,
                At = Stamp(),
            },
            null,
            null);
    }

    public static EditResult Merge(EffectiveCue cue, EffectiveCue? next)
    {
        if (next is null)
        {
            return EditResult.Fail("There is no next cue to merge.");
        }

        if (cue.Identity == next.Identity)
        {
            return EditResult.Fail("A cue cannot merge with itself.");
        }

        var startCs = Math.Min(AssClock.Parse(cue.DisplayStart), AssClock.Parse(next.DisplayStart));
        var endCs = Math.Max(AssClock.Parse(cue.DisplayEnd), AssClock.Parse(next.DisplayEnd));
        var moved = !AssClock.SameInstant(cue.Identity, AssClock.Format(startCs));
        return Done(Id(cue, Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.Merge,
            Start = cue.Identity,
            OldStart = cue.WasRetimed || moved ? cue.Identity : null,
            WithStart = next.Identity,
            WithCueId = string.IsNullOrEmpty(next.CueId) ? null : next.CueId,
            NewStart = AssClock.Format(startCs),
            NewEnd = AssClock.Format(endCs),
            Text = cue.Text,
            AbsorbedText = next.Text,
            AbsorbedAction = "drop",
            At = Stamp(),
        })));
    }

    public static EditResult Split(EffectiveCue cue, double atSeconds, string? partName, string? partText)
    {
        if (!TrySplitPoint(cue, atSeconds, out var at, out var error))
        {
            return EditResult.Fail(error!);
        }

        var secondName = string.IsNullOrWhiteSpace(partName) ? cue.Name : partName.Trim();
        return Done(Id(cue, new PatchOp
        {
            Op = PatchOpKind.Split,
            Start = cue.Identity,
            OldStart = cue.OldStart,
            Parts =
            [
                new PatchPart
                {
                    Start = AssClock.Canonical(cue.DisplayStart),
                    End = at,
                    CueId = string.IsNullOrEmpty(cue.CueId) ? null : cue.CueId,
                    Name = cue.Name,
                    Guest = cue.Guest,
                    Text = cue.Text,
                },
                new PatchPart
                {
                    Start = at,
                    End = AssClock.Canonical(cue.DisplayEnd),
                    CueId = string.IsNullOrEmpty(cue.CueId) ? null : cue.CueId + ".1",
                    Name = secondName.StartsWith("Guest:", StringComparison.Ordinal) ? secondName["Guest:".Length..].Trim() : secondName,
                    Guest = secondName.StartsWith("Guest:", StringComparison.Ordinal),
                    Text = partText ?? "",
                },
            ],
            At = Stamp(),
        }));
    }

    public static EditResult Insert(
        IReadOnlyList<EffectiveCue> cues,
        IReadOnlySet<string> spentIdentities,
        double atSeconds,
        string text,
        string name,
        bool note,
        bool guest = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return EditResult.Fail("Enter the text to insert.");
        }

        if (!note && string.IsNullOrWhiteSpace(name))
        {
            return EditResult.Fail("Pick a speaker for the new line.");
        }

        var bareName = name.Trim();
        if (bareName.StartsWith("Guest:", StringComparison.Ordinal))
        {
            guest = true;
            bareName = bareName["Guest:".Length..].Trim();
        }

        var start = AssClock.FromSeconds(atSeconds);
        if (cues.Any(cue => cue.Identity == start || AssClock.SameInstant(cue.Identity, start))
            || spentIdentities.Contains(start))
        {
            return EditResult.Fail($"A cue already uses {start}.");
        }

        var body = text;
        if (note && !body.Contains(@"{\an8}", StringComparison.Ordinal))
        {
            body = @"{\an8}" + body;
        }

        return Done(new PatchOp
        {
            Op = PatchOpKind.Insert,
            Start = start,
            NewEnd = AssClock.FromSeconds(atSeconds + 2),
            Layer = 0,
            Style = note ? "Note" : "Default",
            Name = note ? "Note" : bareName,
            Guest = note ? false : guest,
            CueId = "insert:" + start,
            MarginL = 0,
            MarginR = 0,
            MarginV = 0,
            Effect = "",
            Text = body,
            At = Stamp(),
        });
    }

    /// <summary>
    /// A speaker decision for a speech insert. <see cref="SpeakerDecision.CueId"/> is the
    /// insert id (<c>insert:</c> plus the original start). That id does not change when the
    /// line is retimed. <see cref="SpeakerDecision.CueStart"/> stays the original identity.
    /// </summary>
    public static SpeakerDecision InsertedSpeaker(PatchOp insert, ShowManifest? manifest, bool soloClean)
    {
        var label = SpeakerNames.Resolve(manifest, insert.Name);
        if (insert.Guest == true)
        {
            label = label with { Guest = true };
        }

        return new SpeakerDecision
        {
            Action = new FixedSpeaker(),
            CueStart = insert.Start,
            CueId = insert.CueId,
            CueEnd = insert.NewEnd,
            Speaker = label.Speaker,
            SpeakerDisplay = label.Display,
            Guest = label.Guest,
            OffCast = !label.Guest && !SpeakerCatalog.InCast(manifest, label.Speaker),
            SoloClean = SpeakerCatalog.AllowsSeed(label.Speaker) && soloClean,
            TextMismatch = false,
            HintWas = null,
            ConfidenceWas = null,
            At = Stamp(),
        };
    }

    public static SpeakerEditResult Confirm(
        EffectiveCue cue,
        SpeakerHint? hint,
        bool soloClean,
        ShowManifest? manifest = null,
        bool textMismatch = false,
        string? note = null)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker.");
        }

        if (hint is null || string.IsNullOrWhiteSpace(hint.HintName))
        {
            return SpeakerEditResult.Fail("This cue has no hint to confirm.");
        }

        return Speaker(cue, new ConfirmSpeaker(), hint.HintName, soloClean, hint, manifest, textMismatch, note: note);
    }

    public static SpeakerEditResult Fix(
        EffectiveCue cue,
        string? name,
        bool soloClean,
        SpeakerHint? hint = null,
        ShowManifest? manifest = null,
        bool textMismatch = false,
        bool guest = false,
        string? note = null)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return SpeakerEditResult.Fail("Pick a speaker.");
        }

        return Speaker(cue, new FixedSpeaker(), name.Trim(), soloClean, hint, manifest, textMismatch, guest, note);
    }

    public static SpeakerEditResult Unsure(EffectiveCue cue, SpeakerHint? hint = null)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker.");
        }

        return new SpeakerEditResult(
            new SpeakerDecision
            {
                Action = new UnsureSpeaker(),
                CueStart = cue.Identity,
                CueId = Blank(cue.CueId),
                CueEnd = EndOf(cue),
                HintWas = hint?.HintName,
                ConfidenceWas = hint?.Confidence,
                SoloClean = false,
                TextMismatch = false,
                At = Stamp(),
            },
            Patch: null,
            Error: null);
    }

    public static SpeakerEditResult SplitSpeakers(
        EffectiveCue cue,
        double atSeconds,
        string? firstName,
        bool firstSolo,
        string? secondName,
        bool secondSolo,
        string? secondText,
        SpeakerHint? hint = null,
        ShowManifest? manifest = null,
        bool textMismatch = false,
        bool firstGuest = false,
        bool secondGuest = false)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker.");
        }

        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(secondName))
        {
            return SpeakerEditResult.Fail("Pick a speaker for both parts.");
        }

        if (!TrySplitPoint(cue, atSeconds, out var at, out var error))
        {
            return SpeakerEditResult.Fail(error!);
        }

        var firstLabel = SpeakerNames.Resolve(manifest, firstName);
        if (firstGuest)
        {
            firstLabel = firstLabel with { Guest = true };
        }

        var secondLabel = SpeakerNames.Resolve(manifest, secondName);
        if (secondGuest)
        {
            secondLabel = secondLabel with { Guest = true };
        }
        var split = Split(cue, atSeconds, secondLabel.Speaker, secondText);
        if (!split.Ok)
        {
            return SpeakerEditResult.Fail(split.Error!);
        }

        var first = split.Op!.Parts![0];
        var second = split.Op.Parts[1];
        var decision = new SpeakerDecision
        {
            Action = new SplitSpeaker(),
            CueStart = cue.Identity,
            CueId = Blank(cue.CueId),
            CueEnd = EndOf(cue),
            HintWas = hint?.HintName,
            ConfidenceWas = hint?.Confidence,
            SoloClean = false,
            TextMismatch = textMismatch,
            Parts =
            [
                new SpeakerPart
                {
                    Start = first.Start,
                    End = at,
                    Speaker = firstLabel.Speaker,
                    SpeakerDisplay = firstLabel.Display,
                    CueId = Blank(cue.CueId),
                    Guest = firstLabel.Guest,
                    SoloClean = SpeakerCatalog.AllowsSeed(firstLabel.Speaker) && firstSolo,
                },
                new SpeakerPart
                {
                    Start = second.Start,
                    End = second.End,
                    Speaker = secondLabel.Speaker,
                    SpeakerDisplay = secondLabel.Display,
                    CueId = Blank(cue.CueId) is { } parent ? parent + ".1" : null,
                    Guest = secondLabel.Guest,
                    SoloClean = SpeakerCatalog.AllowsSeed(secondLabel.Speaker) && secondSolo,
                },
            ],
            At = Stamp(),
        };

        var patch = split.Op with
        {
            Parts =
            [
                first with { Name = firstLabel.Speaker, Guest = firstLabel.Guest },
                second with { Name = secondLabel.Speaker, Guest = secondLabel.Guest },
            ],
        };
        return new SpeakerEditResult(decision, patch, null);
    }

    /// <summary>
    /// Rewrites solo_clean on the latest decision. Does not invent a confirm.
    /// </summary>
    public static SpeakerEditResult SetSolo(EffectiveCue cue, SpeakerDecision existing, string? subject, bool soloClean)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker.");
        }

        if (existing.Action is UnsureSpeaker)
        {
            return SpeakerEditResult.Fail("Unsure has no speaker to mark as a seed.");
        }

        if (existing.Action is SplitSpeaker)
        {
            if (existing.Parts is null || existing.Parts.Count == 0)
            {
                return SpeakerEditResult.Fail("This split has no parts.");
            }

            var parts = existing.Parts.ToList();
            var index = 0;
            if (!string.IsNullOrWhiteSpace(subject))
            {
                var found = parts.FindIndex(part => part.Name == subject);
                if (found >= 0)
                {
                    index = found;
                }
            }

            if (!SpeakerCatalog.AllowsSeed(parts[index].Name))
            {
                return SpeakerEditResult.Fail($"{parts[index].Name} is not an enrollment seed.");
            }

            parts[index] = parts[index] with { SoloClean = soloClean };
            return new SpeakerEditResult(
                existing with { Parts = parts, SoloClean = false, At = Stamp() },
                null,
                null);
        }

        var name = existing.Name ?? subject;
        if (!SpeakerCatalog.AllowsSeed(name))
        {
            return SpeakerEditResult.Fail($"{name} is not an enrollment seed.");
        }

        return new SpeakerEditResult(existing with { SoloClean = soloClean, At = Stamp() }, null, null);
    }

    public static SpeakerEditResult SetTextMismatch(SpeakerDecision existing, bool mismatch) =>
        new(existing with { TextMismatch = mismatch, At = Stamp() }, null, null);

    public static SpeakerEditResult SetSpeakerNote(SpeakerDecision existing, string note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return SpeakerEditResult.Fail("Enter the speaker note.");
        }

        return new SpeakerEditResult(existing with { Note = note.Trim(), At = Stamp() }, null, null);
    }

    public static SpeakerNoteDeletion DeleteSpeakerNote(SpeakerDecision existing) =>
        new()
        {
            CueStart = existing.CueStart,
            CueId = string.IsNullOrEmpty(existing.CueId) ? null : existing.CueId,
            Note = existing.Note,
            At = Stamp(),
        };

    private static SpeakerEditResult Speaker(
        EffectiveCue cue,
        SpeakerAction action,
        string name,
        bool soloClean,
        SpeakerHint? hint,
        ShowManifest? manifest,
        bool textMismatch,
        bool guest = false,
        string? note = null)
    {
        var label = SpeakerNames.Resolve(manifest, name);
        if (guest)
        {
            label = label with { Guest = true };
        }

        var offCast = !label.Guest && !SpeakerCatalog.InCast(manifest, label.Speaker);
        var spoken = SetSpeaker(cue, label.Speaker, label.Guest, offCast);
        return new SpeakerEditResult(
            new SpeakerDecision
            {
                Action = action,
                CueStart = cue.Identity,
                CueId = Blank(cue.CueId),
                CueEnd = EndOf(cue),
                Speaker = label.Speaker,
                SpeakerDisplay = label.Display,
                Guest = label.Guest,
                OffCast = offCast,
                SoloClean = SpeakerCatalog.AllowsSeed(label.Speaker) && soloClean,
                TextMismatch = textMismatch,
                Note = note,
                HintWas = hint?.HintName,
                ConfidenceWas = hint?.Confidence,
                At = Stamp(),
            },
            spoken.Op,
            null);
    }

    private static string EndOf(EffectiveCue cue) =>
        AssClock.TryParse(cue.DisplayEnd, out var cs) ? AssClock.Format(cs) : cue.DisplayEnd;

    private static bool TrySplitPoint(EffectiveCue cue, double atSeconds, out string at, out string? error)
    {
        at = AssClock.FromSeconds(atSeconds);
        var atCs = AssClock.Parse(at);
        var startCs = AssClock.Parse(cue.DisplayStart);
        var endCs = AssClock.Parse(cue.DisplayEnd);
        if (atCs <= startCs || atCs >= endCs)
        {
            error = "Place the playhead inside the cue to split it.";
            return false;
        }

        error = null;
        return true;
    }

    private static PatchOp Preserve(EffectiveCue cue, PatchOp op) => op with
    {
        Layer = cue.Layer,
        Style = cue.Style,
        MarginL = cue.MarginL,
        MarginR = cue.MarginR,
        MarginV = cue.MarginV,
        Effect = cue.Effect,
    };

    private static PatchOp WithOldStart(EffectiveCue cue, PatchOp op) =>
        cue.WasRetimed ? op with { OldStart = cue.Identity } : op;

    private static EditResult Done(PatchOp op) => new(op, null);

    private static PatchOp Id(EffectiveCue cue, PatchOp op) =>
        string.IsNullOrEmpty(cue.CueId) ? op : op with { CueId = cue.CueId };

    private static string? Blank(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string Stamp() =>
        DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
