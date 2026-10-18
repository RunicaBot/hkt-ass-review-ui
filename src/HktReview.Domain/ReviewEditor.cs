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

        return Done(Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.Retime,
            Start = cue.Identity,
            OldStart = cue.Identity,
            NewStart = AssClock.Format(startCs),
            NewEnd = AssClock.Format(endCs),
            At = Stamp(),
        }));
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

    public static EditResult SetText(EffectiveCue cue, string text) =>
        Done(WithOldStart(cue, Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.SetText,
            Start = cue.Identity,
            Text = text,
            At = Stamp(),
        })));

    public static EditResult SetSpeaker(EffectiveCue cue, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return EditResult.Fail("Pick a speaker.");
        }

        return Done(WithOldStart(cue, Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.SetSpeaker,
            Start = cue.Identity,
            Name = name.Trim(),
            At = Stamp(),
        })));
    }

    public static EditResult Delete(EffectiveCue cue) =>
        Done(new PatchOp
        {
            Op = PatchOpKind.Delete,
            Start = cue.Identity,
            OldStart = cue.OldStart,
            At = Stamp(),
        });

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
        return Done(Preserve(cue, new PatchOp
        {
            Op = PatchOpKind.Merge,
            Start = cue.Identity,
            OldStart = cue.WasRetimed || moved ? cue.Identity : null,
            WithStart = next.Identity,
            NewStart = AssClock.Format(startCs),
            NewEnd = AssClock.Format(endCs),
            Text = JoinText(cue.Text, next.Text),
            At = Stamp(),
        }));
    }

    public static EditResult Split(EffectiveCue cue, double atSeconds, string? partName, string? partText)
    {
        if (!TrySplitPoint(cue, atSeconds, out var at, out var error))
        {
            return EditResult.Fail(error!);
        }

        return Done(new PatchOp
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
                    Name = cue.Name,
                    Text = cue.Text,
                },
                new PatchPart
                {
                    Start = at,
                    End = AssClock.Canonical(cue.DisplayEnd),
                    Name = string.IsNullOrWhiteSpace(partName) ? cue.Name : partName.Trim(),
                    Text = partText ?? "",
                },
            ],
            At = Stamp(),
        });
    }

    public static EditResult Insert(
        IReadOnlyList<EffectiveCue> cues,
        IReadOnlySet<string> spentIdentities,
        double atSeconds,
        string text,
        string name,
        bool note)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return EditResult.Fail("Enter the text to insert.");
        }

        if (!note && string.IsNullOrWhiteSpace(name))
        {
            return EditResult.Fail("Pick a speaker for the new line.");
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
            Name = note ? "Note" : name.Trim(),
            MarginL = 0,
            MarginR = 0,
            MarginV = 0,
            Effect = "",
            Text = body,
            At = Stamp(),
        });
    }

    public static SpeakerEditResult Confirm(
        EffectiveCue cue,
        SpeakerHint? hint,
        bool soloClean,
        ShowManifest? manifest = null,
        bool textMismatch = false)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker.");
        }

        if (hint is null || string.IsNullOrWhiteSpace(hint.HintName))
        {
            return SpeakerEditResult.Fail("This cue has no hint to confirm.");
        }

        return Speaker(cue, SpeakerAction.Confirm, hint.HintName, soloClean, hint, manifest, textMismatch);
    }

    public static SpeakerEditResult Fix(
        EffectiveCue cue,
        string? name,
        bool soloClean,
        SpeakerHint? hint = null,
        ShowManifest? manifest = null,
        bool textMismatch = false)
    {
        if (cue.Kind == CueKind.Note)
        {
            return SpeakerEditResult.Fail("Notes do not take a speaker.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return SpeakerEditResult.Fail("Pick a speaker.");
        }

        return Speaker(cue, SpeakerAction.Fix, name.Trim(), soloClean, hint, manifest, textMismatch);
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
                Action = SpeakerAction.Unsure,
                CueStart = cue.Identity,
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
        bool textMismatch = false)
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
        var secondLabel = SpeakerNames.Resolve(manifest, secondName);
        var split = Split(cue, atSeconds, secondLabel.Speaker, secondText);
        if (!split.Ok)
        {
            return SpeakerEditResult.Fail(split.Error!);
        }

        var first = split.Op!.Parts![0];
        var second = split.Op.Parts[1];
        var decision = new SpeakerDecision
        {
            Action = SpeakerAction.Split,
            CueStart = cue.Identity,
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
                    SoloClean = SpeakerCatalog.AllowsSeed(firstLabel.Speaker) && firstSolo,
                },
                new SpeakerPart
                {
                    Start = second.Start,
                    End = second.End,
                    Speaker = secondLabel.Speaker,
                    SpeakerDisplay = secondLabel.Display,
                    SoloClean = SpeakerCatalog.AllowsSeed(secondLabel.Speaker) && secondSolo,
                },
            ],
            At = Stamp(),
        };

        var patch = split.Op with
        {
            Parts =
            [
                first with { Name = firstLabel.Speaker },
                second with { Name = secondLabel.Speaker },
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

        if (existing.Action == SpeakerAction.Unsure)
        {
            return SpeakerEditResult.Fail("Unsure has no speaker to mark as a seed.");
        }

        if (existing.Action == SpeakerAction.Split)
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

    private static SpeakerEditResult Speaker(
        EffectiveCue cue,
        SpeakerAction action,
        string name,
        bool soloClean,
        SpeakerHint? hint,
        ShowManifest? manifest,
        bool textMismatch)
    {
        var label = SpeakerNames.Resolve(manifest, name);
        var spoken = SetSpeaker(cue, label.Speaker);
        return new SpeakerEditResult(
            new SpeakerDecision
            {
                Action = action,
                CueStart = cue.Identity,
                CueEnd = EndOf(cue),
                Speaker = label.Speaker,
                SpeakerDisplay = label.Display,
                SoloClean = SpeakerCatalog.AllowsSeed(label.Speaker) && soloClean,
                TextMismatch = textMismatch,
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

    private static string JoinText(string left, string right)
    {
        if (string.IsNullOrEmpty(left))
        {
            return right;
        }

        if (string.IsNullOrEmpty(right))
        {
            return left;
        }

        if (char.IsWhiteSpace(left[^1]) || char.IsWhiteSpace(right[0]))
        {
            return left + right;
        }

        return left + " " + right;
    }

    private static EditResult Done(PatchOp op) => new(op, null);

    private static string Stamp() =>
        DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
