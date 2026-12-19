using System.Collections.Specialized;
using System.Text.Json;
using HktReview.App;
using HktReview.Domain;
using HktReview.IO;
using Xunit;

namespace HktReview.Tests;

public class ReviewTests
{
    [Fact]
    public void ParsesSampleAssWithoutRewritingIt()
    {
        var assPath = Path.Combine(RepoRoot(), "samples", "one-show", "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        var cues = new AssDialogueReader().Read(assPath);

        Assert.Equal(5, cues.Count);
        Assert.Equal("Hello, everyone.", cues[0].Text);
        Assert.Equal("Kokoha Eguchi", cues[0].Name);
        Assert.Equal(@"{\i1}Over here.{\i0}", cues[1].Text);
        Assert.Equal(CueKind.Note, cues[2].Kind);
        Assert.Equal(@"{\an8}Top note", cues[2].Text);
        Assert.Equal(CueKind.Speech, cues[3].Kind);
        Assert.Equal(before, File.ReadAllBytes(assPath));
    }

    [Fact]
    public void CanonicalTimesMatchAcrossPadding()
    {
        Assert.True(AssClock.SameInstant("00:00:01.00", "0:00:01.00"));
        Assert.Equal("0:00:01.20", AssClock.FromSeconds(1.2));
        Assert.Equal("1:02:03.40", AssClock.Canonical("1:02:03.40"));
        Assert.Equal(62.3, AssClock.ToSeconds("0:01:02.30"), 3);
    }

    [Fact]
    public void RetimeKeepsIdentityAndLaterTextCarriesOldStart()
    {
        var cue = Only("0:00:01.00", "0:00:03.20", "Kokoha Eguchi", "Hello, everyone.");
        var shifted = ReviewEditor.Shift(cue, 0.10);
        Assert.True(shifted.Ok);
        Assert.Equal("0:00:01.00", shifted.Op!.Start);
        Assert.Equal("0:00:01.00", shifted.Op.OldStart);
        Assert.Equal("0:00:01.10", shifted.Op.NewStart);

        var folded = CueFold.Apply([Sample(cue)], [shifted.Op]).Cues[0];
        Assert.Equal("0:00:01.00", folded.Identity);
        Assert.Equal("0:00:01.10", folded.DisplayStart);
        Assert.True(folded.WasRetimed);

        var edge = ReviewEditor.NudgeEdge(cue, start: true, -0.10);
        Assert.Equal("0:00:00.90", edge.Op!.NewStart);
        Assert.Equal("0:00:03.20", edge.Op.NewEnd);
        Assert.Equal(PatchOpKind.Retime, edge.Op.Op);
        Assert.False(ReviewEditor.NudgeEdge(cue, start: true, 5).Ok);
        Assert.False(ReviewEditor.NudgeEdge(cue, start: false, -5).Ok);

        var text = ReviewEditor.SetText(folded, "Hello, everyone.");
        Assert.Equal("0:00:01.00", text.Op!.OldStart);
        Assert.Equal("Default", text.Op.Style);
        Assert.Contains(@"", text.Op.Text);
    }

    [Fact]
    public void MergeSplitDeleteAndInsertFollowThePatchRules()
    {
        var cues = new AssDialogueReader().Read(Path.Combine(RepoRoot(), "samples", "one-show", "sample.en.ass"));
        var live = CueFold.Apply(cues, []).Cues;
        var merge = ReviewEditor.Merge(live[0], live[1]);
        Assert.Equal(live[1].Identity, merge.Op!.WithStart);
        Assert.Equal("Hello, everyone.", merge.Op.Text);
        Assert.Equal(@"{\i1}Over here.{\i0}", merge.Op.AbsorbedText);
        Assert.Equal("drop", merge.Op.AbsorbedAction);
        Assert.Equal(live[0].CueId, merge.Op.CueId);
        Assert.Equal(live[1].CueId, merge.Op.WithCueId);

        var merged = CueFold.Apply(cues, [merge.Op]);
        Assert.DoesNotContain(merged.Cues, cue => cue.Identity == live[1].Identity);
        Assert.Equal("Hello, everyone.", merged.Cues.Single(cue => cue.Identity == live[0].Identity).Text);
        Assert.Equal(4, merged.Cues.Count);

        var splitTarget = merged.Cues.Single(cue => cue.Identity == "0:00:08.00");
        var split = ReviewEditor.Split(splitTarget, 9, "Yuka Eura", "From the right.");
        Assert.True(split.Ok);
        var splitFold = CueFold.Apply(cues, [merge.Op, split.Op!]);
        var parts = splitFold.Cues.Where(cue => cue.DisplayStartSeconds >= 8 && cue.DisplayStartSeconds < 10).ToList();
        Assert.Equal(2, parts.Count);
        Assert.Equal("0:00:08.00", parts[0].Identity);
        Assert.Equal("0:00:09.00", parts[1].Identity);

        var deleted = ReviewEditor.Delete(splitFold.Cues.Single(cue => cue.Kind == CueKind.Note));
        var afterDelete = CueFold.Apply(cues, [merge.Op, split.Op!, deleted.Op!]);
        Assert.DoesNotContain(afterDelete.Cues, cue => cue.Kind == CueKind.Note);
        var again = new PatchOp { Op = PatchOpKind.SetText, Start = deleted.Op!.Start, Text = "nope" };
        var warned = CueFold.Apply(cues, [merge.Op, split.Op!, deleted.Op, again]);
        Assert.Contains(warned.Warnings, warning => warning.Contains(deleted.Op.Start, StringComparison.Ordinal));

        var insert = ReviewEditor.Insert(afterDelete.Cues, afterDelete.SpentIdentities, 12, "Cheer.", "Crowd", note: false);
        Assert.True(insert.Ok);
        Assert.Equal("0:00:12.00", insert.Op!.Start);
        Assert.Null(insert.Op.OldStart);
        var shown = CueFold.Apply(cues, [merge.Op, split.Op!, deleted.Op, insert.Op]).Cues;
        Assert.Contains(shown, cue => cue.Identity == "0:00:12.00");
        var collision = ReviewEditor.Insert(shown, afterDelete.SpentIdentities, 12, "Again", "Crowd", note: false);
        Assert.False(collision.Ok);
    }

    [Fact]
    public void AppendIsJsonlAndLeavesTheAssUntouched()
    {
        var directory = CopySample();
        var assPath = Path.Combine(directory, "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        var reader = new AssDialogueReader();
        var cues = reader.Read(assPath);
        var log = new SubtitlePatchLog();
        var first = CueFold.Apply(cues, []).Cues[0];
        log.Append(directory, ReviewEditor.SetSpeaker(first, "Kokoha Fujino").Op!);
        log.Append(directory, ReviewEditor.SetText(first, "Hello, everyone.").Op!);

        var patchPath = Path.Combine(directory, ShowPaths.SubtitlePatch);
        var lines = File.ReadAllLines(patchPath);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("{\"record\":\"header\"", lines[0]);
        Assert.Contains("\"ass_file\":null", lines[0]);
        Assert.Contains("\"show_id\":null", lines[0]);
        Assert.StartsWith("{\"op\":\"set_speaker\"", lines[1]);
        Assert.Contains("\"name\":\"Kokoha Fujino\"", lines[1]);
        Assert.Contains("\"cue_id\":\"0\"", lines[1]);
        Assert.StartsWith("{\"op\":\"set_text\"", lines[2]);
        var history = File.ReadAllLines(Path.Combine(directory, ShowPaths.SubtitleHistory));
        Assert.Equal(2, history.Length);
        Assert.Equal(before, File.ReadAllBytes(assPath));

        var arrayDir = CopySample();
        File.WriteAllText(
            Path.Combine(arrayDir, ShowPaths.LegacySubtitlePatch),
            "[{\"op\":\"delete\",\"start\":\"0:00:05.00\"}]");
        var folded = CueFold.Apply(reader.Read(Path.Combine(arrayDir, "sample.en.ass")), new SubtitlePatchLog().Read(arrayDir));
        Assert.DoesNotContain(folded.Cues, cue => cue.Identity == "0:00:05.00");
        Assert.False(File.Exists(Path.Combine(arrayDir, ShowPaths.LegacySubtitlePatch)));
        Assert.True(File.Exists(Path.Combine(arrayDir, ShowPaths.SubtitlePatch)));
    }

    [Fact]
    public void SpeakerActionsAppendAndDoNotRewriteAss()
    {
        var directory = CopySample();
        var assPath = Path.Combine(directory, "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        var cues = CueFold.Apply(new AssDialogueReader().Read(assPath), []).Cues;
        var hints = new SpeakerHintSource().Load(directory);
        var join = HintJoin.Index(hints, cues);
        var cue = cues[0];
        var hint = HintJoin.ForCue(join.ByCanonicalStart, cue);
        var confirm = ReviewEditor.Confirm(cue, hint, soloClean: false);
        Assert.Equal(new ConfirmSpeaker(), confirm.Decision!.Action);
        Assert.Equal("Kokoha Fujino", confirm.Decision.Name);
        Assert.Equal("Kokoha Fujino", confirm.Decision.Speaker);
        Assert.Equal("0:00:03.20", confirm.Decision.CueEnd);
        Assert.Equal("Kokoha Fujino", confirm.Decision.HintWas);
        Assert.Equal(HintConfidence.Medium, confirm.Decision.ConfidenceWas);
        Assert.False(confirm.Decision.SoloClean);
        Assert.Equal(PatchOpKind.SetSpeaker, confirm.Patch!.Op);
        Assert.False(ReviewEditor.Fix(cue, "Crowd", true, hint).Decision!.SoloClean);

        var decisions = new SpeakerDecisionLog();
        var patches = new SubtitlePatchLog();
        decisions.Append(directory, confirm.Decision);
        patches.Append(directory, confirm.Patch);
        decisions.Append(directory, ReviewEditor.Unsure(cues[4]).Decision!);
        decisions.Append(directory, ReviewEditor.Fix(cues[4], "Yuka Eura", soloClean: true).Decision!);

        var latest = SpeakerDecisions.LatestByCue(decisions.Read(directory));
        Assert.Equal(new FixedSpeaker(), SpeakerDecisions.ForCue(latest, cues[4].Identity)!.Action);
        Assert.True(SpeakerDecisions.ForCue(latest, cues[4].Identity)!.SoloClean);
        var written = File.ReadAllLines(Path.Combine(directory, ShowPaths.SpeakerDecisions));
        Assert.StartsWith("{\"record\":\"header\"", written[0]);
        Assert.Contains("\"show_id\":null", written[0]);
        Assert.Contains("\"hints_file\":null", written[0]);
        Assert.Contains("\"hints_sha256\":null", written[0]);
        var confirmLine = written.Single(line => line.Contains("\"action\":\"confirm\""));
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", confirmLine);
        Assert.Contains("\"cue_end\":\"0:00:03.20\"", confirmLine);
        Assert.Contains("\"hint_was\":\"Kokoha Fujino\"", confirmLine);
        Assert.Contains("\"confidence_was\":\"medium\"", confirmLine);
        Assert.Contains("\"solo_clean\":false", confirmLine);
        Assert.Contains("\"text_mismatch\":false", confirmLine);
        Assert.DoesNotContain("\"name\":", confirmLine);
        var history = File.ReadAllLines(Path.Combine(directory, ShowPaths.SpeakerHistory));
        var unsureLine = history.Single(line => line.Contains("\"action\":\"unsure\""));
        Assert.Contains("\"solo_clean\":false", unsureLine);
        Assert.Contains("\"text_mismatch\":false", unsureLine);
        Assert.Contains("\"cue_end\":", unsureLine);
        Assert.Contains("\"hint_was\":null", unsureLine);
        Assert.Contains("\"confidence_was\":null", unsureLine);
        Assert.DoesNotContain("unsure", string.Join('\n', written.Skip(1)));
        Assert.Equal(before, File.ReadAllBytes(assPath));

        var legacy = JsonSerializer.Deserialize<SpeakerDecision>(
            """{"action":"fix","cue_start":"0:00:01.00","name":"Kokoha Eguchi","solo_clean":true}""",
            ReviewJson.Options);
        Assert.Equal("Kokoha Eguchi", legacy!.Name);
        Assert.Null(legacy.Speaker);
        var legacyPart = JsonSerializer.Deserialize<SpeakerPart>(
            """{"start":"0:00:01.00","end":"0:00:02.00","name":"Kokoha Eguchi","solo_clean":false}""",
            ReviewJson.Options);
        Assert.Equal("Kokoha Eguchi", legacyPart!.Name);
    }

    [Fact]
    public void PickerKeepsKokohaAndYukaPairsDistinct()
    {
        var manifest = new ShowManifestReader().Read(Path.Combine(RepoRoot(), "samples", "one-show"));
        var entries = SpeakerCatalog.PickerEntries(manifest, []);

        Assert.Contains("Kokoha Eguchi", entries);
        Assert.Contains("Kokoha Fujino", entries);
        Assert.Contains("Yuka Akiyoshi", entries);
        Assert.Contains("Yuka Eura", entries);
        Assert.Contains("Crowd", entries);
        Assert.Contains("All", entries);
        Assert.Contains("Multiple", entries);
        Assert.Contains("Unknown", entries);
        var listed = entries.ToList();
        Assert.True(listed.IndexOf("All") < listed.IndexOf("Multiple"));
        Assert.True(listed.IndexOf("Multiple") < listed.IndexOf("Crowd"));
        Assert.False(SpeakerCatalog.AllowsSeed("All"));
        Assert.False(SpeakerCatalog.AllowsSeed("Multiple"));
        Assert.False(SpeakerCatalog.AllowsSeed("Crowd"));
        Assert.False(SpeakerCatalog.AllowsSeed("Member"));
        Assert.True(SpeakerCatalog.AllowsSeed("Kokoha Eguchi"));
        Assert.True(SpeakerCatalog.AllowsSeed("MC"));
        Assert.True(SpeakerCatalog.AllowsSeed("Guest:MC"));
        Assert.DoesNotContain("Member", entries);
        Assert.DoesNotContain("Note", entries);
        Assert.Contains("Stagehand", SpeakerCatalog.PickerEntries(manifest, ["Stagehand", "Guest:MC"]));
        Assert.DoesNotContain("Guest:MC", SpeakerCatalog.PickerEntries(manifest, ["Guest:MC"]));
        Assert.Null(SpeakerCatalog.PairWarning(manifest));
        Assert.Equal(("MC", true), SpeakerCatalog.ParseGuest("MC"));
        Assert.Equal(("MC", true), SpeakerCatalog.ParseGuest("Guest:MC"));
        Assert.Null(SpeakerCatalog.ParseGuest("  "));
    }

    [Fact]
    public void SpeakerGridKeepsOrderAndMovesByColumn()
    {
        var names = new[]
        {
            "Kokoha Eguchi", "Kokoha Fujino", "Yuka Akiyoshi", "Yuka Eura",
            "All", "Multiple", "Crowd", "Unknown",
        };
        Assert.Equal(names, SpeakerGridLayout.Matching(names, null));
        Assert.Equal(["Yuka Akiyoshi", "Yuka Eura"], SpeakerGridLayout.Matching(names, "yuka"));
        Assert.Equal(["All"], SpeakerGridLayout.Matching(names, "all"));

        Assert.Equal(5, SpeakerGridLayout.ColumnCount(1240, 40));
        Assert.Equal(3, SpeakerGridLayout.ColumnCount(700, 40));
        Assert.Equal(2, SpeakerGridLayout.ColumnCount(1240, 2));

        const int columns = 4;
        Assert.Equal(4, SpeakerGridLayout.Move(0, names.Length, columns, SpeakerGridMove.Down));
        Assert.Equal(1, SpeakerGridLayout.Move(0, names.Length, columns, SpeakerGridMove.Right));
        Assert.Equal(0, SpeakerGridLayout.Move(0, names.Length, columns, SpeakerGridMove.Up));
        Assert.Equal(4, SpeakerGridLayout.Move(5, names.Length, columns, SpeakerGridMove.Left));
        Assert.Equal(names.Length - 1, SpeakerGridLayout.Move(names.Length - 1, names.Length, columns, SpeakerGridMove.Right));
    }

    [Fact]
    public void LoadsHintsFromJsonAndFallsBackToTsv()
    {
        var directory = CopySample();
        var hints = new SpeakerHintSource().Load(directory);
        Assert.Equal(2, hints.Count);
        Assert.Equal(HintConfidence.Medium, hints[0].Confidence);
        Assert.Equal("こんにちは", hints[0].JaText);

        File.WriteAllText(Path.Combine(directory, "diarization", "speaker_hints.json"), "{not json");
        var fromTsv = new SpeakerHintSource().Load(directory);
        Assert.Equal("Kokoha Fujino", fromTsv[0].HintName);

        var numberDir = CopySample();
        File.Delete(Path.Combine(numberDir, "diarization", "speaker_hints.tsv"));
        File.WriteAllText(
            Path.Combine(numberDir, "diarization", "speaker_hints.json"),
            """[{"start":"0:00:01.00","end":"0:00:02.00","segment":7,"current_tag":"A","ja_text":"x","hint_name":"Kokoha Eguchi","confidence":"high"}]""");
        var numeric = new SpeakerHintSource().Load(numberDir);
        Assert.Equal("7", numeric[0].Segment);

        var broken = CopySample();
        File.WriteAllText(Path.Combine(broken, "diarization", "speaker_hints.tsv"), "start\tend\n0:00:01.00\t0:00:02.00\n");
        File.Delete(Path.Combine(broken, "diarization", "speaker_hints.json"));
        var error = Assert.Throws<HintFormatException>(() => new SpeakerHintSource().Load(broken));
        Assert.Equal("segment", error.Column);
    }

    [Fact]
    public void InsertNoteKeepsAn8AndRefusesASpentStart()
    {
        var cue = Only("0:00:01.00", "0:00:02.00", "Crowd", "Hi");
        var note = ReviewEditor.Insert([], new HashSet<string>(), 3, "Top", "Ignored", note: true);
        Assert.Equal("Note", note.Op!.Name);
        Assert.Equal("Note", note.Op.Style);
        Assert.StartsWith(@"{\an8}", note.Op.Text);

        var deleted = ReviewEditor.Delete(cue);
        var spent = CueFold.Apply([Sample(cue)], [deleted.Op!]);
        var reuse = ReviewEditor.Insert(spent.Cues, spent.SpentIdentities, 1, "Again", "Crowd", note: false);
        Assert.False(reuse.Ok);
    }

    [Fact]
    public void PatchRoundTripUsesSnakeCaseOpNames()
    {
        var op = new PatchOp
        {
            Op = PatchOpKind.Retime,
            Start = "0:00:01.00",
            OldStart = "0:00:01.00",
            NewStart = "0:00:01.20",
            NewEnd = "0:00:03.40",
        };
        var json = JsonSerializer.Serialize(op, ReviewJson.Options);
        Assert.Contains("\"op\":\"retime\"", json);
        Assert.Contains("\"old_start\":\"0:00:01.00\"", json);
        var read = JsonSerializer.Deserialize<PatchOp>(json, ReviewJson.Options);
        Assert.Equal(PatchOpKind.Retime, read!.Op);
    }

    [Fact]
    public void ViewModelAppendsEditsWithoutTouchingAss()
    {
        var directory = CopySample();
        var assPath = Path.Combine(directory, "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        var clock = new FakeClock { PositionSeconds = 1.5, DurationSeconds = 12 };
        var view = new MainWindowViewModel(
            clock,
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(directory, "session.json")));

        view.OpenPack(directory);
        var video = Path.Combine(directory, "lod.mp4");
        File.WriteAllBytes(video, [0]);
        view.OpenVideo(video);
        Assert.Equal(5, view.Rows.Count);
        Assert.Contains("Kokoha Eguchi", view.Speakers);
        Assert.Contains("Kokoha Fujino", view.Speakers);
        Assert.Contains("Yuka Akiyoshi", view.Speakers);
        Assert.Contains("Yuka Eura", view.Speakers);
        Assert.Equal("Hints: 2 loaded", view.HintStatus);

        view.Selected = view.Rows[0];
        Assert.Equal(1, clock.PositionSeconds);
        view.EditorText = "Hello, everyone!";
        view.SetTextCommand.Execute(null);
        Assert.Equal("Hello, everyone!", view.Rows.Single(row => row.Cue.Identity == "0:00:01.00").Text);

        view.Selected = view.Rows.Single(row => row.Cue.Identity == "0:00:08.00");
        view.SelectedSpeaker = "Yuka Eura";
        view.SoloClean = true;
        view.FixCommand.Execute(null);
        Assert.Equal("Yuka Eura", view.Rows.Single(row => row.Cue.Identity == "0:00:08.00").Cue.Name);

        view.Selected = view.Rows[0];
        view.ConfirmCommand.Execute(null);
        Assert.Equal("Kokoha Fujino", view.Rows.Single(row => row.Cue.Identity == "0:00:01.00").Cue.Name);

        var patch = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch));
        var decisions = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
        Assert.Contains("\"op\":\"set_text\"", patch);
        Assert.Contains("\"op\":\"set_speaker\"", patch);
        Assert.Contains("\"action\":\"fix\"", decisions);
        Assert.Contains("\"solo_clean\":true", decisions);
        Assert.Contains("Yuka Eura", decisions);
        Assert.Equal(before, File.ReadAllBytes(assPath));
    }

    [Fact]
    public void SpotCheckIsAStableSampleOfHighHints()
    {
        var cues = Enumerable.Range(0, 20).Select(index => new EffectiveCue(
            $"0:00:{index:00}.00",
            index,
            0,
            0,
            $"0:00:{index:00}.00",
            $"0:00:{index:00}.40",
            "Default",
            "Member",
            0,
            0,
            0,
            "",
            "line",
            CueKind.Speech,
            false)).ToList();
        cues[3] = cues[3] with { Identity = "0:00:03.00" };
        SpeakerHint Hint(EffectiveCue cue, HintConfidence confidence) => new()
        {
            Start = cue.DisplayStart,
            End = cue.DisplayEnd,
            Segment = "1",
            CurrentTag = "A",
            JaText = "",
            HintName = "Kokoha Eguchi",
            Confidence = confidence,
        };

        var high = cues.Select(cue => Hint(cue, cue.Order == 3 ? HintConfidence.Unsure : HintConfidence.High)).ToList();
        SpeakerHint? Lookup(EffectiveCue cue) => high.First(hint => hint.Start == cue.DisplayStart);

        var first = CueQueue.VisibleIndexes(cues, Lookup, CueQueueMode.SpotCheck, "sample-show");
        var second = CueQueue.VisibleIndexes(cues, Lookup, CueQueueMode.SpotCheck, "sample-show");
        Assert.Equal(15, first.Count);
        Assert.Equal(first, second);
        Assert.Equal(first.OrderBy(index => index), first);
        Assert.DoesNotContain(3, first);
        Assert.NotEqual(first, CueQueue.VisibleIndexes(cues, Lookup, CueQueueMode.SpotCheck, "other-show"));

        var unsure = CueQueue.VisibleIndexes(cues, Lookup, CueQueueMode.Unsure, "sample-show");
        Assert.Equal([3], unsure);

        var everyHigh = CueQueue.VisibleIndexes(cues, Lookup, CueQueueMode.High, "sample-show");
        Assert.Equal(19, everyHigh.Count);
        Assert.DoesNotContain(3, everyHigh);
        Assert.Equal(everyHigh.OrderBy(index => index), everyHigh);
        Assert.Empty(CueQueue.VisibleIndexes(cues, Lookup, CueQueueMode.Medium, "sample-show"));
    }

    [Fact]
    public void HintConfidenceMatchesHighAndMediumIgnoringCase()
    {
        var directory = CopySample();
        File.Delete(Path.Combine(directory, "diarization", "speaker_hints.json"));
        File.WriteAllText(
            Path.Combine(directory, "diarization", "speaker_hints.tsv"),
            "start\tend\tsegment\tcurrent_tag\tja_text\thint_name\tconfidence\ttop_cos\tmargin\trunner_up\n"
            + "0:00:01.00\t0:00:03.20\t1\tA\t\tKokoha Fujino\tHIGH\t0.90\t0.10\tKokoha Eguchi\n"
            + "0:00:03.20\t0:00:05.00\t2\tA\t\tKokoha Eguchi\tMedium\t0.80\t0.10\tYuka Akiyoshi\n"
            + "0:00:08.00\t0:00:10.00\t3\tA\t\tYuka Akiyoshi\tunsure\t0.50\t0.01\tYuka Eura\n");

        var hints = new SpeakerHintSource().Load(directory);
        Assert.Equal(
            [HintConfidence.High, HintConfidence.Medium, HintConfidence.Unsure],
            hints.Select(hint => hint.Confidence));
    }

    [Fact]
    public void HighAndMediumFiltersListEveryMatchingCue()
    {
        var directory = CopySample();
        File.Delete(Path.Combine(directory, "diarization", "speaker_hints.json"));
        File.WriteAllText(
            Path.Combine(directory, "diarization", "speaker_hints.tsv"),
            "start\tend\tsegment\tcurrent_tag\tja_text\thint_name\tconfidence\ttop_cos\tmargin\trunner_up\n"
            + "0:00:01.00\t0:00:03.20\t1\tA\t\tKokoha Fujino\tHIGH\t0.90\t0.10\tKokoha Eguchi\n"
            + "0:00:03.20\t0:00:05.00\t2\tA\t\tKokoha Eguchi\tMedium\t0.80\t0.10\tYuka Akiyoshi\n"
            + "0:00:08.00\t0:00:10.00\t3\tA\t\tYuka Akiyoshi\thigh\t0.90\t0.20\tYuka Eura\n"
            + "0:00:10.00\t0:00:12.00\t4\tA\t\tYuka Eura\tMEDIUM\t0.70\t0.10\tYuka Akiyoshi\n");
        var time = new ManualTime();
        var clock = new FakeClock { IsPlaying = true, PositionSeconds = 8.2, DurationSeconds = 12 };
        var view = new MainWindowViewModel(
            clock,
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(directory, "session.json")),
            time);
        view.OpenPack(directory);
        var video = Path.Combine(directory, "lod.mp4");
        File.WriteAllBytes(video, [0]);
        view.OpenVideo(video);

        var highRow = view.Rows.Single(row => row.Cue.Identity == "0:00:08.00");
        view.Selected = highRow;
        var seeks = clock.SeekCount;

        view.ShowHighCommand.Execute(null);

        Assert.Equal(CueQueueMode.High, view.QueueMode);
        Assert.Equal(["0:00:01.00", "0:00:08.00"], view.VisibleRows.Select(row => row.Cue.Identity));
        Assert.Equal("High: 2", view.QueueLabel);
        Assert.Same(highRow, view.Selected);
        Assert.Equal(seeks, clock.SeekCount);

        view.PreviousCueCommand.Execute(null);
        Assert.Equal("0:00:01.00", view.Selected!.Cue.Identity);
        view.NextCueCommand.Execute(null);
        Assert.Same(highRow, view.Selected);

        view.ShowMediumCommand.Execute(null);

        Assert.Equal(["0:00:03.20", "0:00:10.00"], view.VisibleRows.Select(row => row.Cue.Identity));
        Assert.Equal("Medium: 2", view.QueueLabel);
        Assert.Equal("0:00:03.20", view.Selected!.Cue.Identity);
        Assert.Equal(seeks + 2, clock.SeekCount);

        time.Advance(TimeSpan.FromMilliseconds(800));
        view.SyncPlayhead();

        var follows = 0;
        view.ActiveRowChanged += (_, _) => follows++;
        clock.PositionSeconds = 8.5;
        view.SyncPlayhead();
        Assert.Equal(0, follows);
        Assert.Equal("0:00:03.20", view.Selected.Cue.Identity);

        clock.PositionSeconds = 3.4;
        view.SyncPlayhead();
        Assert.Equal(1, follows);

        view.ConfirmCommand.Execute(null);
        Assert.Equal("0:00:10.00", view.Selected!.Cue.Identity);
        Assert.Equal(CueQueueMode.Medium, view.QueueMode);
    }

    [Fact]
    public void UntouchedMemberIsDistinctFromAReviewedLine()
    {
        var cue = Only("0:00:01.00", "0:00:02.00", "Member", "Hi");
        var row = new CueRow(cue, null);
        Assert.True(row.UntouchedMember);
        Assert.Equal("·", row.ReviewMark);
        row.Update(cue, null, reviewed: true);
        Assert.False(row.UntouchedMember);
        Assert.Equal("✓", row.ReviewMark);
    }

    [Fact]
    public void ConfirmLogsAgreementAndQueuesFilterTheList()
    {
        var (view, _) = OpenView();
        Assert.Equal(5, view.VisibleRows.Count);
        view.Selected = view.Rows[0];
        Assert.False(view.SoloClean);
        Assert.True(view.SoloEnabled);
        view.ToggleSoloClean();
        Assert.True(view.SoloClean);
        view.ConfirmCommand.Execute(null);

        var line = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))[^1];
        Assert.Contains("\"action\":\"confirm\"", line);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", line);
        Assert.Contains("\"hint_was\":\"Kokoha Fujino\"", line);
        Assert.Contains("\"confidence_was\":\"medium\"", line);
        Assert.Contains("\"solo_clean\":true", line);
        Assert.DoesNotContain("\"name\":", line);
        Assert.Contains("\"show_id\":\"sample-show\"", File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions)));
        var confirmed = view.Rows.Single(row => row.Cue.Identity == "0:00:01.00");
        Assert.True(confirmed.Reviewed);
        Assert.Equal("✓S", confirmed.ReviewMark);

        view.SelectedSpeaker = "Crowd";
        Assert.False(view.SoloClean);
        view.ToggleSoloClean();
        Assert.False(view.SoloClean);
        Assert.Contains("not an enrollment seed", view.Status);

        view.SetQueue(CueQueueMode.Unsure);
        Assert.Empty(view.VisibleRows);
        view.SetQueue(CueQueueMode.SpotCheck);
        var spot = view.VisibleRows.Single();
        Assert.Equal("0:00:08.00", spot.Cue.Identity);
        view.SetQueue(CueQueueMode.SpotCheck);
        Assert.Same(spot, view.VisibleRows.Single());
        view.SetQueue(CueQueueMode.All);
        Assert.Equal(5, view.VisibleRows.Count);
    }

    [Fact]
    public void EditingACueKeepsTheRowInstancesAndDoesNotResetTheList()
    {
        var (view, _) = OpenView();
        var resets = 0;
        var structure = 0;
        view.Rows.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                resets++;
            }
        };
        view.RowsStructureChanging += (_, _) => structure++;
        var rows = view.Rows.ToList();

        view.Selected = rows[2];
        view.EditorText = "Changed line";
        view.SetTextCommand.Execute(null);

        Assert.Equal(0, resets);
        Assert.Equal(0, structure);
        Assert.Same(rows[2], view.Selected);
        Assert.Equal(rows, view.Rows);
        Assert.Equal("Changed line", rows[2].Text);
        Assert.Equal("Changed line", view.EditorText);
    }

    [Fact]
    public void DeleteAndSplitReuseTheSurvivingRows()
    {
        var (view, clock) = OpenView();
        var rows = view.Rows.ToList();
        var resets = 0;
        view.Rows.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                resets++;
            }
        };
        var structure = 0;
        view.RowsStructureChanging += (_, _) => structure++;

        view.Selected = rows[1];
        view.DeleteCommand.Execute(null);

        Assert.Equal(0, resets);
        Assert.Equal(1, structure);
        Assert.Equal(4, view.Rows.Count);
        Assert.Same(rows[0], view.Rows[0]);
        Assert.Same(rows[2], view.Rows[1]);
        Assert.Same(rows[3], view.Rows[2]);
        Assert.Same(rows[2], view.Selected);

        view.Selected = view.Rows[0];
        view.SyncPlayhead();
        clock.PositionSeconds = 2;
        var kept = view.Rows[0];
        view.SplitCommand.Execute(null);

        Assert.Equal(0, resets);
        Assert.Same(kept, view.Rows[0]);
        Assert.Same(kept, view.Selected);
        Assert.Equal(5, view.Rows.Count);
        Assert.Equal(2, structure);
    }

    [Fact]
    public void ClickSeekStaysOnTheCueWhenTheClockJumpsAhead()
    {
        var time = new ManualTime();
        var clock = new FakeClock { ReportTarget = false, PositionSeconds = 11, IsPlaying = true };
        var view = OpenView(clock, time).View;
        clock.DuringSeek = _ =>
        {
            clock.PositionSeconds = 80;
            view.SyncPlayhead();
        };

        view.Selected = view.Rows[3];

        Assert.Equal(1, clock.SeekCount);
        Assert.Equal(8, clock.Seeks[0], 3);
        Assert.Equal(8, view.SeekSeconds, 3);
        Assert.Same(view.Rows[3], view.Selected);

        clock.DuringSeek = null;
        clock.PositionSeconds = 11;
        view.SyncPlayhead();
        view.ScrubTo(40);

        Assert.Equal(1, clock.SeekCount);
        Assert.Equal(8, view.SeekSeconds, 3);
        Assert.Same(view.Rows[3], view.Selected);

        view.PreviousCueCommand.Execute(null);

        Assert.Equal("0:00:05.00", view.Selected!.Cue.Identity);
        Assert.Equal(2, clock.SeekCount);
        Assert.Equal(5, clock.Seeks[1], 3);
    }

    [Fact]
    public void ASettledClockIsTrustedAndAScrubSeeksOnce()
    {
        var time = new ManualTime();
        var clock = new FakeClock { ReportTarget = false, PositionSeconds = 0, IsPlaying = true };
        var view = OpenView(clock, time).View;
        view.Selected = view.Rows[0];
        Assert.Equal(1, clock.SeekCount);

        clock.PositionSeconds = 11;
        time.Advance(TimeSpan.FromMilliseconds(800));
        view.SyncPlayhead();

        Assert.Equal(1, clock.SeekCount);
        Assert.Equal(11, view.SeekSeconds, 3);

        view.PreviousCueCommand.Execute(null);
        Assert.Equal("0:00:08.00", view.Selected!.Cue.Identity);

        view.BeginScrub();
        view.ScrubTo(4.5);
        view.ScrubTo(4.5);
        view.EndScrub();
        Assert.Equal(4.5, clock.Seeks[^1], 3);
        Assert.Equal(3, clock.SeekCount);
    }

    [Fact]
    public void PausedSeekThatLandedDoesNotSeekAgainOnResume()
    {
        var time = new ManualTime();
        var clock = new FakeClock { ReportTarget = false, IsPlaying = false, PositionSeconds = 2 };
        var view = OpenView(clock, time).View;
        view.Selected = view.Rows[3];

        Assert.Equal(8, clock.PausedSeekTarget);
        time.Advance(TimeSpan.FromSeconds(2));
        view.SyncPlayhead();
        Assert.Equal(8, view.SeekSeconds, 3);
        Assert.Equal(2, clock.PositionSeconds, 3);

        view.TogglePlay();

        Assert.True(clock.IsPlaying);
        Assert.Null(clock.PausedSeekTarget);
        Assert.Equal(1, clock.SeekCount);
        Assert.Equal(8, view.SeekSeconds, 3);
    }

    [Fact]
    public void PausedSeekThatNeverLandedIsAppliedOnResume()
    {
        var clock = new FakeClock { ReportTarget = false, IsPlaying = false, PositionSeconds = 2 };
        var view = OpenView(clock).View;
        view.Selected = view.Rows[3];
        Assert.Equal(1, clock.SeekCount);
        clock.ForgetAppliedSeek();

        view.TogglePlay();

        Assert.True(clock.IsPlaying);
        Assert.Equal(2, clock.SeekCount);
        Assert.Equal(8, clock.Seeks[1], 3);
    }

    [Fact]
    public void ResumeSeekSkipsWhenTheSameTargetWasAlreadyApplied()
    {
        Assert.True(ResumeSeek.AlreadyThere(lastAppliedMs: 907350, reportedMs: 12000, targetMs: 907350));
        Assert.True(ResumeSeek.AlreadyThere(lastAppliedMs: null, reportedMs: 907200, targetMs: 907350));
        Assert.False(ResumeSeek.AlreadyThere(lastAppliedMs: null, reportedMs: 12000, targetMs: 907350));
        Assert.False(ResumeSeek.AlreadyThere(lastAppliedMs: 1000, reportedMs: 12000, targetMs: 907350));
        Assert.False(ResumeSeek.AlreadyThere(lastAppliedMs: null, reportedMs: -1, targetMs: 907350));
    }

    [Fact]
    public void EndRestart_ClickWhileEndedStaysPausedUntilPlay()
    {
        var end = new EndRestart();
        end.MarkEnded();
        Assert.False(end.SkipSeek(lastAppliedMs: 8000, reportedMs: 8000, targetMs: 8000));

        Assert.True(end.Seek(8, playing: false));
        Assert.False(end.Seek(4, playing: false));
        Assert.Equal(4, end.PendingSeek);
        Assert.False(end.Poll(seekable: false).Completed);

        Assert.False(end.Play(pausedSeekTarget: 8));
        var ready = end.Poll(seekable: true);
        Assert.True(ready.Completed);
        Assert.Equal(4, ready.SeekSeconds);
        Assert.True(ready.Resume);
        Assert.False(end.Ended);
        Assert.True(end.SkipSeek(4000, 4000, 4000));
    }

    [Fact]
    public void EndRestart_ClickWithoutPlayLandsPaused()
    {
        var end = new EndRestart();
        end.MarkEnded();
        Assert.True(end.Seek(8, playing: false));
        var ready = end.Poll(seekable: true);
        Assert.True(ready.Completed);
        Assert.Equal(8, ready.SeekSeconds);
        Assert.False(ready.Resume);
    }

    [Fact]
    public void EndRestart_PauseDuringRestartLandsPaused()
    {
        var end = new EndRestart();
        end.MarkEnded();
        Assert.True(end.Play(3));
        end.HoldPaused();
        var ready = end.Poll(seekable: true);
        Assert.Equal(3, ready.SeekSeconds);
        Assert.False(ready.Resume);
    }

    [Fact]
    public void EndRestart_PlayWithoutAClickStartsPlayback()
    {
        var end = new EndRestart();
        end.MarkEnded();
        Assert.True(end.Play(null));
        var ready = end.Poll(seekable: false);
        Assert.True(ready.Completed);
        Assert.Null(ready.SeekSeconds);
        Assert.True(ready.Resume);
    }

    [Fact]
    public void AfterPlaybackEnds_ClickingALineSeeksAndPlayStartsThere()
    {
        var clock = new FakeClock { IsPlaying = true, PositionSeconds = 12, DurationSeconds = 20 };
        var view = OpenView(clock).View;
        clock.ReachEnd();
        Assert.True(clock.Ended);

        view.Selected = view.Rows[3];

        Assert.False(clock.IsPlaying);
        Assert.Equal(1, clock.RestartCount);
        Assert.Equal(8, clock.PositionSeconds, 3);
        Assert.Equal(1, clock.SeekCount);
        Assert.False(clock.Ended);

        view.TogglePlay();

        Assert.True(clock.IsPlaying);
        Assert.Equal(8, clock.PositionSeconds, 3);
        Assert.Equal(1, clock.SeekCount);
        Assert.Equal(1, clock.RestartCount);
    }

    [Fact]
    public void WarmupHoldsUntilTheFirstFrameAndAFullBufferThenSettles()
    {
        var warmup = new PlaybackWarmup();
        warmup.ObserveFrame(0);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(5_000).Step);
        Assert.Equal(WarmupStep.Wait, warmup.PlayNow().Step);

        warmup.Begin(0);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(100).Step);

        warmup.ObserveFrame(100);
        warmup.ObserveBuffer(40, 150);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(500).Step);
        Assert.False(warmup.BufferReady);

        warmup.ObserveBuffer(100, 200);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(599).Step);
        var ready = warmup.Poll(600);
        Assert.Equal(WarmupStep.Release, ready.Step);
        Assert.Equal("ready", ready.Reason);
        Assert.False(warmup.Active);
        warmup.ObserveFrame(6_000);
        warmup.ObserveBuffer(100, 6_000);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(9_000).Step);
    }

    [Fact]
    public void WarmupPlayStartsImmediatelyAndAMissingPictureTimesOut()
    {
        var warmup = new PlaybackWarmup();
        warmup.Begin(0);
        warmup.ObserveFrame(50);
        var early = warmup.PlayNow();
        Assert.Equal(WarmupStep.Release, early.Step);
        Assert.Equal("play", early.Reason);
        Assert.False(warmup.Active);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(10_000).Step);

        warmup.Begin(0);
        warmup.ObserveFrame(100);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(499).Step);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(500).Step);
        var settled = warmup.Poll(900);
        Assert.Equal("ready", settled.Reason);

        warmup.Begin(0);
        Assert.Equal(WarmupStep.Wait, warmup.Poll(1_999).Step);
        var timedOut = warmup.Poll(2_000);
        Assert.Equal(WarmupStep.Release, timedOut.Step);
        Assert.Equal("timeout", timedOut.Reason);

        warmup.Begin(10);
        var paused = warmup.Cancel();
        Assert.Equal("pause", paused.Reason);
        Assert.False(warmup.Active);
    }

    [Fact]
    public void WarmupFlagIsOffUnlessRequested()
    {
        Assert.False(PlaybackWarmup.IsDisabled([], environment: null));
        Assert.False(PlaybackWarmup.IsDisabled([], environment: "0"));
        Assert.True(PlaybackWarmup.IsDisabled([], environment: "1"));
        Assert.True(PlaybackWarmup.IsDisabled(["--no-warmup"], environment: "0"));
        Assert.True(PlaybackWarmup.IsDisabled(["show", "--no-warmup=1"], environment: null));
        Assert.False(PlaybackWarmup.IsDisabled(["--no-warmup=0"], environment: "1"));
        Assert.False(PlaybackWarmup.IsDisabled(["--no-warmup", "--no-warmup=0"], environment: "1"));
        Assert.Equal(["show", "video.mp4"], PlaybackWarmup.Strip(["show", "--no-warmup", "video.mp4", "--no-warmup=0"]));
    }

    [Fact]
    public void PlayingSeekDoesNotSeekAgainOnResume()
    {
        var clock = new FakeClock { IsPlaying = true, PositionSeconds = 0 };
        var view = OpenView(clock).View;
        view.Selected = view.Rows[3];
        Assert.Null(clock.PausedSeekTarget);

        view.TogglePlay();
        view.TogglePlay();

        Assert.Equal(1, clock.SeekCount);
    }

    [Fact]
    public void ClickingTheSelectedRowSeeksToItsStart()
    {
        var time = new ManualTime();
        var clock = new FakeClock { IsPlaying = true, PositionSeconds = 11 };
        var view = OpenView(clock, time).View;
        var row = view.Rows[3];
        view.Selected = row;
        clock.PositionSeconds = 11;
        time.Advance(TimeSpan.FromMilliseconds(300));

        view.ActivateRow(row);

        Assert.Same(row, view.Selected);
        Assert.Equal(2, clock.SeekCount);
        Assert.Equal(8, clock.Seeks[1], 3);
    }

    [Fact]
    public void StartNudgeAppendsARetimeAndLeavesTheAssAlone()
    {
        var (view, _) = OpenView();
        var assPath = Path.Combine(view.ShowDirectory!, "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        view.Selected = view.Rows[3];
        view.NudgeStartBackCoarseCommand.Execute(null);
        view.NudgeEndForwardFineCommand.Execute(null);

        var patch = new SubtitlePatchLog().Read(view.ShowDirectory!);
        var retime = Assert.Single(patch);
        Assert.Equal(PatchOpKind.Retime, retime.Op);
        Assert.Equal("0:00:07.90", retime.NewStart);
        Assert.Equal("0:00:10.01", retime.NewEnd);
        var history = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitleHistory));
        Assert.Equal(2, history.Length);
        Assert.Contains("\"new_end\":\"0:00:10.00\"", history[0]);
        Assert.Contains("\"new_end\":\"0:00:10.01\"", history[1]);
        var cue = view.Rows.Single(row => row.Cue.Identity == "0:00:08.00").Cue;
        Assert.Equal("0:00:07.90", cue.DisplayStart);
        Assert.Equal("0:00:10.01", cue.DisplayEnd);
        Assert.Equal(before, File.ReadAllBytes(assPath));
    }

    [Fact]
    public void SoftwareDecodingIsTheDefaultAndCanBeTurnedBackOn()
    {
        var defaults = VlcLaunchOptions.Create(null);
        Assert.Contains("--avcodec-hw=none", defaults);
        Assert.Contains("--quiet", defaults);
        Assert.DoesNotContain("--no-audio", defaults);
        if (OperatingSystem.IsLinux())
        {
            Assert.Contains("--aout=alsa", defaults);
        }
        else
        {
            Assert.DoesNotContain(defaults, arg => arg.StartsWith("--aout", StringComparison.Ordinal));
        }
        Assert.Equal("--avcodec-hw=none", VlcLaunchOptions.HardwareArgument("0"));
        Assert.Equal("--avcodec-hw=none", VlcLaunchOptions.HardwareArgument("nope"));
        Assert.Equal("--avcodec-hw=any", VlcLaunchOptions.HardwareArgument("any"));
        Assert.Equal("--avcodec-hw=vaapi", VlcLaunchOptions.HardwareArgument("VAAPI"));
        Assert.Equal("--avcodec-hw=nvdec", VlcLaunchOptions.HardwareArgument("nvdec"));
    }

    [Fact]
    public void AlsaIsTheDefaultAudioOutputAndCanBeOverridden()
    {
        Assert.Equal(OperatingSystem.IsLinux() ? "alsa" : "default", VlcLaunchOptions.ChosenAudioOutput(null));
        Assert.Equal("none", VlcLaunchOptions.ChosenAudioOutput("none"));
        Assert.Equal("pulse", VlcLaunchOptions.ChosenAudioOutput("PULSE"));

        var pulse = VlcLaunchOptions.Resolve(["--aout=pulse"], hardwareEnv: null, audioOutputEnv: null, audioDeviceEnv: null, extraArgsEnv: null);
        Assert.Contains("--aout=pulse", VlcLaunchOptions.Create(null, audioOutput: pulse.AudioOutput));

        var fromEnv = VlcLaunchOptions.Resolve([], hardwareEnv: null, audioOutputEnv: "none", audioDeviceEnv: "hw:0,0", extraArgsEnv: null);
        var silent = VlcLaunchOptions.Create(null, audioOutput: fromEnv.AudioOutput, audioDevice: fromEnv.AudioDevice);
        Assert.Contains("--no-audio", silent);
        Assert.DoesNotContain(silent, arg => arg.Contains("audio-device", StringComparison.Ordinal));

        if (OperatingSystem.IsLinux())
        {
            var deviceOnly = VlcLaunchOptions.Create(null, audioDevice: "hw:1,0");
            Assert.Contains("--aout=alsa", deviceOnly);
            Assert.Contains("--alsa-audio-device=hw:1,0", deviceOnly);
        }
    }

    [Fact]
    public void VideoSplitRemembersAFractionBetweenTheLimits()
    {
        Assert.Equal(0.5, VideoSplit.Normalize(double.NaN));
        Assert.Equal(0.2, VideoSplit.Normalize(0.01));
        Assert.Equal(0.8, VideoSplit.Normalize(2));
        Assert.Equal(0.35, VideoSplit.Normalize(0.35));
        Assert.Equal(0.5, VideoSplit.Fraction(0, 0));
        Assert.Equal(0.25, VideoSplit.Fraction(100, 300), 3);

        var path = Path.Combine(Path.GetTempPath(), "hkt-layout-" + Guid.NewGuid().ToString("N") + ".json");
        var store = new LayoutStore(path);
        Assert.Equal(0.5, store.LoadVideoFraction());
        store.SaveVideoFraction(0.62);
        Assert.Equal(0.62, new LayoutStore(path).LoadVideoFraction(), 3);
        store.SaveVideoFraction(double.NaN);
        Assert.Equal(0.5, new LayoutStore(path).LoadVideoFraction());
        File.WriteAllText(path, "{not json");
        Assert.Equal(0.5, new LayoutStore(path).LoadVideoFraction());
    }

    [Fact]
    public void CanonicalSpeakerExportCollapsesAndStampsTheShow()
    {
        var directory = CopySample();
        var assPath = Path.Combine(directory, "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        var cues = CueFold.Apply(new AssDialogueReader().Read(assPath), []).Cues;
        var hints = new SpeakerHintSource().Load(directory);
        var hint = HintJoin.ForCue(HintJoin.Index(hints, cues).ByCanonicalStart, cues[0]);
        var log = new SpeakerDecisionLog();
        var hash = HintsFingerprint.Sha256Hex(Path.Combine(directory, ShowPaths.HintJson));
        var context = new ExportContext
        {
            ShowId = "sample-show",
            HintsFile = ShowPaths.HintJson,
            HintsSha256 = hash,
            CueOrder = cues.Select(cue => cue.Identity).ToArray(),
        };
        log.Append(directory, ReviewEditor.Confirm(cues[0], hint, soloClean: true).Decision!, context);
        log.Append(directory, ReviewEditor.Unsure(cues[0], hint).Decision!, context);
        log.Append(directory, ReviewEditor.Fix(cues[0], "Yuka Eura", soloClean: false, hint).Decision!, context);

        var canonical = File.ReadAllLines(Path.Combine(directory, ShowPaths.SpeakerDecisions));
        Assert.Equal(2, canonical.Length);
        Assert.Contains("\"record\":\"header\"", canonical[0]);
        Assert.Contains("\"show_id\":\"sample-show\"", canonical[0]);
        Assert.Contains("\"hints_file\":\"" + ShowPaths.HintJson + "\"", canonical[0]);
        Assert.Contains("\"hints_sha256\":\"" + hash + "\"", canonical[0]);
        Assert.Contains("\"action\":\"fix\"", canonical[1]);
        Assert.Contains("\"speaker\":\"Yuka Eura\"", canonical[1]);
        Assert.Contains("\"solo_clean\":false", canonical[1]);
        Assert.Contains("\"hint_was\":\"Kokoha Fujino\"", canonical[1]);
        Assert.Contains("\"confidence_was\":\"medium\"", canonical[1]);
        Assert.Contains("\"cue_end\":\"0:00:03.20\"", canonical[1]);
        Assert.DoesNotContain("confirm", canonical[1]);

        var history = File.ReadAllLines(Path.Combine(directory, ShowPaths.SpeakerHistory));
        Assert.Equal(3, history.Length);
        Assert.Contains("\"action\":\"confirm\"", history[0]);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", history[0]);
        Assert.Equal(before, File.ReadAllBytes(assPath));
        Assert.Equal(new FixedSpeaker(), Assert.Single(log.Read(directory)).Action);

        var patch = Path.Combine(directory, ShowPaths.SubtitlePatch);
        Assert.False(File.Exists(patch));
    }

    [Fact]
    public void LegacySpeakerFileStillLatestWinsAndGainsAHeader()
    {
        var directory = CopySample();
        Directory.CreateDirectory(Path.Combine(directory, "review"));
        var file = Path.Combine(directory, ShowPaths.SpeakerDecisions);
        File.WriteAllText(
            file,
            """
            {"action":"confirm","cue_start":"0:00:01.00","name":"Hiiro","solo_clean":true}
            {"action":"fix","cue_start":"0:00:01.00","name":"Sae","solo_clean":false}
            {"action":"unsure","cue_start":"0:00:08.00"}

            """);
        var log = new SpeakerDecisionLog();
        var before = SpeakerDecisions.LatestByCue(log.Read(directory));
        Assert.Equal("Sae", before["0:00:01.00"].Speaker);
        Assert.False(before["0:00:01.00"].SoloClean);
        Assert.Equal(new UnsureSpeaker(), before["0:00:08.00"].Action);
        Assert.False(before["0:00:08.00"].SoloClean);

        var cue = Only("0:00:08.00", "0:00:10.00", "Member", "Hi");
        var hint = new SpeakerHint
        {
            Start = "0:00:08.00",
            End = "0:00:10.00",
            Segment = "1",
            CurrentTag = "A",
            JaText = "",
            HintName = "Yuka Akiyoshi",
            Confidence = HintConfidence.High,
        };
        log.Append(
            directory,
            ReviewEditor.Confirm(cue, hint, soloClean: true).Decision!,
            new ExportContext
            {
                ShowId = "250510",
                HintsFile = ShowPaths.HintJson,
                HintsSha256 = "abc",
            });

        var lines = File.ReadAllLines(file);
        Assert.Contains("\"show_id\":\"250510\"", lines[0]);
        Assert.Contains("\"hints_sha256\":\"abc\"", lines[0]);
        Assert.Equal(3, lines.Length);
        var body = string.Join('\n', lines.Skip(1));
        Assert.Contains("\"speaker\":\"Sae\"", body);
        Assert.Contains("\"solo_clean\":false", body);
        Assert.Contains("\"action\":\"confirm\"", body);
        Assert.Contains("\"speaker\":\"Yuka Akiyoshi\"", body);
        Assert.Contains("\"hint_was\":\"Yuka Akiyoshi\"", body);
        Assert.DoesNotContain("\"name\":", body);
        var history = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerHistory));
        Assert.Contains("\"name\":\"Hiiro\"", history);
        Assert.Contains("\"action\":\"confirm\"", history);
    }

    [Fact]
    public void FullNamesResolveAndKokohaStaysAmbiguous()
    {
        var manifest = new ShowManifest
        {
            Id = "250510",
            Title = "Show",
            Ass = "a.ass",
            Members =
            [
                new ShowMember { Name = "Kokoha Eguchi", Nickname = "Kokoha", Ja = "江口心々華" },
                new ShowMember { Name = "Kokoha Fujino", Nickname = "Kokoha", Ja = "藤野心葉" },
                new ShowMember { Name = "Hiiro Yamano", Nickname = "Hiiro", Ja = "山野日彩" },
                new ShowMember { Name = "Sae Nakama", Ja = "仲間江" },
            ],
        };
        Assert.Equal("Hiiro Yamano", SpeakerNames.Resolve(manifest, "Hiiro").Speaker);
        Assert.Equal("Hiiro", SpeakerNames.Resolve(manifest, "Hiiro").Display);
        Assert.Equal("Sae Nakama", SpeakerNames.Resolve(manifest, "Sae").Speaker);
        Assert.Null(SpeakerNames.Resolve(manifest, "Sae").Display);
        Assert.Equal("Kokoha", SpeakerNames.Resolve(manifest, "Kokoha").Speaker);
        Assert.Null(SpeakerNames.Resolve(manifest, "Kokoha").Display);
        Assert.Equal("Kokoha Eguchi", SpeakerNames.Resolve(manifest, "Kokoha Eguchi").Speaker);
        Assert.Equal("Kokoha", SpeakerNames.Resolve(manifest, "Kokoha Eguchi").Display);
        Assert.Equal("All", SpeakerNames.Resolve(manifest, "All").Speaker);

        var labels = SpeakerNames.PickerLabels(manifest);
        Assert.Equal("Hiiro", labels["Hiiro Yamano"]);
        Assert.False(labels.ContainsKey("Kokoha Eguchi"));
        Assert.False(labels.ContainsKey("Kokoha Fujino"));
        Assert.Contains("Kokoha Eguchi", SpeakerCatalog.PickerEntries(manifest, []));
        Assert.Contains("Kokoha Fujino", SpeakerCatalog.PickerEntries(manifest, []));

        var cue = Only("0:00:01.00", "0:00:03.20", "Member", "Hi");
        var hint = new SpeakerHint
        {
            Start = "0:00:01.00",
            End = "0:00:03.20",
            Segment = "1",
            CurrentTag = "A",
            JaText = "",
            HintName = "Hiiro",
            Confidence = HintConfidence.High,
        };
        var confirm = ReviewEditor.Confirm(cue, hint, soloClean: true, manifest);
        Assert.Equal(new ConfirmSpeaker(), confirm.Decision!.Action);
        Assert.Equal("Hiiro Yamano", confirm.Decision.Speaker);
        Assert.Equal("Hiiro", confirm.Decision.SpeakerDisplay);
        Assert.Equal("Hiiro", confirm.Decision.HintWas);
        Assert.Equal(HintConfidence.High, confirm.Decision.ConfidenceWas);
        Assert.True(confirm.Decision.SoloClean);
        Assert.Equal("Hiiro Yamano", confirm.Patch!.Name);
    }

    [Fact]
    public void SplitAtPlayheadWritesSpeakerParts()
    {
        var (view, clock) = OpenView();
        var before = File.ReadAllBytes(Path.Combine(view.ShowDirectory!, "sample.en.ass"));
        view.Selected = view.Rows[0];
        view.SyncPlayhead();
        clock.PositionSeconds = 2;
        view.Part2Speaker = "Yuka Eura";
        view.Part2Solo = true;
        view.SplitCommand.Execute(null);

        var lines = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions));
        var split = lines.Single(line => line.Contains("\"action\":\"split\""));
        Assert.Contains("\"cue_end\"", split);
        Assert.Contains("\"speaker\":\"Kokoha Eguchi\"", split);
        Assert.Contains("\"speaker\":\"Yuka Eura\"", split);
        Assert.Contains("\"solo_clean\":false", split);
        Assert.Contains("\"solo_clean\":true", split);
        Assert.Contains("\"hint_was\"", split);
        Assert.Contains("\"show_id\":\"sample-show\"", lines[0]);
        Assert.Contains("\"hints_sha256\"", lines[0]);
        var patch = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch));
        Assert.Contains("\"op\":\"split\"", patch);
        Assert.DoesNotContain("\"action\"", patch);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(view.ShowDirectory!, "sample.en.ass")));
        Assert.Equal(6, view.Rows.Count);
    }

    [Fact]
    public void SoloAndTextMismatchStayOnTheCueAndTheRow()
    {
        var (view, clock) = OpenView();
        view.Selected = view.Rows[0];
        Assert.False(view.SoloClean);
        view.ConfirmCommand.Execute(null);
        var row = view.Rows.Single(item => item.Cue.Identity == "0:00:01.00");
        Assert.Equal("✓", row.ReviewMark);

        view.ToggleSoloClean();
        Assert.True(view.SoloClean);
        Assert.Equal("✓S", row.ReviewMark);
        var lines = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions));
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"action\":\"confirm\"", lines[1]);
        Assert.Contains("\"solo_clean\":true", lines[1]);
        Assert.Contains("\"hint_was\":\"Kokoha Fujino\"", lines[1]);
        Assert.Contains("\"cue_end\"", lines[1]);

        view.ToggleSoloClean();
        Assert.False(view.SoloClean);
        Assert.Equal("✓", row.ReviewMark);
        lines = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions));
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"action\":\"confirm\"", lines[1]);
        Assert.Contains("\"solo_clean\":false", lines[1]);
        Assert.Contains("\"hint_was\":\"Kokoha Fujino\"", lines[1]);
        Assert.Contains("\"cue_end\"", lines[1]);
        Assert.Equal(3, File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerHistory)).Length);

        view.ToggleTextMismatch();
        Assert.Equal("✓≠", row.ReviewMark);
        var after = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions));
        Assert.Equal(2, after.Length);
        Assert.Contains("\"action\":\"confirm\"", after[1]);
        Assert.Contains("\"text_mismatch\":true", after[1]);
        Assert.DoesNotContain("\"note\":", after[1]);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", after[1]);
        Assert.Contains("Line → Subtitleist: text mismatch", row.LineNoteLabel);
        Assert.False(row.HasSpeakerNote);
        var notePatch = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch));
        Assert.Contains("\"op\":\"note\"", notePatch);
        Assert.Contains("\"comment\":\"text mismatch\"", notePatch);

        view.Selected = view.Rows[1];
        view.TextMismatchCommand.Execute(null);
        var mismatch = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"cue_start\":\"0:00:03.20\""));
        Assert.Contains("\"action\":\"fix\"", mismatch);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", mismatch);
        Assert.Contains("\"text_mismatch\":true", mismatch);
        Assert.Contains("\"solo_clean\":false", mismatch);
        Assert.Equal("✓≠", view.Rows.Single(item => item.Cue.Identity == "0:00:03.20").ReviewMark);

        view.Selected = view.Rows[0];
        view.SyncPlayhead();
        clock.PositionSeconds = 2;
        view.SplitCommand.Execute(null);
        var split = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"action\":\"split\""));
        Assert.Contains("\"text_mismatch\":true", split);
        Assert.Contains("\"cue_start\":\"0:00:01.00\"", split);
    }

    [Fact]
    public void SubtitleExportCollapsesRetimesAndKeepsNotes()
    {
        var directory = CopySample();
        var assPath = Path.Combine(directory, "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        var cues = CueFold.Apply(new AssDialogueReader().Read(assPath), []).Cues;
        var log = new SubtitlePatchLog();
        var context = new ExportContext
        {
            ShowId = "sample-show",
            AssFile = "sample.en.ass",
            AssSha256 = HintsFingerprint.Sha256Hex(assPath),
        };
        var cue = cues[0];
        log.Append(directory, ReviewEditor.NudgeEdge(cue, start: true, -0.10).Op!, context);
        var once = CueFold.Apply(new AssDialogueReader().Read(assPath), log.Read(directory)).Cues[0];
        log.Append(directory, ReviewEditor.NudgeEdge(once, start: true, -0.10).Op!, context);
        var twice = CueFold.Apply(new AssDialogueReader().Read(assPath), log.Read(directory)).Cues[0];
        log.Append(directory, ReviewEditor.NudgeEdge(twice, start: true, -0.10).Op!, context);
        log.Append(directory, ReviewEditor.SetSpeaker(cue, "Kokoha Eguchi").Op!, context);
        log.Append(directory, ReviewEditor.SetSpeaker(cue, "Kokoha Fujino").Op!, context);
        log.Append(directory, ReviewEditor.AddNote(cue, "check audio: overlap").Op!, context);

        var canonical = log.Read(directory);
        Assert.Equal(3, canonical.Count);
        Assert.Equal(PatchOpKind.Retime, canonical[0].Op);
        Assert.Equal("0:00:00.70", canonical[0].NewStart);
        Assert.Equal(PatchOpKind.SetSpeaker, canonical[1].Op);
        Assert.Equal("Kokoha Fujino", canonical[1].Name);
        Assert.Equal(PatchOpKind.Note, canonical[2].Op);
        Assert.Equal("check audio: overlap", canonical[2].Comment);
        var header = log.ReadHeader(directory);
        Assert.Equal("sample-show", header!.ShowId);
        Assert.Equal("sample.en.ass", header.AssFile);
        Assert.Equal(context.AssSha256, header.AssSha256);
        Assert.Equal(6, File.ReadAllLines(Path.Combine(directory, ShowPaths.SubtitleHistory)).Length);
        var folded = CueFold.Apply(new AssDialogueReader().Read(assPath), canonical).Cues[0];
        Assert.Equal("Hello, everyone.", folded.Text);
        Assert.Equal("check audio: overlap", folded.Notes);
        Assert.Equal("0:00:00.70", folded.DisplayStart);
        Assert.Equal(before, File.ReadAllBytes(assPath));
    }

    [Fact]
    public void HeldEdgeNudgeWritesOneRetime()
    {
        var (view, _) = OpenView();
        view.Selected = view.Rows[0];
        view.PreviewNudgeEdge(startEdge: true, -0.10);
        view.PreviewNudgeEdge(startEdge: true, -0.10);
        view.PreviewNudgeEdge(startEdge: true, -0.10);
        Assert.Equal("0:00:00.70", view.Rows[0].Start);
        Assert.False(File.Exists(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch)));
        view.CommitRetimeGesture();

        var ops = new SubtitlePatchLog().Read(view.ShowDirectory!);
        var retime = Assert.Single(ops);
        Assert.Equal("0:00:00.70", retime.NewStart);
        Assert.Equal("0:00:03.20", retime.NewEnd);
        Assert.Equal("0", retime.CueId);
        Assert.Single(File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitleHistory)));
        Assert.Equal("0:00:00.70", view.Rows[0].Start);
    }

    [Fact]
    public void RightClickResetsOneTimestampAndLeavesTheOther()
    {
        var cue = Only("0:00:01.00", "0:00:03.20", "Kokoha Eguchi", "Hello, everyone.");
        Assert.Equal("Start time not modified.", ReviewEditor.ResetEdge(cue, start: true).Error);
        Assert.Equal("End time not modified.", ReviewEditor.ResetEdge(cue, start: false).Error);

        var startMoved = CueFold.Apply([Sample(cue)], [ReviewEditor.NudgeEdge(cue, start: true, 0.10).Op!]).Cues[0];
        var resetStart = ReviewEditor.ResetEdge(startMoved, start: true);
        Assert.Equal(PatchOpKind.Retime, resetStart.Op!.Op);
        Assert.Equal("0:00:01.00", resetStart.Op.NewStart);
        Assert.Equal("0:00:03.20", resetStart.Op.NewEnd);
        Assert.Equal("End time not modified.", ReviewEditor.ResetEdge(startMoved, start: false).Error);
        var startBack = CueFold.Apply([Sample(cue)], [ReviewEditor.NudgeEdge(cue, start: true, 0.10).Op!, resetStart.Op]).Cues[0];
        Assert.Equal("0:00:01.00", startBack.DisplayStart);
        Assert.False(startBack.WasRetimed);

        var endMoved = CueFold.Apply([Sample(cue)], [ReviewEditor.NudgeEdge(cue, start: false, 0.10).Op!]).Cues[0];
        var resetEnd = ReviewEditor.ResetEdge(endMoved, start: false);
        Assert.Equal("0:00:01.00", resetEnd.Op!.NewStart);
        Assert.Equal("0:00:03.20", resetEnd.Op.NewEnd);
        var endBack = CueFold.Apply([Sample(cue)], [ReviewEditor.NudgeEdge(cue, start: false, 0.10).Op!, resetEnd.Op!]).Cues[0];
        Assert.Equal("0:00:03.20", endBack.DisplayEnd);
        Assert.False(endBack.WasRetimed);

        var (view, _) = OpenView();
        view.Selected = view.Rows[0];
        view.ResetTimestamp(view.Rows[0], start: true);
        Assert.Equal("Start time not modified.", view.Status);
        Assert.False(File.Exists(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch)));

        view.PreviewNudgeEdge(startEdge: true, 0.10);
        view.CommitRetimeGesture();
        view.PreviewNudgeEdge(startEdge: false, 0.10);
        view.CommitRetimeGesture();
        Assert.Equal("0:00:01.10", view.Rows[0].Start);
        Assert.Equal("0:00:03.30", view.Rows[0].End);

        view.ResetTimestamp(view.Rows[0], start: true);
        Assert.Equal("0:00:01.00", view.Rows[0].Start);
        Assert.Equal("0:00:03.30", view.Rows[0].End);
        Assert.True(view.Rows[0].Cue.WasRetimed);

        view.ResetTimestamp(view.Rows[0], start: false);
        Assert.Equal("0:00:01.00", view.Rows[0].Start);
        Assert.Equal("0:00:03.20", view.Rows[0].End);
        Assert.False(view.Rows[0].Cue.WasRetimed);
        var canonical = new SubtitlePatchLog().Read(view.ShowDirectory!);
        var last = Assert.Single(canonical);
        Assert.Equal("0:00:01.00", last.NewStart);
        Assert.Equal("0:00:03.20", last.NewEnd);
        Assert.Equal(4, File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitleHistory)).Length);
    }

    [Fact]
    public void NoteDoesNotChangeTextAndGuestIsASeparateField()
    {
        var (view, _) = OpenView();
        var before = File.ReadAllBytes(Path.Combine(view.ShowDirectory!, "sample.en.ass"));
        view.Selected = view.Rows[0];
        view.LineNoteText = "check audio: overlap";
        view.AddLineNoteCommand.Execute(null);
        var noted = view.Rows.Single(row => row.Cue.Identity == "0:00:01.00");
        Assert.Equal("Hello, everyone.", noted.Text);
        Assert.Equal("check audio: overlap", noted.Cue.Notes);
        Assert.Contains("Line note → Subtitleist: check audio: overlap", view.Detail);
        Assert.Contains("Line → Subtitleist: check audio: overlap", noted.LineNoteLabel);
        Assert.False(File.Exists(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions)));

        view.GuestText = "Guest:MC";
        view.FixCommand.Execute(null);
        var guestLine = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"action\":\"fix\""));
        Assert.Contains("\"speaker\":\"MC\"", guestLine);
        Assert.Contains("\"guest\":true", guestLine);
        Assert.Contains("\"off_cast\":false", guestLine);
        Assert.DoesNotContain("\"note\":", guestLine);
        Assert.DoesNotContain("Guest:", guestLine);
        Assert.Equal("MC (guest)", view.Rows.Single(row => row.Cue.Identity == "0:00:01.00").NameText);
        var speakerOp = new SubtitlePatchLog().Read(view.ShowDirectory!).Single(op => op.Op == PatchOpKind.SetSpeaker);
        Assert.Equal("MC", speakerOp.Name);
        Assert.True(speakerOp.Guest);

        view.Selected = view.Rows[4];
        Assert.Equal("", view.GuestText);
        view.SelectedSpeaker = "Stagehand";
        var offCast = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"speaker\":\"Stagehand\""));
        Assert.Contains("\"guest\":false", offCast);
        Assert.Contains("\"off_cast\":true", offCast);
        Assert.Contains("not in the show cast", view.Status);
        Assert.Contains("not in the show cast", view.Detail);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(view.ShowDirectory!, "sample.en.ass")));
    }

    [Fact]
    public void StaleAssHashRefusesThePatchAndAHeaderlessFileStillFolds()
    {
        var directory = CopySample();
        var assPath = Path.Combine(directory, "sample.en.ass");
        var before = File.ReadAllBytes(assPath);
        Directory.CreateDirectory(Path.Combine(directory, ShowPaths.ReviewDirectory));
        File.WriteAllText(
            Path.Combine(directory, ShowPaths.SubtitlePatch),
            """
            {"record":"header","show_id":"sample-show","ass_file":"old.ass","ass_sha256":"deadbeef","hints_file":null,"hints_sha256":null}
            {"op":"set_text","start":"0:00:01.00","cue_id":"0","text":"STALE"}

            """);
        var view = new MainWindowViewModel(
            new FakeClock { PositionSeconds = 1, DurationSeconds = 12 },
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(directory, "session.json")));
        view.OpenPack(directory);
        Assert.Contains("Refusing to apply " + ShowPaths.SubtitlePatch, view.Status);
        Assert.Contains("old.ass", view.Status);
        Assert.Contains("deadbeef", view.Status);
        Assert.Equal("Hello, everyone.", view.Rows[0].Text);
        view.Selected = view.Rows[0];
        view.EditorText = "Nope";
        view.SetTextCommand.Execute(null);
        Assert.Contains("Refusing to apply", view.Status);
        Assert.Equal("Hello, everyone.", view.Rows[0].Text);
        Assert.Contains("\"text\":\"STALE\"", File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch)));

        var legacy = CopySample();
        Directory.CreateDirectory(Path.Combine(legacy, ShowPaths.ReviewDirectory));
        File.WriteAllText(
            Path.Combine(legacy, ShowPaths.SubtitlePatch),
            "{\"op\":\"set_text\",\"start\":\"0:00:01.00\",\"text\":\"Edited\"}\n");
        var legacyView = new MainWindowViewModel(
            new FakeClock { PositionSeconds = 1, DurationSeconds = 12 },
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(legacy, "session.json")));
        legacyView.OpenPack(legacy);
        Assert.Equal("Edited", legacyView.Rows[0].Text);
        legacyView.Selected = legacyView.Rows[0];
        legacyView.EditorText = "Again";
        legacyView.SetTextCommand.Execute(null);
        Assert.Equal("Again", legacyView.Rows[0].Text);
        var history = File.ReadAllText(Path.Combine(legacy, ShowPaths.SubtitleHistory));
        Assert.Contains("\"text\":\"Edited\"", history);
        Assert.Contains("\"text\":\"Again\"", history);
        var canonical = File.ReadAllLines(Path.Combine(legacy, ShowPaths.SubtitlePatch));
        Assert.StartsWith("{\"record\":\"header\"", canonical[0]);
        Assert.Contains("\"ass_sha256\":\"", canonical[0]);
        Assert.Contains("\"show_id\":\"sample-show\"", canonical[0]);
        Assert.DoesNotContain("Edited", string.Join('\n', canonical));
        Assert.Equal(before, File.ReadAllBytes(assPath));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(legacy, "sample.en.ass")));
    }

    [Fact]
    public void CueIdWinsWhenStartsCollideAndGuestPrefixStillReads()
    {
        var shared = "0:00:01.00";
        var cues = new[]
        {
            new AssCue(0, shared, "0:00:02.00", "Default", "Kokoha Eguchi", 0, 0, 0, "", "One", CueKind.Speech, "0"),
            new AssCue(0, shared, "0:00:03.00", "Default", "Kokoha Fujino", 0, 0, 0, "", "Two", CueKind.Speech, "1"),
        };
        var ambiguous = CueFold.Apply(cues, [new PatchOp { Op = PatchOpKind.SetText, Start = shared, Text = "Nope" }]);
        Assert.Contains(ambiguous.Warnings, warning => warning.Contains("cue_id is required", StringComparison.Ordinal));
        Assert.Equal("One", ambiguous.Cues[0].Text);
        Assert.Equal("Two", ambiguous.Cues[1].Text);

        var targeted = CueFold.Apply(cues, [new PatchOp { Op = PatchOpKind.SetText, Start = shared, CueId = "1", Text = "Second" }]);
        Assert.Empty(targeted.Warnings);
        Assert.Equal("One", targeted.Cues[0].Text);
        Assert.Equal("Second", targeted.Cues[1].Text);

        var guest = CueFold.Apply(
            [new AssCue(0, shared, "0:00:02.00", "Default", "Member", 0, 0, 0, "", "Hi", CueKind.Speech, "0")],
            [new PatchOp { Op = PatchOpKind.SetSpeaker, Start = shared, CueId = "0", Name = "Guest:MC" }]);
        Assert.Equal("MC", guest.Cues[0].Name);
        Assert.True(guest.Cues[0].Guest);

        var directory = CopySample();
        Directory.CreateDirectory(Path.Combine(directory, "review"));
        File.WriteAllText(
            Path.Combine(directory, ShowPaths.SpeakerDecisions),
            "{\"action\":\"fix\",\"cue_start\":\"0:00:01.00\",\"speaker\":\"Guest:MC\",\"solo_clean\":true,\"text_mismatch\":false}\n");
        var read = Assert.Single(new SpeakerDecisionLog().Read(directory));
        Assert.Equal("MC", read.Speaker);
        Assert.True(read.Guest);
    }

    [Fact]
    public void LineNoteAndSpeakerNoteStayInTheirOwnFiles()
    {
        var (view, _) = OpenView();
        view.Selected = view.Rows[0];
        view.SpeakerNoteText = "two voices";
        view.SaveSpeakerNoteCommand.Execute(null);
        Assert.Contains("before a speaker note", view.Status);
        Assert.False(File.Exists(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions)));

        view.ConfirmCommand.Execute(null);
        view.LineNoteText = "check audio: overlap";
        view.AddLineNoteCommand.Execute(null);
        view.SpeakerNoteText = "two voices";
        view.SaveSpeakerNoteCommand.Execute(null);

        var row = view.Rows.Single(item => item.Cue.Identity == "0:00:01.00");
        Assert.Contains("Line → Subtitleist: check audio: overlap", row.LineNoteLabel);
        Assert.Contains("Speaker → Diarizer: two voices", row.SpeakerNoteLabel);
        Assert.Contains("Line note → Subtitleist: check audio: overlap", view.Detail);
        Assert.Contains("Speaker note → Diarizer: two voices", view.Detail);

        var subtitle = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch));
        Assert.Contains("\"op\":\"note\"", subtitle);
        Assert.Contains("\"comment\":\"check audio: overlap\"", subtitle);
        Assert.DoesNotContain("two voices", subtitle);
        var speaker = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"action\""));
        Assert.Contains("\"note\":\"two voices\"", speaker);
        Assert.Contains("\"text_mismatch\":false", speaker);
        Assert.DoesNotContain("check audio: overlap", speaker);

        view.LineNoteText = "";
        view.ToggleTextMismatch();
        speaker = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"action\""));
        Assert.Contains("\"text_mismatch\":true", speaker);
        Assert.Contains("\"note\":\"two voices\"", speaker);
        Assert.DoesNotContain("text mismatch", speaker);
        subtitle = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch));
        Assert.Contains("\"comment\":\"text mismatch\"", subtitle);
        Assert.Contains("Line → Subtitleist:", row.LineNoteLabel);
        Assert.Contains("text mismatch", row.LineNoteLabel);

        view.ConfirmCommand.Execute(null);
        speaker = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"action\""));
        Assert.Contains("\"note\":\"two voices\"", speaker);
        Assert.DoesNotContain("check audio", speaker);

        var legacy = CopySample();
        Directory.CreateDirectory(Path.Combine(legacy, ShowPaths.ReviewDirectory));
        File.WriteAllText(
            Path.Combine(legacy, ShowPaths.SubtitlePatch),
            """
            {"op":"note","start":"0:00:01.00","cue_id":"0","comment":"check audio: overlap"}

            """);
        File.WriteAllText(
            Path.Combine(legacy, ShowPaths.SpeakerDecisions),
            """
            {"action":"fix","cue_start":"0:00:01.00","cue_id":"0","speaker":"Kokoha Eguchi","solo_clean":false,"text_mismatch":false,"note":"check audio: overlap"}

            """);
        var old = new MainWindowViewModel(
            new FakeClock { PositionSeconds = 1, DurationSeconds = 12 },
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(legacy, "session.json")));
        old.OpenPack(legacy);
        var duplicated = old.Rows.Single(item => item.Cue.Identity == "0:00:01.00");
        Assert.Contains("Line → Subtitleist: check audio: overlap", duplicated.LineNoteLabel);
        Assert.Contains("Speaker → Diarizer: check audio: overlap", duplicated.SpeakerNoteLabel);
        old.Selected = duplicated;
        Assert.Contains("Line note → Subtitleist: check audio: overlap", old.Detail);
        Assert.Contains("Speaker note → Diarizer: check audio: overlap", old.Detail);
    }

    [Fact]
    public void PickingASpeakerWritesTheDecisionImmediately()
    {
        var (view, _) = OpenView();
        var row = view.Rows.Single(item => item.Cue.Identity == "0:00:08.00");
        view.Selected = row;
        Assert.False(view.SoloClean);
        view.GuestText = "MC";
        view.Part2Speaker = "Kokoha Eguchi";
        Assert.False(File.Exists(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions)));

        view.GuestText = "";
        view.SoloClean = true;
        Assert.Contains("next speaker", view.Status);
        view.SelectedSpeaker = "Yuka Eura";

        Assert.Equal("Yuka Eura", row.NameText);
        Assert.True(view.SoloClean);
        var fix = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"cue_start\":\"0:00:08.00\""));
        Assert.Contains("\"action\":\"fix\"", fix);
        Assert.Contains("\"speaker\":\"Yuka Eura\"", fix);
        Assert.Contains("\"solo_clean\":true", fix);
        Assert.Contains("\"hint_was\":\"Yuka Akiyoshi\"", fix);

        view.SelectedSpeaker = "Yuka Akiyoshi";
        var confirm = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"cue_start\":\"0:00:08.00\""));
        Assert.Contains("\"action\":\"confirm\"", confirm);
        Assert.Contains("\"speaker\":\"Yuka Akiyoshi\"", confirm);
        Assert.Contains("\"solo_clean\":true", confirm);
        Assert.Equal("Yuka Akiyoshi", row.NameText);

        view.Selected = view.Rows[0];
        Assert.False(view.SoloClean);
        view.ConfirmCommand.Execute(null);
        var hinted = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"cue_start\":\"0:00:01.00\""));
        Assert.Contains("\"action\":\"confirm\"", hinted);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", hinted);
        Assert.Contains("\"solo_clean\":false", hinted);
    }

    [Fact]
    public void ClickingTheHintAcceptsThatSpeaker()
    {
        var (view, _) = OpenView();
        view.AcceptHint(view.Rows[0]);
        Assert.Equal("0:00:03.20", view.Selected!.Cue.Identity);
        var row = view.Rows.Single(item => item.Cue.Identity == "0:00:01.00");
        Assert.Equal("Kokoha Fujino", row.NameText);
        Assert.False(view.SoloClean);
        var line = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(item => item.Contains("\"action\""));
        Assert.Contains("\"action\":\"confirm\"", line);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", line);
        Assert.Contains("\"solo_clean\":false", line);

        view.AcceptHint(view.Rows[1]);
        Assert.Contains("no hint", view.Status);
        view.AcceptHint(view.Rows[2]);
        Assert.Contains("Notes do not take a speaker", view.Status);
        Assert.Single(File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions)), item => item.Contains("\"action\""));
    }

    [Fact]
    public void HintClickSeeksTheNextLineAndARowClickStillSeeksThatLine()
    {
        var clock = new FakeClock { PositionSeconds = 9, DurationSeconds = 12 };
        var (view, _) = OpenView(clock);
        var clicked = view.Rows[0];

        view.AcceptHint(clicked);

        Assert.Equal("Kokoha Fujino", clicked.NameText);
        Assert.Equal("0:00:03.20", view.Selected!.Cue.Identity);
        Assert.Equal([3.2], clock.Seeks.Select(seconds => Math.Round(seconds, 1)));

        view.ActivateRow(clicked);
        Assert.Same(clicked, view.Selected);
        Assert.Equal(1.0, clock.Seeks[^1], 3);

        view.ConfirmCommand.Execute(null);
        Assert.Same(clicked, view.Selected);
        Assert.Equal(1.0, clock.Seeks[^1], 3);
    }

    [Fact]
    public void RightClickOnTheNameConfirmsAnUnconfirmedHint()
    {
        var (view, _) = OpenView();
        var row = view.Rows[0];

        view.ConfirmUnconfirmedHint(row);

        Assert.Equal("Kokoha Eguchi", row.NameText);
        Assert.True(row.Reviewed);
        var decisions = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions));
        var kept = Assert.Single(decisions, line => line.Contains("\"action\""));
        Assert.Contains("\"action\":\"fix\"", kept);
        Assert.Contains("\"speaker\":\"Kokoha Eguchi\"", kept);
        Assert.Contains("\"hint_was\":\"Kokoha Fujino\"", kept);

        view.ConfirmUnconfirmedHint(row);
        view.ConfirmUnconfirmedHint(view.Rows[2]);
        Assert.Single(
            File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions)),
            line => line.Contains("\"action\""));

        var hinted = view.Rows[3];
        view.Selected = hinted;
        view.SelectedSpeaker = "Yuka Eura";
        view.ConfirmUnconfirmedHint(hinted);
        var fix = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"cue_start\":\"0:00:08.00\""));
        Assert.Contains("\"action\":\"fix\"", fix);
        Assert.Contains("\"speaker\":\"Yuka Eura\"", fix);
    }

    [Fact]
    public void RightClickUndoesMergeAndDeleteOnSeparateStacks()
    {
        var (view, _) = OpenView();
        view.UndoMerge();
        Assert.Equal("No merge to undo.", view.Status);
        view.UndoDelete();
        Assert.Equal("No delete to undo.", view.Status);
        Assert.Equal(5, view.Rows.Count);
        Assert.False(File.Exists(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch)));

        view.Selected = view.Rows[0];
        view.ConfirmCommand.Execute(null);
        Assert.Equal("Kokoha Fujino", view.Rows[0].NameText);
        Assert.True(view.Rows[0].Reviewed);
        view.MergeCommand.Execute(null);
        Assert.Equal(4, view.Rows.Count);
        Assert.Equal("0:00:05.00", view.Rows[0].End);
        Assert.Equal("Hello, everyone.", view.Rows[0].Text);

        view.UndoMerge();
        Assert.Equal(5, view.Rows.Count);
        Assert.Equal("0:00:03.20", view.Rows[0].End);
        Assert.Equal("Hello, everyone.", view.Rows[0].Text);
        Assert.Equal("0:00:03.20", view.Rows[1].Cue.Identity);
        Assert.Contains("Over here", view.Rows[1].Text);
        Assert.Equal("Kokoha Fujino", view.Rows[0].NameText);
        Assert.True(view.Rows[0].Reviewed);
        Assert.Equal("0:00:03.20", view.Selected!.Cue.Identity);

        view.Selected = view.Rows[4];
        view.DeleteCommand.Execute(null);
        view.Selected = view.Rows[3];
        view.DeleteCommand.Execute(null);
        Assert.Equal(3, view.Rows.Count);
        view.UndoDelete();
        Assert.Contains(view.Rows, row => row.Cue.Identity == "0:00:08.00");
        Assert.DoesNotContain(view.Rows, row => row.Cue.Identity == "0:00:10.00");
        view.UndoDelete();
        Assert.Contains(view.Rows, row => row.Cue.Identity == "0:00:10.00");
        Assert.Equal(5, view.Rows.Count);

        view.Selected = view.Rows[4];
        view.DeleteCommand.Execute(null);
        view.Selected = view.Rows[0];
        view.MergeCommand.Execute(null);
        Assert.DoesNotContain(view.Rows, row => row.Cue.Identity == "0:00:10.00");
        Assert.DoesNotContain(view.Rows, row => row.Cue.Identity == "0:00:03.20");
        view.UndoMerge();
        Assert.Contains(view.Rows, row => row.Cue.Identity == "0:00:03.20");
        Assert.DoesNotContain(view.Rows, row => row.Cue.Identity == "0:00:10.00");
        view.UndoDelete();
        Assert.Contains(view.Rows, row => row.Cue.Identity == "0:00:10.00");
        Assert.Equal(5, view.Rows.Count);

        view.Selected = view.Rows[0];
        view.MergeCommand.Execute(null);
        view.Selected = view.Rows.Single(row => row.Cue.Identity == "0:00:01.00");
        view.DeleteCommand.Execute(null);
        view.UndoMerge();
        Assert.Contains(view.Rows, row => row.Cue.Identity == "0:00:03.20");
        Assert.DoesNotContain(view.Rows, row => row.Cue.Identity == "0:00:01.00");
        view.UndoDelete();
        Assert.Contains(view.Rows, row => row.Cue.Identity == "0:00:01.00");
        Assert.Equal("0:00:03.20", view.Rows.Single(row => row.Cue.Identity == "0:00:01.00").End);

        var directory = view.ShowDirectory!;
        var history = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitleHistory));
        Assert.Contains("\"op\":\"undo_merge\"", history);
        Assert.Contains("\"op\":\"undo_delete\"", history);
        Assert.DoesNotContain("\"op\":\"merge\"", File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch)));
        Assert.DoesNotContain("\"op\":\"delete\"", File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch)));

        var reloaded = OpenView(directory: directory).View;
        Assert.Equal(5, reloaded.Rows.Count);
        Assert.Equal("0:00:03.20", reloaded.Rows.Single(row => row.Cue.Identity == "0:00:01.00").End);
        Assert.True(reloaded.Rows[0].Reviewed);
        Assert.Equal("Kokoha Fujino", reloaded.Rows[0].NameText);
    }

    [Fact]
    public void RightClickConfirmsAShownNameWithoutAHintAndAHintWhenTheNameIsMember()
    {
        var (view, _) = OpenView();
        var bare = view.Rows[1];
        Assert.Equal("", bare.HintName);

        view.ConfirmUnconfirmedHint(bare);

        Assert.Equal("Kokoha Fujino", bare.NameText);
        Assert.True(bare.Reviewed);
        var line = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(item => item.Contains("\"cue_start\":\"0:00:03.20\""));
        Assert.Contains("\"action\":\"fix\"", line);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", line);
        Assert.Contains("\"hint_was\":null", line);

        var directory = CopySample();
        var ass = Path.Combine(directory, "sample.en.ass");
        File.WriteAllText(ass, File.ReadAllText(ass).Replace("Default,Kokoha Eguchi,", "Default,Member,", StringComparison.Ordinal));
        var memberView = OpenView(directory: directory).View;
        var member = memberView.Rows[0];
        Assert.Equal("Member", member.NameText);
        Assert.Equal("Kokoha Fujino", member.HintName);

        memberView.ConfirmUnconfirmedHint(member);

        Assert.Equal("Kokoha Fujino", member.NameText);
        var hinted = File.ReadAllLines(Path.Combine(directory, ShowPaths.SpeakerDecisions))
            .Single(item => item.Contains("\"action\""));
        Assert.Contains("\"action\":\"confirm\"", hinted);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", hinted);
        Assert.Contains("\"hint_was\":\"Kokoha Fujino\"", hinted);
    }

    [Fact]
    public void HintsBesideTheAssWinOverTheDiarizationFolder()
    {
        var directory = CopySample();
        File.WriteAllText(
            Path.Combine(directory, ShowPaths.HintFileNameJson),
            """[{"start":"0:00:01.00","end":"0:00:02.00","segment":"1","current_tag":"A","ja_text":"root","hint_name":"Yuka Eura","confidence":"high"}]""");
        var source = new SpeakerHintSource();
        Assert.Equal("Yuka Eura", source.Load(directory)[0].HintName);
        Assert.Equal(ShowPaths.HintFileNameJson, source.LoadedRelativePath(directory));

        File.Delete(Path.Combine(directory, ShowPaths.HintFileNameJson));
        Assert.Equal("Kokoha Fujino", source.Load(directory)[0].HintName);
        Assert.Equal(ShowPaths.HintJson, source.LoadedRelativePath(directory));

        var onlyTsv = CopySample();
        Directory.Delete(Path.Combine(onlyTsv, ShowPaths.HintDirectory), recursive: true);
        File.Copy(
            Path.Combine(directory, ShowPaths.HintTsv),
            Path.Combine(onlyTsv, ShowPaths.HintFileNameTsv));
        Assert.Equal("Kokoha Fujino", source.Load(onlyTsv)[0].HintName);
        Assert.Equal(ShowPaths.HintFileNameTsv, source.LoadedRelativePath(onlyTsv));
    }

    [Fact]
    public void SubtitleDecisionsInReviewWinAndARootFileIsMovedOnce()
    {
        var directory = CopySample();
        File.WriteAllText(
            Path.Combine(directory, ShowPaths.LegacySubtitlePatch),
            "{\"op\":\"set_text\",\"start\":\"0:00:01.00\",\"cue_id\":\"0\",\"text\":\"Moved\"}\n");
        File.WriteAllText(
            Path.Combine(directory, ShowPaths.LegacySubtitleHistory),
            "{\"op\":\"set_text\",\"start\":\"0:00:01.00\",\"cue_id\":\"0\",\"text\":\"Moved\"}\n");

        var log = new SubtitlePatchLog();
        Assert.Equal("Moved", log.Read(directory)[0].Text);
        Assert.False(File.Exists(Path.Combine(directory, ShowPaths.LegacySubtitlePatch)));
        Assert.False(File.Exists(Path.Combine(directory, ShowPaths.LegacySubtitleHistory)));
        Assert.Equal("Moved", File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch)).Contains("Moved") ? "Moved" : "");
        Assert.True(File.Exists(Path.Combine(directory, ShowPaths.SubtitleHistory)));

        File.WriteAllText(
            Path.Combine(directory, ShowPaths.LegacySubtitlePatch),
            "{\"op\":\"set_text\",\"start\":\"0:00:01.00\",\"cue_id\":\"0\",\"text\":\"OLD\"}\n");
        Assert.Equal("Moved", log.Read(directory)[0].Text);
        Assert.True(File.Exists(Path.Combine(directory, ShowPaths.LegacySubtitlePatch)));
    }

    [Fact]
    public void RetimePastANeighborReordersTheRowAndKeepsTheSelection()
    {
        var (view, _) = OpenView();
        var moved = view.Rows.Single(item => item.Cue.Identity == "0:00:08.00");
        view.Selected = moved;
        var structure = 0;
        view.RowsStructureChanging += (_, _) => structure++;

        view.PreviewNudgeEdge(startEdge: true, -0.10);
        Assert.Equal(0, structure);
        Assert.Same(moved, view.Rows[3]);
        Assert.Same(moved, view.Selected);
        view.CommitRetimeGesture();
        Assert.Equal("0:00:07.90", moved.Start);
        Assert.Same(moved, view.Rows[3]);

        view.PreviewNudgeEdge(startEdge: true, -3.10);
        Assert.Equal(1, structure);
        Assert.Equal("0:00:04.80", moved.Start);
        Assert.Same(moved, view.Selected);
        Assert.Same(moved, view.Rows[2]);
        Assert.Same(moved, view.VisibleRows[2]);
        Assert.Equal("0:00:05.00", view.Rows[3].Cue.Identity);
        view.CommitRetimeGesture();

        Assert.Same(moved, view.Selected);
        Assert.Equal(
            ["0:00:01.00", "0:00:03.20", "0:00:04.80", "0:00:05.00", "0:00:10.00"],
            view.Rows.Select(item => item.Start).ToArray());
        Assert.Equal(view.Rows.Select(item => item.Start), view.VisibleRows.Select(item => item.Start));
        var retime = Assert.Single(new SubtitlePatchLog().Read(view.ShowDirectory!));
        Assert.Equal("0:00:04.80", retime.NewStart);
        Assert.Equal("0:00:10.00", retime.NewEnd);
    }

    [Fact]
    public void HeldWholeCuePreviewWritesOneRetime()
    {
        var (view, _) = OpenView();
        view.Selected = view.Rows[0];
        view.PreviewNudge(moveStart: true, moveEnd: true, -0.10);
        view.PreviewNudge(moveStart: true, moveEnd: true, -0.10);
        view.PreviewNudge(moveStart: true, moveEnd: true, -0.10);
        Assert.Equal("0:00:00.70", view.Rows[0].Start);
        Assert.Equal("0:00:02.90", view.Rows[0].End);
        Assert.False(File.Exists(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch)));
        view.CommitRetimeGesture();

        var retime = Assert.Single(new SubtitlePatchLog().Read(view.ShowDirectory!));
        Assert.Equal("0:00:00.70", retime.NewStart);
        Assert.Equal("0:00:02.90", retime.NewEnd);
        Assert.Single(File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitleHistory)));
    }

    [Fact]
    public void FollowPlaybackStopsScrollingUntilItIsTurnedBackOn()
    {
        var clock = new FakeClock { IsPlaying = true, PositionSeconds = 8.5, DurationSeconds = 12 };
        var (view, media) = OpenView(clock);
        Assert.True(view.FollowPlayback);
        var follows = 0;
        CueRow? scrolled = null;
        view.ActiveRowChanged += (_, row) =>
        {
            follows++;
            scrolled = row;
        };

        view.SyncPlayhead();
        Assert.Equal(1, follows);
        Assert.Equal("0:00:08.00", scrolled!.Cue.Identity);

        var kept = view.Rows[0];
        view.Selected = kept;
        view.FollowPlayback = false;
        view.SyncPlayhead();
        media.PositionSeconds = 10.5;
        view.SyncPlayhead();
        Assert.Equal(1, follows);
        Assert.Same(kept, view.Selected);
        Assert.True(view.Rows.Single(item => item.Cue.Identity == "0:00:10.00").IsActive);
        Assert.False(kept.IsActive);

        view.FollowPlayback = true;
        Assert.Equal(2, follows);
        Assert.Equal("0:00:10.00", scrolled!.Cue.Identity);
        Assert.Same(kept, view.Selected);

        var directory = view.ShowDirectory!;
        view.FollowPlayback = false;
        var again = new MainWindowViewModel(
            new FakeClock { PositionSeconds = 1, DurationSeconds = 12 },
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(directory, "session.json")));
        again.OpenPack(directory);
        Assert.False(again.FollowPlayback);

        var store = new SessionStore(Path.Combine(directory, "plain-session.json"));
        store.Save(directory, Path.Combine(directory, "lod.mp4"), 1);
        var plain = new MainWindowViewModel(
            new FakeClock { PositionSeconds = 1, DurationSeconds = 12 },
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            store);
        plain.OpenPack(directory);
        Assert.True(plain.FollowPlayback);
    }

    [Fact]
    public void DeleteNoteDropsOneLineAndKeepsTheOthers()
    {
        var cues = new[]
        {
            new AssCue(0, "0:00:01.00", "0:00:03.20", "Default", "Member", 0, 0, 0, "", "Hello", CueKind.Speech, "0"),
        };
        var folded = CueFold.Apply(cues,
        [
            new PatchOp { Op = PatchOpKind.Note, Start = "0:00:01.00", CueId = "0", Comment = "same" },
            new PatchOp { Op = PatchOpKind.Note, Start = "0:00:01.00", CueId = "0", Comment = "other" },
            new PatchOp { Op = PatchOpKind.Note, Start = "0:00:01.00", CueId = "0", Comment = "same" },
            new PatchOp { Op = PatchOpKind.DeleteNote, Start = "0:00:01.00", CueId = "0", Comment = "same", NoteIndex = 0 },
        ]);
        Assert.Equal(["other", "same"], folded.Cues[0].LineNotes);
        Assert.Empty(folded.Warnings);

        var directory = CopySample();
        var assPath = Path.Combine(directory, "sample.en.ass");
        var cue = CueFold.Apply(new AssDialogueReader().Read(assPath), []).Cues[0];
        var log = new SubtitlePatchLog();
        var context = new ExportContext { ShowId = "sample-show", AssFile = "sample.en.ass" };
        log.Append(directory, ReviewEditor.AddNote(cue, "same").Op!, context);
        cue = CueFold.Apply(new AssDialogueReader().Read(assPath), log.Read(directory)).Cues[0];
        log.Append(directory, ReviewEditor.AddNote(cue, "other").Op!, context);
        cue = CueFold.Apply(new AssDialogueReader().Read(assPath), log.Read(directory)).Cues[0];
        log.Append(directory, ReviewEditor.AddNote(cue, "same").Op!, context);
        cue = CueFold.Apply(new AssDialogueReader().Read(assPath), log.Read(directory)).Cues[0];
        log.Append(directory, ReviewEditor.DeleteNote(cue, "same", 0).Op!, context);

        var canonical = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch));
        Assert.DoesNotContain("delete_note", canonical);
        Assert.Equal(["other", "same"], log.Read(directory).Where(op => op.Op == PatchOpKind.Note).Select(op => op.Comment));
        var history = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitleHistory));
        Assert.Contains("\"op\":\"delete_note\"", history);
        Assert.Contains("\"comment\":\"same\"", history);
        Assert.Contains("\"note_index\":0", history);
    }

    [Fact]
    public void DeletingALineNoteOrSpeakerNoteLeavesTheOtherAndTheMismatchFlag()
    {
        var (view, _) = OpenView();
        view.Selected = view.Rows[0];
        view.ConfirmCommand.Execute(null);
        view.LineNoteText = "check audio: overlap";
        view.AddLineNoteCommand.Execute(null);
        view.SpeakerNoteText = "two voices";
        view.SaveSpeakerNoteCommand.Execute(null);
        view.LineNoteText = "";
        view.ToggleTextMismatch();

        var row = view.Rows.Single(item => item.Cue.Identity == "0:00:01.00");
        Assert.Equal("✓≠", row.ReviewMark);
        Assert.Contains("text mismatch", row.LineNoteLabel);
        var mismatch = view.LineNotes.Single(note => note.Text == "text mismatch");
        mismatch.DeleteCommand.Execute(null);

        Assert.Equal("Removed the line note. Text mismatch stays on, and the speaker note was left as it was.", view.Status);
        Assert.Equal("✓≠", row.ReviewMark);
        Assert.Contains("check audio: overlap", row.LineNoteLabel);
        Assert.DoesNotContain("text mismatch", row.LineNoteLabel);
        Assert.Contains("Speaker → Diarizer: two voices", row.SpeakerNoteLabel);
        var subtitle = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch));
        Assert.Contains("\"comment\":\"check audio: overlap\"", subtitle);
        Assert.DoesNotContain("text mismatch", subtitle);
        Assert.DoesNotContain("delete_note", subtitle);
        var subtitleHistory = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitleHistory));
        Assert.Contains("\"op\":\"delete_note\"", subtitleHistory);
        Assert.Contains("\"comment\":\"text mismatch\"", subtitleHistory);
        var speaker = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"action\""));
        Assert.Contains("\"note\":\"two voices\"", speaker);
        Assert.Contains("\"text_mismatch\":true", speaker);
        Assert.DoesNotContain("delete_note", File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerHistory)));

        view.LineNotes.Single(note => note.Text == "check audio: overlap").EditCommand.Execute(null);
        Assert.Equal("Update line note", view.LineNoteButton);
        view.LineNoteText = "check audio: fixed";
        view.AddLineNoteCommand.Execute(null);
        subtitle = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch));
        Assert.Contains("\"comment\":\"check audio: fixed\"", subtitle);
        Assert.DoesNotContain("overlap", subtitle);
        Assert.Contains("check audio: fixed", row.LineNoteLabel);

        view.SpeakerNotes.Single().DeleteCommand.Execute(null);
        Assert.Contains("Removed the speaker note", view.Status);
        Assert.Equal("✓≠", row.ReviewMark);
        Assert.False(row.HasSpeakerNote);
        Assert.Contains("check audio: fixed", row.LineNoteLabel);
        speaker = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"action\""));
        Assert.DoesNotContain("\"note\":", speaker);
        Assert.Contains("\"text_mismatch\":true", speaker);
        Assert.Contains("\"speaker\":\"Kokoha Fujino\"", speaker);
        var speakerHistory = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerHistory));
        Assert.Contains("\"record\":\"delete_note\"", speakerHistory);
        Assert.Contains("\"note\":\"two voices\"", speakerHistory);
        Assert.Contains("\"cue_start\":\"0:00:01.00\"", speakerHistory);

        view.ConfirmCommand.Execute(null);
        speaker = File.ReadAllLines(Path.Combine(view.ShowDirectory!, ShowPaths.SpeakerDecisions))
            .Single(line => line.Contains("\"cue_start\":\"0:00:01.00\"", StringComparison.Ordinal) && line.Contains("\"action\""));
        Assert.DoesNotContain("\"note\":", speaker);
        subtitle = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitlePatch));
        Assert.Contains("\"comment\":\"check audio: fixed\"", subtitle);
    }

    [Fact]
    public void PlayerTraceRotatesAndStaysOnSoftwareDecode()
    {
        var kept = PlayerTrace.Strip(["show", "--trace-player", "video.mp4"]);
        Assert.Equal(["show", "video.mp4"], kept);
        Assert.True(PlayerTrace.Requested(["--trace-player"], environment: null));
        Assert.True(PlayerTrace.Requested([], environment: "1"));
        Assert.True(PlayerTrace.Requested(["--trace-player"], environment: "0"));
        Assert.False(PlayerTrace.Requested(["--trace-player=0"], environment: "1"));
        Assert.False(PlayerTrace.Requested([], environment: null));

        var traced = VlcLaunchOptions.Create(null, trace: true);
        Assert.Contains("--avcodec-hw=none", traced);
        Assert.Contains("--verbose=2", traced);
        Assert.DoesNotContain("--quiet", traced);
        var hardware = VlcLaunchOptions.Create("vaapi", trace: true);
        Assert.Contains("--avcodec-hw=vaapi", hardware);
        Assert.Contains("--verbose=2", hardware);

        var silent = VlcLaunchOptions.Create(null, audioOutput: "none", audioDevice: "ignored");
        Assert.Contains("--no-audio", silent);
        Assert.Contains("--avcodec-hw=none", silent);
        Assert.DoesNotContain(silent, arg => arg.Contains("audio-device", StringComparison.Ordinal));

        var alsa = VlcLaunchOptions.Create(null, audioOutput: "alsa", audioDevice: "hw:0,0");
        Assert.Contains("--aout=alsa", alsa);
        Assert.Contains("--alsa-audio-device=hw:0,0", alsa);
        Assert.Contains("--avcodec-hw=none", alsa);

        var launch = VlcLaunchOptions.Resolve(
            ["show", "--aout", "pulse", "--audio-device=easyeffects_sink", "--vlc-arg=--input-fast-seek", "--vlc-arg=--file-caching=3000"],
            hardwareEnv: null,
            audioOutputEnv: "alsa",
            audioDeviceEnv: "hw:1,0",
            extraArgsEnv: "--audio-desync=50");
        var args = VlcLaunchOptions.Create(launch.Hardware, trace: true, launch.AudioOutput, launch.AudioDevice, launch.ExtraArgs);
        Assert.Contains("--verbose=2", args);
        Assert.Contains("--avcodec-hw=none", args);
        Assert.Contains("--aout=pulse", args);
        Assert.Contains("--pulse-audio-device=easyeffects_sink", args);
        Assert.Equal("--audio-desync=50", args[^3]);
        Assert.Equal("--input-fast-seek", args[^2]);
        Assert.Equal("--file-caching=3000", args[^1]);
        Assert.Equal("vlc-args " + string.Join(' ', args), VlcLaunchOptions.LastArgLine);
        Assert.Equal(["--pulse-audio-device=Easy Effects"], VlcLaunchOptions.SplitArgs("--pulse-audio-device=\"Easy Effects\""));

        var late = new AudioLateCounter();
        Assert.Equal(0, late.Observe("playback too late (60000 us): up-sampling"));
        Assert.Equal(1, late.Observe("playback way too late (197438 us): flushing buffers"));
        Assert.Equal(2, late.Observe("main: flushing buffers"));
        Assert.Equal(0, late.Observe("vlcpulse: write index corrupt"));
        Assert.Equal(2, late.Count);

        var directory = Path.Combine(Path.GetTempPath(), "hkt-trace-" + Guid.NewGuid().ToString("N"));
        var log = new PlayerTraceLog(mirrorConsole: false, maxBytes: 200);
        log.Write("app", "before-open");
        log.SetDirectory(directory);
        log.Write("app", new string('a', 80));
        log.Write("vlc", new string('b', 80));
        var current = File.ReadAllText(Path.Combine(directory, ShowPaths.PlayerTrace));
        var previous = File.ReadAllText(Path.Combine(directory, "review", "player_trace.1.log"));
        Assert.Contains("before-open", previous);
        Assert.Contains(new string('a', 80), previous);
        Assert.Contains(new string('b', 80), current);
        Assert.DoesNotContain(new string('b', 80), previous);
    }

    [Fact]
    public void OverlapRowsGroupDisagreeingChangesAndExportOnlyReviewedItems()
    {
        var rows = OverlapReviewStoreRows();
        var items = OverlapGrouping.Group(rows);
        var first = items[0];
        Assert.Equal("0:34:19.04", first.CueStart);
        Assert.Equal(2, first.Changes.Count);
        Assert.Equal(["bankonly", "sameshow"], first.Changes.Select(change => change.SourceMode));
        Assert.Equal(AssClock.ToSeconds("0:34:19.92") - 1, OverlapExport.PlaySeconds(first.Changes[0].ChangeTime), 3);

        var disagree = items.Single(item => item.CueStart == "2:14:34.42");
        Assert.Equal(2, disagree.Changes.Count);
        Assert.Equal("Yanase Reia", disagree.Changes[0].From);
        Assert.Equal("Toyonaga Aki", disagree.Changes[1].From);

        var reviews = new Dictionary<string, OverlapReview>
        {
            [OverlapReview.Key(first.CueStart, first.CueEnd)] = new(
                first.CueStart,
                first.CueEnd,
                new RealOverlap(),
                "Toyonaga Aki",
                "",
                "no",
                ""),
        };
        var tsv = OverlapExport.Tsv(items, reviews);
        Assert.Equal(
            """
            cue_start	cue_end	change_time	second_voice	source_modes	verdict	line_speaker	cut_off_speaker	stack_sub	note
            0:34:19.04	0:34:21.16	0:34:19.92	Ishibashi Ibuki->Toyonaga Aki	bankonly,sameshow	real_overlap	Toyonaga Aki		no	

            """.Replace("\r\n", "\n", StringComparison.Ordinal),
            tsv);

        var piped = OverlapExport.Tsv(
            [disagree],
            new Dictionary<string, OverlapReview>
            {
                [OverlapReview.Key(disagree.CueStart, disagree.CueEnd)] = new(
                    disagree.CueStart,
                    disagree.CueEnd,
                    new SpeakerChangeOverlap(),
                    "both",
                    "Yanase Reia",
                    "yes",
                    "handoff"),
            });
        Assert.Contains("2:14:35.74 | 2:14:37.11", piped);
        Assert.Contains("Toyonaga Aki", piped);
        Assert.DoesNotContain("Toyonaga Aki | ", piped);
        Assert.Contains("bankonly,sameshow", piped);
        Assert.Contains("speaker_change", piped);
        Assert.Contains("both", piped);
        Assert.Contains("\tYanase Reia\t", piped);
        Assert.DoesNotContain("0:34:19.04", piped);
    }

    [Fact]
    public void OverlapsFileDoesNotChangeTheReviewExport()
    {
        var plain = CopySample();
        var withOverlaps = CopySample();
        File.WriteAllText(Path.Combine(withOverlaps, OverlapReviewStore.FileName), OverlapSampleTsv());

        var left = OpenView(directory: plain).View;
        var right = OpenView(directory: withOverlaps).View;
        Assert.False(left.HasOverlaps);
        Assert.False(left.OverlapsOpen);
        Assert.True(right.HasOverlaps);
        Assert.False(right.OverlapsOpen);
        Assert.NotEmpty(right.OverlapItems);

        left.Selected = left.Rows[0];
        right.Selected = right.Rows[0];
        left.ConfirmCommand.Execute(null);
        right.ConfirmCommand.Execute(null);
        left.Selected = left.Rows[3];
        right.Selected = right.Rows[3];
        left.EditorText = "Changed line";
        right.EditorText = "Changed line";
        left.SetTextCommand.Execute(null);
        right.SetTextCommand.Execute(null);

        Assert.Equal(NormalizeExport(plain), NormalizeExport(withOverlaps));
        Assert.False(File.Exists(Path.Combine(plain, OverlapReviewStore.ExportPath)));
    }

    [Fact]
    public void OverlapReviewJumpsToTheCueAndPlaysOneSecondEarly()
    {
        var directory = CopySample();
        File.WriteAllText(
            Path.Combine(directory, "diarization", OverlapReviewStore.FileName),
            """
            cue_start	cue_end	segment	text	ja_text	main_speaker	main_confidence	second_voice	change_from	change_to	change_time	conf	margin	sl	sr	n_cands	source_mode	cat
            0:00:01.00	0:00:03.20	intro	Hello	こんにちは	Kokoha Eguchi	medium	Yuka Akiyoshi	Kokoha Eguchi	Yuka Akiyoshi	0:00:02.50	0.5	0.1	0.5	0.4	1	bankonly	clean

            """);
        var clock = new FakeClock { PositionSeconds = 9, DurationSeconds = 12 };
        var view = OpenView(clock, directory: directory).View;
        Assert.True(view.HasOverlaps);
        Assert.False(view.OverlapsOpen);
        var item = Assert.Single(view.OverlapItems);
        Assert.True(item.CanJump);

        item.JumpCommand.Execute(null);
        Assert.Equal("0:00:01.00", view.Selected!.Cue.Identity);
        Assert.Equal(1.0, clock.Seeks[^1], 3);

        item.Changes[0].PlayCommand.Execute(null);
        Assert.Equal(1.5, clock.Seeks[^1], 3);

        item.Verdict = "real_overlap";
        item.LineSpeaker = "Yuka Akiyoshi";
        item.CutOffSpeaker = "Kokoha Eguchi";
        item.StackSub = "no";
        view.SaveAndExportReviewCommand.Execute(null);
        var exported = File.ReadAllText(Path.Combine(directory, OverlapReviewStore.ExportPath));
        Assert.Contains("line_speaker\tcut_off_speaker\tstack_sub", exported);
        Assert.Contains("real_overlap", exported);
        Assert.Contains("Yuka Akiyoshi\tKokoha Eguchi\tno", exported);

        var again = OpenView(directory: directory).View;
        var restored = Assert.Single(again.OverlapItems);
        Assert.Equal("real_overlap", restored.Verdict);
        Assert.Equal("Yuka Akiyoshi", restored.LineSpeaker);
        Assert.Equal("Kokoha Eguchi", restored.CutOffSpeaker);
        Assert.Equal("", restored.OtherCutOff);
        Assert.Equal("no", restored.StackSub);
        Assert.False(again.OverlapsOpen);

        restored.CutOffSpeaker = "";
        restored.OtherCutOff = "Stagehand";
        again.SaveAndExportReviewCommand.Execute(null);
        var typed = File.ReadAllText(Path.Combine(directory, OverlapReviewStore.ExportPath));
        Assert.Contains("Yuka Akiyoshi\tStagehand\tno", typed);
        var typedAgain = OpenView(directory: directory).View;
        Assert.Equal("Stagehand", Assert.Single(typedAgain.OverlapItems).OtherCutOff);
        Assert.Equal("", Assert.Single(typedAgain.OverlapItems).CutOffSpeaker);
    }

    [Fact]
    public void OldOverlapReviewWithoutCutOffSpeakerLoadsEmpty()
    {
        var directory = CopySample();
        Directory.CreateDirectory(Path.Combine(directory, "review"));
        File.WriteAllText(
            Path.Combine(directory, OverlapReviewStore.StatePath),
            """
            {"cue_start":"0:00:01.00","cue_end":"0:00:03.20","verdict":"real_overlap","line_speaker":"Yuka Akiyoshi","stack_sub":"no","note":""}

            """);
        File.WriteAllText(
            Path.Combine(directory, "diarization", OverlapReviewStore.FileName),
            """
            cue_start	cue_end	segment	text	ja_text	main_speaker	main_confidence	second_voice	change_from	change_to	change_time	conf	margin	sl	sr	n_cands	source_mode	cat
            0:00:01.00	0:00:03.20	intro	Hello	こんにちは	Kokoha Eguchi	medium	Yuka Akiyoshi	Kokoha Eguchi	Yuka Akiyoshi	0:00:02.50	0.5	0.1	0.5	0.4	1	bankonly	clean

            """);
        var item = Assert.Single(OpenView(directory: directory).View.OverlapItems);
        Assert.Equal("real_overlap", item.Verdict);
        Assert.Equal("Yuka Akiyoshi", item.LineSpeaker);
        Assert.Equal("", item.CutOffSpeaker);
        Assert.Equal("", item.OtherCutOff);
        Assert.Equal("no", item.StackSub);
    }

    [Fact]
    public void OverlapVerdictAndUndoKindsKeepTheirWireValues()
    {
        Assert.Equal("", OverlapVerdicts.Wire(OverlapVerdicts.Parse(null)));
        Assert.Equal("", OverlapVerdicts.Wire(new UnreviewedOverlap()));
        Assert.Equal("real_overlap", OverlapVerdicts.Wire(new RealOverlap()));
        Assert.Equal("speaker_change", OverlapVerdicts.Wire(new SpeakerChangeOverlap()));
        Assert.Equal("no_second_voice", OverlapVerdicts.Wire(new NoSecondVoiceOverlap()));
        Assert.Equal("stage whisper", OverlapVerdicts.Wire(OverlapVerdicts.Parse("stage whisper")));
        Assert.False(OverlapVerdicts.IsReviewed(OverlapVerdicts.Parse("stage whisper")));
        Assert.True(OverlapVerdicts.IsReviewed(new RealOverlap()));

        string Verb(StructuralUndo kind) => kind switch
        {
            MergeUndo merge => merge.Verb,
            DeleteUndo delete => delete.Verb,
            PurgeUndo purge => purge.Verb,
        };
        Assert.Equal("merge", Verb(new MergeUndo()));
        Assert.Equal(PatchOpKind.Merge, new MergeUndo().Done);
        Assert.Equal(PatchOpKind.UndoMerge, new MergeUndo().Undo);
        Assert.Equal("delete", Verb(new DeleteUndo()));
        Assert.Equal(PatchOpKind.Delete, new DeleteUndo().Done);
        Assert.Equal(PatchOpKind.UndoDelete, new DeleteUndo().Undo);
        Assert.Equal("purge", Verb(new PurgeUndo()));
        Assert.Equal(PatchOpKind.Purge, new PurgeUndo().Done);
        Assert.Equal(PatchOpKind.UndoPurge, new PurgeUndo().Undo);

        var directory = CopySample();
        var store = new OverlapReviewStore();
        store.WriteState(directory, [
            new OverlapReview("0:00:01.00", "0:00:03.20", OverlapVerdicts.Parse("stage whisper"), "", "", "", ""),
        ]);
        var text = File.ReadAllText(Path.Combine(directory, OverlapReviewStore.StatePath));
        Assert.Contains("\"verdict\":\"stage whisper\"", text);
        var review = Assert.Single(store.ReadState(directory).Values);
        Assert.Equal("stage whisper", OverlapVerdicts.Wire(review.Verdict));
        Assert.False(review.IsReviewed);
    }

    [Fact]
    public void SpeakerActionJsonKeepsTheWireNames()
    {
        string Json(SpeakerAction action) =>
            JsonSerializer.Serialize(
                new SpeakerDecision { Action = action, CueStart = "0:00:01.00" },
                ReviewJson.Options);

        Assert.Contains("\"action\":\"confirm\"", Json(new ConfirmSpeaker()));
        Assert.Contains("\"action\":\"fix\"", Json(new FixedSpeaker()));
        Assert.Contains("\"action\":\"unsure\"", Json(new UnsureSpeaker()));
        Assert.Contains("\"action\":\"split\"", Json(new SplitSpeaker()));

        var read = JsonSerializer.Deserialize<SpeakerDecision>(
            """{"action":"split","cue_start":"0:00:01.00"}""",
            ReviewJson.Options);
        Assert.Equal(new SplitSpeaker(), read!.Action);
    }

    [Fact]
    public void ReviewedFollowsTheSpeakerCheck()
    {
        var source = new[]
        {
            Sample("0:00:01.00", "0:00:02.00", "Kokoha Eguchi", "A"),
            Sample("0:00:03.00", "0:00:04.00", "Kokoha Fujino", "B"),
            Sample("0:00:05.00", "0:00:06.00", "Yuka Akiyoshi", "C"),
            Sample("0:00:07.00", "0:00:08.00", "Note", "A stage direction.", "Note"),
        };
        var live = CueFold.Apply(source, []).Cues;
        var retime = ReviewEditor.NudgeEdge(live[1], start: false, 0.10);
        Assert.True(retime.Ok);
        var ops = new[] { retime.Op! };
        var cues = CueFold.Apply(source, ops).Cues;
        var one = new Dictionary<string, SpeakerDecision>(StringComparer.Ordinal)
        {
            [live[0].Identity] = new SpeakerDecision
            {
                Action = new ConfirmSpeaker(),
                CueStart = live[0].Identity,
                Speaker = live[0].Name,
            },
        };
        var exported = ExportLines(source, ops, cues, one);
        var rows = DataRows(exported.LinesTsv);
        Assert.Equal(["1", "edit"], [rows[0][7], rows[0][2]]);
        Assert.Equal(["0", "edit"], [rows[1][7], rows[1][2]]);
        Assert.Equal("0", rows[2][7]);
        Assert.Equal(["0", "keep"], [rows[3][7], rows[3][2]]);
        Assert.Equal(CueKind.Note, cues[3].Kind);
        Assert.True(ReviewLineExport.ShowsSpeakerCheck(cues[0], one, ops));
        Assert.False(ReviewLineExport.ShowsSpeakerCheck(cues[1], one, ops));
        Assert.False(ReviewLineExport.ShowsSpeakerCheck(cues[3], one, ops));

        Assert.Equal("partial", exported.Summary.CoverageMode);
        Assert.Equal(3, exported.Summary.SpeechLinesTotal);
        Assert.Equal(1, exported.Summary.SpeechLinesReviewed);
        Assert.Equal(2, exported.Summary.SpeechLinesUnreviewed);
        Assert.Equal(33.3, exported.Summary.CoveragePct, 1);
        Assert.False(exported.Summary.AllSpeechLinesReviewed);
        Assert.Equal(1, exported.Summary.NonSpeechLines);
        Assert.Equal(1, exported.Summary.Counts.LinesReviewed);
        Assert.Equal(3, exported.Summary.Counts.LinesUntouched);

        var every = new Dictionary<string, SpeakerDecision>(one, StringComparer.Ordinal)
        {
            [live[1].Identity] = new SpeakerDecision
            {
                Action = new UnsureSpeaker(),
                CueStart = live[1].Identity,
                Speaker = live[1].Name,
            },
            [live[2].Identity] = new SpeakerDecision
            {
                Action = new FixedSpeaker(),
                CueStart = live[2].Identity,
                Speaker = "Yuka Eura",
            },
        };
        var full = ExportLines(source, ops, cues, every);
        Assert.Equal("full", full.Summary.CoverageMode);
        Assert.Equal(3, full.Summary.SpeechLinesReviewed);
        Assert.Equal(0, full.Summary.SpeechLinesUnreviewed);
        Assert.Equal(100, full.Summary.CoveragePct);
        Assert.True(full.Summary.AllSpeechLinesReviewed);
        Assert.Equal(1, full.Summary.NonSpeechLines);
        Assert.Equal("0", DataRows(full.LinesTsv)[3][7]);
    }

    [Fact]
    public void SplitMergeAndDeleteRowsKeepOriginalCueIds()
    {
        var cues = new AssDialogueReader().Read(Path.Combine(RepoRoot(), "samples", "one-show", "sample.en.ass"));
        var live = CueFold.Apply(cues, []).Cues;
        var merge = ReviewEditor.Merge(live[0], live[1]);
        var merged = CueFold.Apply(cues, [merge.Op!]);
        var splitTarget = merged.Cues.Single(cue => cue.Identity == "0:00:08.00");
        var split = ReviewEditor.Split(splitTarget, 9, "Yuka Eura", "From the right.");
        var splitFold = CueFold.Apply(cues, [merge.Op!, split.Op!]);
        var deleted = ReviewEditor.Delete(splitFold.Cues.Single(cue => cue.Kind == CueKind.Note));
        var afterDelete = CueFold.Apply(cues, [merge.Op!, split.Op!, deleted.Op!]);
        var insert = ReviewEditor.Insert(afterDelete.Cues, afterDelete.SpentIdentities, 12, "Cheer.", "Crowd", note: false);
        var ops = new[] { merge.Op!, split.Op!, deleted.Op!, insert.Op! };
        var shown = CueFold.Apply(cues, ops).Cues;
        var exported = ExportLines(cues, ops, shown, new Dictionary<string, SpeakerDecision>());

        var rows = DataRows(exported.LinesTsv);
        var mergedRow = Assert.Single(rows, row => row[2] == "merge");
        Assert.Equal("0,1", mergedRow[1]);
        Assert.Equal("1", mergedRow[0]);
        var parts = rows.Where(row => row[2] == "split").ToArray();
        Assert.Equal(2, parts.Length);
        Assert.All(parts, row => Assert.Equal("3", row[1]));
        Assert.Equal("0", parts[0][8]);
        Assert.Equal("1", parts[1][8]);
        Assert.Equal("Yuka Akiyoshi", parts[0][5]);
        Assert.Equal("Yuka Eura", parts[1][6]);
        var kept = Assert.Single(rows, row => row[2] == "keep");
        Assert.Equal("4", kept[1]);
        Assert.Equal("0", kept[7]);
        var inserted = Assert.Single(rows, row => row[2] == "insert");
        Assert.Equal("", inserted[1]);
        Assert.Equal("Crowd", inserted[6]);
        Assert.Equal("crowd", inserted[10]);
        Assert.Equal("0", inserted[8]);
        var removed = Assert.Single(rows, row => row[2] == "delete");
        Assert.Equal("", removed[0]);
        Assert.Equal("2", removed[1]);
        Assert.Equal("0:00:05.00", removed[3]);
        Assert.Equal("0:00:07.50", removed[4]);
        Assert.Equal("Note", removed[5]);
        Assert.Equal("", removed[6]);
        Assert.Equal("0", removed[7]);
        Assert.DoesNotContain(rows, row => row[1] == "1" && row[2] == "delete");

        var counts = exported.Summary.Counts;
        Assert.Equal("1", parts[0][7]);
        Assert.Equal("1", parts[1][7]);
        Assert.Equal("1", inserted[7]);
        Assert.Equal("0", kept[7]);
        Assert.Equal(6, counts.LinesTotal);
        Assert.Equal(3, counts.LinesReviewed);
        Assert.Equal(2, counts.LinesUntouched);
        Assert.Equal(5, exported.Summary.SpeechLinesTotal);
        Assert.Equal(3, exported.Summary.SpeechLinesReviewed);
        Assert.Equal(2, exported.Summary.SpeechLinesUnreviewed);
        Assert.Equal(0, exported.Summary.NonSpeechLines);
        Assert.Equal("partial", exported.Summary.CoverageMode);
        Assert.Equal(1, counts.SpeakerChanges);
        Assert.Equal(2, counts.Splits);
        Assert.Equal(1, counts.SplitEvents);
        Assert.Equal(1, counts.Merges);
        Assert.Equal(1, counts.MergeEvents);
        Assert.Equal(1, counts.Inserts);
        Assert.Equal(1, counts.InsertEvents);
        Assert.Equal(1, counts.Deletes);
        Assert.Equal(1, counts.DeleteEvents);
        AssertCountsMatch(exported);
        Assert.Equal(1, exported.Summary.PerMemberFinalLineCounts["Kokoha Eguchi"]);
        Assert.Equal(1, exported.Summary.PerMemberFinalLineCounts["Yuka Akiyoshi"]);
        Assert.Equal(2, exported.Summary.PerMemberFinalLineCounts["Yuka Eura"]);
        Assert.Equal(1, exported.Summary.PerMemberFinalLineCounts["Crowd"]);
        Assert.False(exported.Summary.PerMemberFinalLineCounts.ContainsKey("Note"));
    }

    [Fact]
    public void DeleteRowsKeepTheNotesOfOriginalLinesAndInserts()
    {
        var source = new AssDialogueReader().Read(Path.Combine(RepoRoot(), "samples", "one-show", "sample.en.ass"));
        var live = CueFold.Apply(source, []).Cues;
        var original = live[0];
        var firstNote = ReviewEditor.AddNote(original, "cut this");
        var afterNote = CueFold.Apply(source, [firstNote.Op!]);
        var deleted = ReviewEditor.Delete(afterNote.Cues.Single(cue => cue.Identity == original.Identity));
        var afterDelete = CueFold.Apply(source, [firstNote.Op!, deleted.Op!]);
        var deletedOriginal = afterDelete.DeletedCues.Single(cue => cue.Identity == original.Identity);
        var secondNote = ReviewEditor.AddNote(deletedOriginal, "and this");
        var inserted = ReviewEditor.Insert(afterDelete.Cues, afterDelete.SpentIdentities, 6.5, "Cheer.", "Kokoha Eguchi", note: false);
        var withInsert = CueFold.Apply(source, [firstNote.Op!, deleted.Op!, secondNote.Op!, inserted.Op!]);
        var insertCue = withInsert.Cues.Single(cue => cue.Text == "Cheer.");
        var insertNote = ReviewEditor.AddNote(insertCue, "extra take");
        var notedInsert = CueFold.Apply(source, [firstNote.Op!, deleted.Op!, secondNote.Op!, inserted.Op!, insertNote.Op!]);
        var insertDelete = ReviewEditor.Delete(notedInsert.Cues.Single(cue => cue.Text == "Cheer."));
        PatchOp[] ops = [firstNote.Op!, deleted.Op!, secondNote.Op!, inserted.Op!, insertNote.Op!, insertDelete.Op!];
        var shown = CueFold.Apply(source, ops);
        Assert.Equal(2, shown.DeletedCues.Count);
        Assert.Equal(["cut this", "and this"], shown.DeletedCues.Single(cue => cue.CueId == original.CueId).LineNotes);
        Assert.Equal(["extra take"], shown.DeletedCues.Single(cue => cue.CueId.StartsWith("insert:", StringComparison.Ordinal)).LineNotes);

        var decisions = new Dictionary<string, SpeakerDecision>(StringComparer.Ordinal)
        {
            [original.Identity] = new SpeakerDecision
            {
                Action = new FixedSpeaker(),
                CueStart = original.Identity,
                CueId = original.CueId,
                Speaker = "Kokoha Eguchi",
                Note = "wrong person",
            },
            [insertCue.Identity] = new SpeakerDecision
            {
                Action = new FixedSpeaker(),
                CueStart = insertCue.Identity,
                CueId = insertCue.CueId,
                Speaker = "Kokoha Eguchi",
                Note = "not a line",
            },
        };
        var exported = ExportLines(source, ops, shown.Cues, decisions);
        var rows = DataRows(exported.LinesTsv);
        var originalRow = Assert.Single(rows, row => row[2] == "delete" && row[1] == original.CueId);
        Assert.Equal("0", originalRow[7]);
        Assert.Equal("0", originalRow[9]);
        Assert.Contains("cut this", originalRow[15]);
        Assert.Contains("and this", originalRow[15]);
        Assert.Contains("wrong person", originalRow[15]);
        var insertRow = Assert.Single(rows, row => row[2] == "delete" && row[1] == "");
        Assert.Contains("extra take", insertRow[15]);
        Assert.Contains("not a line", insertRow[15]);
        Assert.Equal(2, exported.Summary.Counts.Deletes);
        Assert.Equal(rows.Count(row => row[7] == "1"), exported.Summary.SpeechLinesReviewed);

        var restored = ReviewEditor.Undelete(deletedOriginal);
        var collapsed = PatchCollapse.WithoutUndone([deleted.Op!, insertDelete.Op!, restored.Op!]);
        Assert.Contains(collapsed, op => op.Op == PatchOpKind.Delete && op.CueId == insertCue.CueId);
        Assert.DoesNotContain(collapsed, op => op.Op == PatchOpKind.Delete && op.CueId == original.CueId);
        Assert.DoesNotContain(collapsed, op => op.Op == PatchOpKind.Undelete);
        var undoLatest = ReviewEditor.Undo(insertDelete.Op!, PatchOpKind.UndoDelete);
        var popped = PatchCollapse.WithoutUndone([deleted.Op!, insertDelete.Op!, undoLatest.Op!]);
        Assert.Contains(popped, op => op.Op == PatchOpKind.Delete && op.CueId == original.CueId);
        Assert.DoesNotContain(popped, op => op.CueId == insertCue.CueId);
    }

    [Fact]
    public void DeleteButtonLabelTracksUndeleteDeleteAndUndo()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, _) = OpenView(deferWrites: true, writes: queue);
            var labels = new List<string>();
            view.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainWindowViewModel.DeleteButtonText))
                {
                    labels.Add(view.DeleteButtonText);
                }
            };

            var first = view.Rows[0];
            var second = view.Rows[1];
            view.Selected = first;
            labels.Clear();
            view.Selected = first;
            Assert.Equal("Delete", view.DeleteButtonText);
            Assert.Equal("Delete", labels[^1]);

            labels.Clear();
            view.DeleteCommand.Execute(null);
            Assert.Equal("Delete", view.DeleteButtonText);
            Assert.Equal("Delete", labels[^1]);

            labels.Clear();
            view.SetQueue(CueQueueMode.Deleted);
            var deleted = Assert.Single(view.VisibleRows);
            Assert.Same(deleted, view.Selected);
            Assert.Equal("Undelete", view.DeleteButtonText);
            Assert.Equal("Undelete", labels[^1]);

            labels.Clear();
            view.DeleteCommand.Execute(null);
            Assert.Equal(CueQueueMode.All, view.QueueMode);
            Assert.Same(deleted, view.Selected);
            Assert.False(view.Selected.Cue.Deleted);
            Assert.Equal("Delete", view.DeleteButtonText);
            Assert.Equal("Delete", labels[^1]);

            view.Selected = second;
            view.DeleteCommand.Execute(null);
            labels.Clear();
            view.UndoDelete();
            Assert.Equal(CueQueueMode.All, view.QueueMode);
            Assert.False(view.Selected!.Cue.Deleted);
            Assert.Equal("Delete", view.DeleteButtonText);
            Assert.Equal("Delete", labels[^1]);

            view.Selected = deleted;
            view.DeleteCommand.Execute(null);
            view.Selected = second;
            view.DeleteCommand.Execute(null);
            view.SetQueue(CueQueueMode.Deleted);
            Assert.Equal(2, view.VisibleRows.Count);
            Assert.Equal("Undelete", view.DeleteButtonText);
            labels.Clear();
            view.UndoDelete();
            Assert.False(view.Selected!.Cue.Deleted);
            Assert.Equal("Delete", view.DeleteButtonText);
            Assert.Equal("Delete", labels[^1]);

            if (view.QueueMode != CueQueueMode.Deleted)
            {
                view.SetQueue(CueQueueMode.Deleted);
            }

            view.Selected = view.VisibleRows[0];
            view.PurgeCommand.Execute(null);
            labels.Clear();
            view.UndoPurge();
            Assert.Equal(CueQueueMode.Deleted, view.QueueMode);
            Assert.True(view.Selected!.Cue.Deleted);
            Assert.Equal("Undelete", view.DeleteButtonText);
            Assert.Equal("Undelete", labels[^1]);
        }
        finally
        {
            queue.ReleaseWrites();
        }
    }

    [Fact]
    public void DeletedViewEditsNotesAndUndeleteRestoresTheLine()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, clock) = OpenView(deferWrites: true, writes: queue);
            var directory = view.ShowDirectory!;
            view.Selected = view.Rows[0];
            Assert.Equal("Delete", view.DeleteButtonText);
            view.LineNoteText = "cut this";
            view.AddLineNoteCommand.Execute(null);
            var identity = view.Selected!.Cue.Identity;
            view.DeleteCommand.Execute(null);
            Assert.DoesNotContain(view.Rows, row => row.Cue.Identity == identity);
            Assert.Equal("Delete", view.DeleteButtonText);

            view.SetQueue(CueQueueMode.Deleted);
            var deleted = Assert.Single(view.VisibleRows);
            Assert.Equal(identity, deleted.Cue.Identity);
            Assert.Equal("Undelete", view.DeleteButtonText);
            Assert.Equal(CueQueueMode.Deleted, view.QueueMode);
            Assert.Contains(clock.Seeks, seconds => Math.Abs(seconds - deleted.Cue.DisplayStartSeconds) < 0.001);
            view.LineNoteText = "checked the take";
            view.AddLineNoteCommand.Execute(null);
            view.SpeakerNoteText = "not this speaker";
            view.SaveSpeakerNoteCommand.Execute(null);
            Assert.DoesNotContain("before a speaker note", view.Status);
            Assert.Contains("cut this", view.Detail);
            Assert.Contains("checked the take", view.Detail);
            Assert.Contains("not this speaker", view.Detail);

            view.SaveAndExportReview();
            var row = Assert.Single(DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines))), line => line[2] == "delete");
            Assert.Contains("cut this", row[15]);
            Assert.Contains("checked the take", row[15]);
            Assert.Contains("not this speaker", row[15]);
            Assert.Equal("0", row[7]);

            view.DeleteCommand.Execute(null);
            Assert.Equal(CueQueueMode.All, view.QueueMode);
            Assert.Equal("Delete", view.DeleteButtonText);
            var restored = Assert.Single(view.Rows, item => item.Cue.Identity == identity);
            Assert.Same(restored, view.Selected);
            Assert.Contains("cut this", view.Detail);
            Assert.Contains("checked the take", view.Detail);
            Assert.Contains("not this speaker", view.Detail);
            Assert.DoesNotContain(view.VisibleRows, item => item.Cue.Deleted);

            var reloaded = OpenView(directory: directory).View;
            var back = reloaded.Rows.Single(item => item.Cue.Identity == identity);
            reloaded.Selected = back;
            Assert.Contains("checked the take", reloaded.Detail);
            Assert.Contains("not this speaker", reloaded.Detail);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void PurgeDropsAnInsertFromExportAndLeavesABareDeleteForAnOriginal()
    {
        var source = new AssDialogueReader().Read(Path.Combine(RepoRoot(), "samples", "one-show", "sample.en.ass"));
        var live = CueFold.Apply(source, []).Cues;
        var original = live[0];
        var noted = ReviewEditor.AddNote(original, "cut this");
        var afterNote = CueFold.Apply(source, [noted.Op!]);
        var deleted = ReviewEditor.Delete(afterNote.Cues.Single(cue => cue.CueId == original.CueId));
        var inserted = ReviewEditor.Insert(afterNote.Cues, afterNote.SpentIdentities, 6.5, "Cheer.", "Kokoha Eguchi", note: false);
        var withInsert = CueFold.Apply(source, [noted.Op!, deleted.Op!, inserted.Op!]);
        var insertCue = withInsert.Cues.Single(cue => cue.Text == "Cheer.");
        var insertNote = ReviewEditor.AddNote(insertCue, "extra take");
        var notedInsert = CueFold.Apply(source, [noted.Op!, deleted.Op!, inserted.Op!, insertNote.Op!]);
        var insertDelete = ReviewEditor.Delete(notedInsert.Cues.Single(cue => cue.CueId == insertCue.CueId));
        var purgeInsert = ReviewEditor.Purge(notedInsert.Cues.Single(cue => cue.CueId == insertCue.CueId) with { Deleted = true });
        var deletedOriginal = CueFold.Apply(source, [noted.Op!, deleted.Op!]).DeletedCues.Single();
        var purgeOriginal = ReviewEditor.Purge(deletedOriginal);
        PatchOp[] history =
        [
            noted.Op!,
            deleted.Op!,
            inserted.Op!,
            insertNote.Op!,
            insertDelete.Op!,
            purgeInsert.Op!,
            purgeOriginal.Op!,
        ];

        Assert.Contains(history, op => op.Op == PatchOpKind.Purge && op.CueId == insertCue.CueId);
        Assert.Contains(history, op => op.Op == PatchOpKind.Purge && op.CueId == original.CueId);
        var canonical = PatchCollapse.Canonical(history);
        Assert.DoesNotContain(canonical, op => op.Op == PatchOpKind.Purge);
        Assert.DoesNotContain(canonical, op => op.CueId == insertCue.CueId);
        Assert.DoesNotContain(canonical, op => op.Op == PatchOpKind.Note);
        var bare = Assert.Single(canonical, op => op.Op == PatchOpKind.Delete);
        Assert.Equal(original.CueId, bare.CueId);
        Assert.Null(bare.Comment);

        var older = new[] { noted.Op!, deleted.Op! };
        Assert.Equal(
            older.Select(op => JsonSerializer.Serialize(op, ReviewJson.Options)),
            PatchCollapse.Canonical(older).Select(op => JsonSerializer.Serialize(op, ReviewJson.Options)));

        var folded = CueFold.Apply(source, history);
        Assert.DoesNotContain(folded.Cues, cue => cue.CueId == original.CueId || cue.CueId == insertCue.CueId);
        Assert.DoesNotContain(folded.DeletedCues, cue => cue.CueId == original.CueId || cue.CueId == insertCue.CueId);
        Assert.Equal([insertCue.CueId, original.CueId], folded.PurgedCues.Select(cue => cue.CueId).ToArray());

        var decisions = new Dictionary<string, SpeakerDecision>(StringComparer.Ordinal)
        {
            [original.Identity] = new SpeakerDecision
            {
                Action = new FixedSpeaker(),
                CueStart = original.Identity,
                CueId = original.CueId,
                Speaker = "Kokoha Eguchi",
                Note = "wrong person",
            },
            [insertCue.Identity] = new SpeakerDecision
            {
                Action = new FixedSpeaker(),
                CueStart = insertCue.Identity,
                CueId = insertCue.CueId,
                Speaker = "Kokoha Eguchi",
                Note = "not a line",
            },
        };
        var exported = ExportLines(source, history, folded.Cues, decisions);
        var rows = DataRows(exported.LinesTsv);
        Assert.DoesNotContain(rows, row => row[2] == "delete");
        Assert.DoesNotContain(rows, row => row[1] == original.CueId);
        Assert.DoesNotContain(rows, row => row[2] == "insert");
        Assert.Equal(0, exported.Summary.Counts.Deletes);
        Assert.Equal(0, exported.Summary.Counts.DeleteEvents);
        Assert.Equal(0, exported.Summary.Counts.Inserts);
        Assert.Equal(0, exported.Summary.Counts.InsertEvents);
        Assert.Equal(folded.Cues.Count, exported.Summary.Counts.LinesTotal);

        var undoOriginal = ReviewEditor.Undo(purgeOriginal.Op!, PatchOpKind.UndoPurge);
        var afterOriginal = history.Append(undoOriginal.Op!).ToArray();
        var originalBack = CueFold.Apply(source, afterOriginal);
        var restoredOriginal = Assert.Single(originalBack.DeletedCues);
        Assert.Equal(original.CueId, restoredOriginal.CueId);
        Assert.Equal(["cut this"], restoredOriginal.LineNotes);
        Assert.Equal([insertCue.CueId], originalBack.PurgedCues.Select(cue => cue.CueId).ToArray());
        var originalRow = ExportLines(source, afterOriginal, originalBack.Cues, decisions);
        var originalDelete = Assert.Single(DataRows(originalRow.LinesTsv), row => row[2] == "delete");
        Assert.Equal(original.CueId, originalDelete[1]);
        Assert.Contains("cut this", originalDelete[15]);
        Assert.Contains("wrong person", originalDelete[15]);
        Assert.Equal(1, originalRow.Summary.Counts.Deletes);
        Assert.Equal(0, originalRow.Summary.Counts.InsertEvents);

        var undoInsert = ReviewEditor.Undo(purgeInsert.Op!, PatchOpKind.UndoPurge);
        var afterBoth = afterOriginal.Append(undoInsert.Op!).ToArray();
        var bothBack = CueFold.Apply(source, afterBoth);
        Assert.Empty(bothBack.PurgedCues);
        Assert.Equal(["cut this"], bothBack.DeletedCues.Single(cue => cue.CueId == original.CueId).LineNotes);
        Assert.Equal(["extra take"], bothBack.DeletedCues.Single(cue => cue.CueId == insertCue.CueId).LineNotes);
        var bothRows = ExportLines(source, afterBoth, bothBack.Cues, decisions);
        Assert.Equal(2, bothRows.Summary.Counts.Deletes);
        Assert.Equal(2, bothRows.Summary.Counts.DeleteEvents);
        Assert.Equal(1, bothRows.Summary.Counts.InsertEvents);
        Assert.Equal(0, bothRows.Summary.Counts.Inserts);
        var insertRow = Assert.Single(DataRows(bothRows.LinesTsv), row => row[2] == "delete" && row[1] == "");
        Assert.Contains("extra take", insertRow[15]);
        Assert.Contains("not a line", insertRow[15]);

        var crossed = PatchCollapse.WithoutUndone([deleted.Op!, purgeOriginal.Op!, undoOriginal.Op!]);
        Assert.Contains(crossed, op => op.Op == PatchOpKind.Delete && op.CueId == original.CueId);
        Assert.DoesNotContain(crossed, op => op.Op == PatchOpKind.Purge);
        var poppedDelete = PatchCollapse.WithoutUndone(
            [deleted.Op!, purgeOriginal.Op!, ReviewEditor.Undo(deleted.Op!, PatchOpKind.UndoDelete).Op!]);
        Assert.DoesNotContain(poppedDelete, op => op.Op == PatchOpKind.Delete);
        Assert.Contains(poppedDelete, op => op.Op == PatchOpKind.Purge);
    }

    [Fact]
    public void PurgeButtonIsShownOnlyWhileDeletedLinesIsActive()
    {
        var axaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "HktReview.App", "MainWindow.axaml"));
        var purgeAt = axaml.IndexOf("Content=\"Delete permanently\"", StringComparison.Ordinal);
        var insertAt = axaml.IndexOf("Content=\"Insert note\"", StringComparison.Ordinal);
        Assert.True(purgeAt > insertAt);
        Assert.Contains("IsVisible=\"{Binding ShowPurgeButton}\"", axaml);

        var (view, _) = OpenView();
        Assert.Equal(CueQueueMode.All, view.QueueMode);
        Assert.False(view.ShowPurgeButton);
        foreach (var mode in new[]
        {
            CueQueueMode.All,
            CueQueueMode.High,
            CueQueueMode.Medium,
            CueQueueMode.Unsure,
            CueQueueMode.SpotCheck,
        })
        {
            view.SetQueue(mode);
            Assert.False(view.ShowPurgeButton);
            Assert.False(view.CanPurge);
        }

        view.SetQueue(CueQueueMode.Deleted);
        Assert.True(view.ShowPurgeButton);
        Assert.False(view.CanPurge);
        Assert.False(view.PurgeCommand.CanExecute(null));

        view.SetQueue(CueQueueMode.High);
        Assert.False(view.ShowPurgeButton);
    }

    [Fact]
    public void DeletedViewPurgesTheSelectedLineAndRightClickRestoresIt()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, clock) = OpenView(deferWrites: true, writes: queue);
            var directory = view.ShowDirectory!;
            var baseline = view.Rows.Count;
            var kept = view.Rows[2];
            view.Selected = view.Rows[0];
            Assert.False(view.ShowPurgeButton);
            Assert.False(view.CanPurge);
            Assert.False(view.PurgeCommand.CanExecute(null));

            var original = view.Selected.Cue;
            view.LineNoteText = "cut this";
            view.AddLineNoteCommand.Execute(null);
            view.DeleteCommand.Execute(null);
            var second = view.Selected!.Cue;
            view.LineNoteText = "also cut";
            view.AddLineNoteCommand.Execute(null);
            view.DeleteCommand.Execute(null);

            view.SyncPlayhead();
            clock.PositionSeconds = 6.5;
            view.SelectedSpeaker = "Kokoha Eguchi";
            view.EditorText = "A new line";
            view.InsertCommand.Execute(null);
            var inserted = view.Rows.Single(row => row.Text == "A new line");
            view.Selected = inserted;
            view.LineNoteText = "extra take";
            view.AddLineNoteCommand.Execute(null);
            view.SpeakerNoteText = "not a line";
            view.SaveSpeakerNoteCommand.Execute(null);
            Assert.DoesNotContain("before a speaker note", view.Status);
            view.DeleteCommand.Execute(null);
            Assert.Same(kept, view.Rows.Single(row => row.Cue.Identity == kept.Cue.Identity));

            view.SetQueue(CueQueueMode.Deleted);
            Assert.Equal(3, view.VisibleRows.Count);
            Assert.True(view.ShowPurgeButton);
            Assert.True(view.CanPurge);
            Assert.True(view.PurgeCommand.CanExecute(null));
            view.Selected = view.VisibleRows.Single(row => row.Cue.CueId == original.CueId);
            view.SpeakerNoteText = "wrong person";
            view.SaveSpeakerNoteCommand.Execute(null);
            view.Selected = view.VisibleRows.Single(row => row.Cue.CueId == second.CueId);
            view.SpeakerNoteText = "second voice";
            view.SaveSpeakerNoteCommand.Execute(null);

            view.Selected = view.VisibleRows.Single(row => row.Cue.CueId == inserted.Cue.CueId);
            view.PurgeCommand.Execute(null);
            Assert.DoesNotContain(view.VisibleRows, row => row.Cue.CueId == inserted.Cue.CueId);
            Assert.True(view.CanPurge);
            Assert.Same(kept, view.Rows.Single(row => row.Cue.Identity == kept.Cue.Identity));
            view.SaveAndExportReview();

            var history = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitleHistory));
            Assert.Contains("\"op\":\"purge\"", history);
            Assert.Contains("insert:0:00:06.50", history);
            Assert.Contains("extra take", history);
            var canonical = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch));
            Assert.DoesNotContain("insert:0:00:06.50", canonical);
            Assert.DoesNotContain("extra take", canonical);
            Assert.DoesNotContain("\"op\":\"purge\"", canonical);
            var speakers = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
            Assert.DoesNotContain("insert:0:00:06.50", speakers);
            Assert.DoesNotContain("not a line", speakers);
            Assert.Contains("wrong person", speakers);
            Assert.Contains("second voice", speakers);
            Assert.Contains("not a line", File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerHistory)));
            var rows = DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines)));
            Assert.DoesNotContain(rows, row => row[2] == "insert" || row[1] == "");
            Assert.Equal(2, rows.Count(row => row[2] == "delete"));
            using (var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewSummary))))
            {
                var counts = summary.RootElement.GetProperty("counts");
                Assert.Equal(0, counts.GetProperty("inserts").GetInt32());
                Assert.Equal(0, counts.GetProperty("insert_events").GetInt32());
                Assert.Equal(2, counts.GetProperty("deletes").GetInt32());
                Assert.Equal(2, counts.GetProperty("delete_events").GetInt32());
                Assert.Equal(baseline, counts.GetProperty("lines_total").GetInt32());
            }

            view.Selected = view.VisibleRows.Single(row => row.Cue.CueId == second.CueId);
            view.PurgeCommand.Execute(null);
            view.Selected = view.VisibleRows.Single(row => row.Cue.CueId == original.CueId);
            view.PurgeCommand.Execute(null);
            Assert.Empty(view.VisibleRows);
            Assert.False(view.CanPurge);
            Assert.False(view.PurgeCommand.CanExecute(null));
            Assert.Same(kept, view.Rows.Single(row => row.Cue.Identity == kept.Cue.Identity));
            view.SaveAndExportReview();

            var purgedRows = DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines)));
            Assert.DoesNotContain(purgedRows, row => row[2] == "delete");
            Assert.DoesNotContain(purgedRows, row => row[1] == original.CueId || row[1] == second.CueId);
            using (var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewSummary))))
            {
                var counts = summary.RootElement.GetProperty("counts");
                Assert.Equal(0, counts.GetProperty("deletes").GetInt32());
                Assert.Equal(0, counts.GetProperty("delete_events").GetInt32());
                Assert.Equal(0, counts.GetProperty("inserts").GetInt32());
                Assert.Equal(0, counts.GetProperty("insert_events").GetInt32());
                Assert.Equal(baseline - 2, counts.GetProperty("lines_total").GetInt32());
            }

            view.FlushWrites();
            canonical = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch));
            Assert.Contains("\"op\":\"delete\"", canonical);
            Assert.Contains("\"cue_id\":\"0\"", canonical);
            Assert.Contains("\"cue_id\":\"1\"", canonical);
            Assert.DoesNotContain("cut this", canonical);
            Assert.DoesNotContain("also cut", canonical);
            Assert.DoesNotContain("insert:", canonical);
            Assert.DoesNotContain("\"op\":\"purge\"", canonical);
            history = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitleHistory));
            Assert.Equal(3, history.Split("\"op\":\"purge\"").Length - 1);
            Assert.Contains("cut this", history);
            Assert.Contains("extra take", history);
            speakers = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
            Assert.DoesNotContain("wrong person", speakers);
            Assert.DoesNotContain("second voice", speakers);
            Assert.DoesNotContain("not a line", speakers);

            view.UndoPurge();
            var restoredOriginal = Assert.Single(view.VisibleRows);
            Assert.Equal(original.CueId, restoredOriginal.Cue.CueId);
            Assert.Equal(CueQueueMode.Deleted, view.QueueMode);
            Assert.Contains("cut this", view.Detail);
            Assert.Contains("wrong person", view.Detail);
            Assert.True(view.CanPurge);

            view.UndoPurge();
            view.Selected = view.VisibleRows.Single(row => row.Cue.CueId == second.CueId);
            Assert.Contains("also cut", view.Detail);
            Assert.Contains("second voice", view.Detail);
            Assert.DoesNotContain(view.VisibleRows, row => row.Cue.CueId.StartsWith("insert:", StringComparison.Ordinal));

            view.UndoPurge();
            view.Selected = view.VisibleRows.Single(row => row.Text == "A new line");
            Assert.Contains("extra take", view.Detail);
            Assert.Contains("not a line", view.Detail);
            Assert.Equal(3, view.VisibleRows.Count);

            view.SetQueue(CueQueueMode.All);
            Assert.False(view.ShowPurgeButton);
            Assert.False(view.CanPurge);
            view.SetQueue(CueQueueMode.Deleted);
            view.Selected = null;
            Assert.True(view.ShowPurgeButton);
            Assert.False(view.CanPurge);
            Assert.False(view.PurgeCommand.CanExecute(null));
            view.Selected = view.VisibleRows[0];
            Assert.True(view.PurgeCommand.CanExecute(null));

            view.SaveAndExportReview();
            var restoredRows = DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines)));
            Assert.Contains(restoredRows, row => row[2] == "delete" && row[1] == original.CueId && row[15].Contains("cut this", StringComparison.Ordinal) && row[15].Contains("wrong person", StringComparison.Ordinal));
            Assert.Contains(restoredRows, row => row[2] == "delete" && row[15].Contains("extra take", StringComparison.Ordinal) && row[15].Contains("not a line", StringComparison.Ordinal));
            view.FlushWrites();
            canonical = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch));
            Assert.Contains("cut this", canonical);
            Assert.Contains("extra take", canonical);
            Assert.Contains("\"cue_id\":\"insert:0:00:06.50\"", canonical);
            Assert.DoesNotContain("\"op\":\"purge\"", canonical);
            Assert.DoesNotContain("\"op\":\"undo_purge\"", canonical);
            history = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitleHistory));
            Assert.Equal(3, history.Split("\"op\":\"undo_purge\"").Length - 1);
            speakers = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
            Assert.Contains("not a line", speakers);
            Assert.Contains("wrong person", speakers);
            Assert.Contains("insert:0:00:06.50", speakers);

            var reloadQueue = new ReviewWriteQueue();
            try
            {
                var reloaded = OpenView(directory: directory, deferWrites: true, writes: reloadQueue).View;
                reloaded.SetQueue(CueQueueMode.Deleted);
                Assert.Equal(3, reloaded.VisibleRows.Count);
                reloaded.Selected = reloaded.VisibleRows.Single(row => row.Text == "A new line");
                Assert.Contains("extra take", reloaded.Detail);
                Assert.Contains("not a line", reloaded.Detail);
                reloaded.Selected = reloaded.VisibleRows.Single(row => row.Cue.CueId == original.CueId);
                Assert.Contains("cut this", reloaded.Detail);
                Assert.Contains("wrong person", reloaded.Detail);
                reloaded.FlushWrites();
            }
            finally
            {
                reloadQueue.ReleaseWrites();
                reloadQueue.Dispose();
            }
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void ReviewLineCarriesOverlapGuestAndEscapedNotes()
    {
        var source = new[] { Sample("0:00:01.00", "0:00:03.20", "Kokoha Eguchi", "Hello") };
        var live = CueFold.Apply(source, []).Cues[0];
        var speaker = ReviewEditor.SetSpeaker(live, "Mina Tanaka", guest: true);
        var noted = ReviewEditor.AddNote(live, "a\tb\nc");
        var ops = new[] { speaker.Op!, noted.Op! };
        var cues = CueFold.Apply(source, ops).Cues;
        var decisions = new Dictionary<string, SpeakerDecision>(StringComparer.Ordinal)
        {
            [live.Identity] = new SpeakerDecision
            {
                Action = new FixedSpeaker(),
                CueStart = live.Identity,
                Speaker = "Mina Tanaka",
                Guest = true,
                SoloClean = true,
                Note = "real name Mina",
            },
        };
        var item = new OverlapItem("0:00:01.00", "0:00:03.20", "", "Hello", "", "Kokoha Eguchi", "high", []);
        var review = new OverlapReview(
            item.CueStart,
            item.CueEnd,
            new RealOverlap(),
            "Mina Tanaka",
            "Yuka Eura",
            "yes",
            "");
        var exported = ReviewLineExport.Build(new ReviewExportInput
        {
            Source = source,
            Ops = ops,
            Cues = cues,
            Decisions = decisions,
            Overlaps = [item],
            OverlapReviews = new Dictionary<string, OverlapReview>(StringComparer.Ordinal)
            {
                [OverlapReview.Key(item.CueStart, item.CueEnd)] = review,
            },
            AppVersion = "1.0.0.0+abc1234",
            ExportTime = new DateTimeOffset(2026, 12, 4, 16, 56, 0, TimeSpan.FromHours(9)),
        });

        var row = Assert.Single(DataRows(exported.LinesTsv));
        Assert.Equal("edit", row[2]);
        Assert.Equal("1", row[7]);
        Assert.Equal("1", row[8]);
        Assert.Equal("1", row[9]);
        Assert.Equal("", row[10]);
        Assert.Equal("real_overlap", row[11]);
        Assert.Equal("Mina Tanaka", row[12]);
        Assert.Equal("Yuka Eura", row[13]);
        Assert.Equal("yes", row[14]);
        Assert.Equal(@"guest: Mina Tanaka | a\tb\nc | real name Mina", row[15]);
        Assert.Equal(16, row.Length);
        Assert.Equal("1.0.0.0+abc1234", exported.Summary.AppVersion);
        Assert.Equal(1, exported.Summary.Counts.OverlapsMarked);
        Assert.Equal(1, exported.Summary.Counts.SoloCleanTicks);
    }


    [Fact]
    public void SaveAndExportWritesANumberedZipAndSkipsExistingNumbers()
    {
        var directory = CopySample();
        var review = Path.Combine(directory, "review");
        Directory.CreateDirectory(review);
        var earlier = Path.Combine(review, "sample-show_review1_19990101.zip");
        File.WriteAllBytes(earlier, [0x50, 0x4B]);
        var (view, _) = OpenView(directory: directory);
        view.Selected = view.Rows[0];
        view.ConfirmCommand.Execute(null);
        Assert.True(view.Rows[0].Reviewed);
        Assert.Contains("✓", view.Rows[0].ReviewMark);

        view.Selected = view.Rows[1];
        view.EditorText = "Hello, everyone!";
        view.SetTextCommand.Execute(null);
        Assert.False(view.Rows[1].Reviewed);
        Assert.DoesNotContain("✓", view.Rows[1].ReviewMark);
        Assert.Equal(CueKind.Note, view.Rows[2].Cue.Kind);
        Assert.False(view.Rows[2].Reviewed);

        var patch = File.ReadAllBytes(Path.Combine(directory, ShowPaths.SubtitlePatch));
        view.SaveAndExportReview();
        Assert.Equal(patch, File.ReadAllBytes(Path.Combine(directory, ShowPaths.SubtitlePatch)));
        Assert.True(File.Exists(earlier));
        Assert.False(File.Exists(Path.Combine(directory, "review/review_views.jsonl")));
        Assert.False(File.Exists(Path.Combine(directory, OverlapReviewStore.ExportPath)));

        var created = Directory.GetFiles(review, "sample-show_review2_*.zip");
        var zipPath = Assert.Single(created);
        Assert.Matches(@"sample-show_review2_\d{8}\.zip$", Path.GetFileName(zipPath));
        Assert.Equal(zipPath, view.Status);
        var names = ZipNames(zipPath);
        Assert.Contains("review_summary.json", names);
        Assert.Contains("review_lines.tsv", names);
        Assert.Contains("review_decisions.jsonl", names);
        Assert.Contains("review_decisions.history.jsonl", names);
        Assert.Contains("speaker_decisions.jsonl", names);
        Assert.DoesNotContain("overlaps_review.tsv", names);
        Assert.DoesNotContain("overlaps_review.jsonl", names);
        Assert.DoesNotContain("review_views.jsonl", names);

        using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewSummary)));
        Assert.Equal(2, summary.RootElement.GetProperty("review_number").GetInt32());
        Assert.Equal(Path.GetFileName(zipPath), summary.RootElement.GetProperty("zip_name").GetString());
        Assert.Equal("partial", summary.RootElement.GetProperty("coverage_mode").GetString());
        Assert.Equal(4, summary.RootElement.GetProperty("speech_lines_total").GetInt32());
        Assert.Equal(1, summary.RootElement.GetProperty("speech_lines_reviewed").GetInt32());
        Assert.Equal(3, summary.RootElement.GetProperty("speech_lines_unreviewed").GetInt32());
        Assert.Equal(25, summary.RootElement.GetProperty("coverage_pct").GetDouble());
        Assert.False(summary.RootElement.GetProperty("all_speech_lines_reviewed").GetBoolean());
        Assert.Equal(1, summary.RootElement.GetProperty("non_speech_lines").GetInt32());

        var rows = DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines)));
        Assert.Equal("1", rows[0][7]);
        Assert.Equal("0", rows[1][7]);
        Assert.Equal("Note", rows[2][6]);
        Assert.Equal("0", rows[2][7]);

        view.SaveAndExportReview();
        Assert.Single(Directory.GetFiles(review, "sample-show_review2_*.zip"));
        Assert.Single(Directory.GetFiles(review, "sample-show_review3_*.zip"));
        Assert.True(File.Exists(earlier));
    }

    [Fact]
    public void SaveAndExportIncludesOverlapsOnlyWhenLoaded()
    {
        var plain = CopySample();
        OpenView(directory: plain).View.SaveAndExportReview();
        Assert.DoesNotContain("overlaps_review.tsv", ZipNames(Assert.Single(Directory.GetFiles(Path.Combine(plain, "review"), "*.zip"))));

        var directory = CopySample();
        File.WriteAllText(
            Path.Combine(directory, OverlapReviewStore.FileName),
            """
            cue_start	cue_end	segment	text	ja_text	main_speaker	main_confidence	second_voice	change_from	change_to	change_time	conf	margin	sl	sr	n_cands	source_mode	cat
            0:00:01.00	0:00:03.20	intro	Hello	こんにちは	Kokoha Eguchi	medium	Yuka Akiyoshi	Kokoha Eguchi	Yuka Akiyoshi	0:00:02.50	0.5	0.1	0.5	0.4	1	bankonly	clean

            """);
        var view = OpenView(directory: directory).View;
        Assert.True(view.HasOverlaps);
        var item = Assert.Single(view.OverlapItems);
        item.Verdict = "real_overlap";
        item.LineSpeaker = "Yuka Akiyoshi";
        view.SaveAndExportReview();
        var exported = File.ReadAllText(Path.Combine(directory, OverlapReviewStore.ExportPath));
        Assert.Contains("line_speaker\tcut_off_speaker\tstack_sub", exported);
        Assert.Contains("real_overlap", exported);
        var names = ZipNames(Assert.Single(Directory.GetFiles(Path.Combine(directory, "review"), "*.zip")));
        Assert.Contains("overlaps_review.tsv", names);
        Assert.Contains("overlaps_review.jsonl", names);
        Assert.Contains("review_lines.tsv", names);
    }

    [Fact]
    public void SaveAndExportReplacesTheOldExportControls()
    {
        var axaml = File.ReadAllText(Path.Combine(RepoRoot(), "src/HktReview.App/MainWindow.axaml"));
        Assert.Contains("Save &amp; export review", axaml);
        Assert.DoesNotContain("I checked every line", axaml);
        Assert.DoesNotContain("Export overlaps", axaml);
        Assert.DoesNotContain("Export review", axaml);
        Assert.DoesNotContain("review_views.jsonl", File.ReadAllText(Path.Combine(RepoRoot(), "src/HktReview.IO/ShowPaths.cs")));
    }

    [Fact]
    public void InsertAndSplitRowsAreReviewedAndAPlainKeepIsNot()
    {
        var directory = CopySample();
        var (view, _) = OpenView(directory: directory);
        var live = view.Rows.Select(row => row.Cue).ToList();
        var split = ReviewEditor.Split(live.Single(cue => cue.Identity == "0:00:08.00"), 9, "Yuka Eura", "From the right.");
        var insert = ReviewEditor.Insert(live, new HashSet<string>(), 12, "Cheer.", "Crowd", note: false);
        Assert.True(split.Ok);
        Assert.True(insert.Ok);
        var log = new SubtitlePatchLog();
        log.Append(directory, split.Op!);
        log.Append(directory, insert.Op!);

        var again = OpenView(directory: directory).View;
        var halves = again.Rows.Where(row => row.Cue.CueId is "3" or "3.1").ToArray();
        Assert.Equal(2, halves.Length);
        Assert.All(halves, row =>
        {
            Assert.True(row.Reviewed);
            Assert.Contains("✓", row.ReviewMark);
        });
        var created = Assert.Single(again.Rows, row => row.Cue.CueId.StartsWith("insert:", StringComparison.Ordinal));
        Assert.True(created.Reviewed);
        Assert.Contains("✓", created.ReviewMark);
        var untouched = Assert.Single(again.Rows, row => row.Cue.Identity == "0:00:10.00");
        Assert.False(untouched.Reviewed);
        Assert.DoesNotContain("✓", untouched.ReviewMark);

        again.SaveAndExportReview();
        var rows = DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines)));
        Assert.Equal(2, rows.Count(row => row[2] == "split" && row[7] == "1"));
        Assert.Equal(1, rows.Count(row => row[2] == "insert" && row[7] == "1"));
        Assert.Contains(rows, row => row[2] == "keep" && row[1] == "4" && row[7] == "0");
    }

    [Fact]
    public void ShowIdFallsBackToTheFolderNameUsedOnTheZip()
    {
        var directory = CopySample();
        var manifestPath = Path.Combine(directory, "show.json");
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifestPath))!.AsObject();
        manifest.Remove("id");
        File.WriteAllText(manifestPath, manifest.ToJsonString());
        var view = OpenView(directory: directory).View;
        view.SaveAndExportReview();

        var folder = new DirectoryInfo(directory).Name;
        using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewSummary)));
        Assert.Equal(folder, summary.RootElement.GetProperty("show_id").GetString());
        var zipName = summary.RootElement.GetProperty("zip_name").GetString()!;
        Assert.StartsWith(folder + "_review1_", zipName);
        Assert.Equal(Path.Combine(directory, "review", zipName), view.Status);
    }

    [Fact]
    public void SummaryCountsMatchTheTsvAndDeletesAreNotUntouched()
    {
        var source = new[]
        {
            Sample("0:00:01.00", "0:00:03.00", "Kokoha Eguchi", "Hello"),
            Sample("0:00:04.00", "0:00:06.00", "Kokoha Fujino", "Here"),
        };
        var live = CueFold.Apply(source, []).Cues;
        var inserted = ReviewEditor.Insert(live, new HashSet<string>(), 8, "Cheer.", "Crowd", note: false);
        Assert.True(inserted.Ok);
        var withInsert = CueFold.Apply(source, [inserted.Op!]);
        var created = withInsert.Cues.Single(cue => cue.CueId.StartsWith("insert:", StringComparison.Ordinal));
        var deleted = ReviewEditor.Delete(created);
        var ops = new[] { inserted.Op!, deleted.Op! };
        var cues = CueFold.Apply(source, ops).Cues;
        var exported = ExportLines(source, ops, cues, new Dictionary<string, SpeakerDecision>());
        var rows = DataRows(exported.LinesTsv);

        Assert.DoesNotContain(rows, row => row[2] == "insert");
        Assert.Equal(1, exported.Summary.Counts.InsertEvents);
        Assert.Equal(0, exported.Summary.Counts.Inserts);
        Assert.Equal(1, exported.Summary.Counts.Deletes);
        Assert.Equal(1, exported.Summary.Counts.DeleteEvents);
        Assert.Equal(2, exported.Summary.Counts.LinesUntouched);
        Assert.Equal(0, exported.Summary.Counts.LinesReviewed);
        Assert.Equal(3, exported.Summary.Counts.LinesTotal);
        Assert.DoesNotContain(rows, row => row[2] == "delete" && row[7] != "0");
        AssertCountsMatch(exported);
    }

    private static void AssertCountsMatch(ReviewPackage package)
    {
        var rows = DataRows(package.LinesTsv);
        var counts = package.Summary.Counts;
        Assert.Equal(rows.Length, counts.LinesTotal);
        Assert.Equal(rows.Count(row => row[7] == "1"), counts.LinesReviewed);
        Assert.Equal(rows.Count(row => row[7] == "0" && row[2] != "delete"), counts.LinesUntouched);
        Assert.Equal(rows.Count(row => row[8] == "1"), counts.SpeakerChanges);
        Assert.Equal(rows.Count(row => row[9] == "1"), counts.SoloCleanTicks);
        Assert.Equal(rows.Count(row => row[11] is "real_overlap" or "speaker_change" or "no_second_voice"), counts.OverlapsMarked);
        Assert.Equal(rows.Count(row => row[2] == "split"), counts.Splits);
        Assert.Equal(rows.Count(row => row[2] == "merge"), counts.Merges);
        Assert.Equal(rows.Count(row => row[2] == "insert"), counts.Inserts);
        Assert.Equal(rows.Count(row => row[2] == "delete"), counts.Deletes);
        Assert.Equal(counts.LinesReviewed + counts.LinesUntouched + counts.Deletes, counts.LinesTotal);
    }

    private static ReviewPackage ExportLines(
        IReadOnlyList<AssCue> source,
        IReadOnlyList<PatchOp> ops,
        IReadOnlyList<EffectiveCue> cues,
        IReadOnlyDictionary<string, SpeakerDecision> decisions) =>
        ReviewLineExport.Build(new ReviewExportInput
        {
            Source = source,
            Ops = ops,
            Cues = cues,
            Decisions = decisions,
            ShowId = "sample-show",
            SourceAssPath = "sample.en.ass",
            SourceAssSha256 = "abc",
            AppVersion = "1.0.0.0",
            ExportTime = new DateTimeOffset(2026, 12, 4, 16, 56, 0, TimeSpan.FromHours(9)),
            ReviewNumber = 1,
            ZipName = "sample-show_review1_20261204.zip",
        });

    [Fact]
    public async Task ReviewWritesStayInOrderAndARewriteKeepsTheLatestBody()
    {
        var directory = Path.Combine(Path.GetTempPath(), "hkt-queue-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var queue = new ReviewWriteQueue();
        try
        {
            var history = Path.Combine(directory, "history.jsonl");
            var canonical = Path.Combine(directory, "current.jsonl");
            queue.HoldWrites();
            queue.AppendLine(history, "{\"n\":1}");
            queue.AppendLine(history, "{\"n\":2}");
            queue.Rewrite(canonical, ["{\"n\":1}"]);
            queue.Rewrite(canonical, ["{\"n\":2}"]);
            queue.AppendLine(history, "{\"n\":3}");
            var flushing = Task.Run(queue.Flush);
            Thread.Sleep(50);
            Assert.False(flushing.IsCompleted);
            Assert.False(File.Exists(history));
            queue.ReleaseWrites();
            await flushing;
            Assert.Equal("{\"n\":1}\n{\"n\":2}\n{\"n\":3}\n", File.ReadAllText(history));
            Assert.Equal("{\"n\":2}\n", File.ReadAllText(canonical));
            Assert.Equal(3, queue.AppendedLines);
            Assert.Equal(1, queue.RewrittenFiles);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public async Task ExportFlushesTheWriteQueueBeforeBuildingTheZip()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, _) = OpenView(deferWrites: true, writes: queue);
            view.Selected = view.Rows[0];
            queue.HoldWrites();
            view.ConfirmCommand.Execute(null);
            Assert.True(view.Rows[0].Reviewed);
            Assert.Contains("✓", view.Rows[0].ReviewMark);
            var exporting = Task.Run(() => view.SaveAndExportReview());
            Thread.Sleep(80);
            Assert.False(exporting.IsCompleted);
            queue.ReleaseWrites();
            await exporting;
            var zip = Assert.Single(Directory.GetFiles(Path.Combine(view.ShowDirectory!, "review"), "*.zip"));
            using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
            var entry = archive.GetEntry("speaker_decisions.jsonl");
            Assert.NotNull(entry);
            using var reader = new StreamReader(entry.Open());
            Assert.Contains("Kokoha Fujino", reader.ReadToEnd());
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public async Task OpeningAnotherShowFlushesThePreviousReview()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, _) = OpenView(deferWrites: true, writes: queue);
            var first = view.ShowDirectory!;
            view.Selected = view.Rows[0];
            queue.HoldWrites();
            view.ConfirmCommand.Execute(null);
            var second = CopySample();
            var opening = Task.Run(() => view.OpenPack(second));
            Thread.Sleep(80);
            Assert.False(opening.IsCompleted);
            queue.ReleaseWrites();
            await opening;
            Assert.Contains("Kokoha Fujino", File.ReadAllText(Path.Combine(first, ShowPaths.SpeakerHistory)));
            Assert.Equal(second, view.ShowDirectory);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void AFailedReviewWriteIsReportedOnTheStatusLine()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, _) = OpenView(deferWrites: true, writes: queue);
            var review = Path.Combine(view.ShowDirectory!, "review");
            if (Directory.Exists(review))
            {
                Directory.Delete(review, recursive: true);
            }

            File.WriteAllText(review, "blocked");
            view.Selected = view.Rows[0];
            view.ConfirmCommand.Execute(null);
            Assert.True(view.Rows[0].Reviewed);
            Assert.ThrowsAny<Exception>(() => view.FlushWrites());
            Assert.Contains("Review file was not written", view.Status);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void TornHistoryTailIsIgnoredOnTheNextOpen()
    {
        var directory = CopySample();
        var history = Path.Combine(directory, ShowPaths.SpeakerHistory);
        Directory.CreateDirectory(Path.GetDirectoryName(history)!);
        var valid = JsonSerializer.Serialize(new SpeakerDecision
        {
            Action = new ConfirmSpeaker(),
            CueStart = "0:00:01.00",
            Speaker = "Kokoha Fujino",
        }, ReviewJson.Options);
        File.WriteAllText(history, valid + "\n" + "{\"action\":\"confirm\",\"cue_start\":");
        var decision = Assert.Single(new SpeakerDecisionLog().Read(directory));
        Assert.Equal("Kokoha Fujino", decision.Speaker);
    }

    [Fact]
    public void SpeakerClickDoesNotRereadALargeHistory()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var directory = CopySample();
            var history = Path.Combine(directory, ShowPaths.SpeakerHistory);
            var patchHistory = Path.Combine(directory, ShowPaths.SubtitleHistory);
            Directory.CreateDirectory(Path.GetDirectoryName(history)!);
            var speaker = new System.Text.StringBuilder();
            var patch = new System.Text.StringBuilder();
            for (var i = 0; i < 4000; i++)
            {
                speaker.Append("{\"action\":\"confirm\",\"cue_start\":\"9:00:00.00\",\"speaker\":\"Kokoha Eguchi\"}\n");
                patch.Append("{\"op\":\"set_speaker\",\"start\":\"9:00:00.00\",\"name\":\"Kokoha Eguchi\"}\n");
            }

            File.WriteAllText(history, speaker.ToString());
            File.WriteAllText(patchHistory, patch.ToString());
            var (view, _) = OpenView(directory: directory, deferWrites: true, writes: queue);
            view.FlushWrites();
            var appends = queue.AppendedLines;
            var rewrites = queue.RewrittenFiles;
            var row = view.Rows[0];
            view.Selected = row;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 30; i++)
            {
                view.ConfirmCommand.Execute(null);
            }

            watch.Stop();
            Assert.True(row.Reviewed);
            Assert.Contains("✓", row.ReviewMark);
            Assert.Equal("Kokoha Fujino", row.Cue.Name);
            view.FlushWrites();
            Assert.Equal(60, queue.AppendedLines - appends);
            Assert.InRange(queue.RewrittenFiles - rewrites, 2, 4);
            Assert.True(watch.ElapsedMilliseconds < 1500, $"30 confirms took {watch.ElapsedMilliseconds} ms with a 4000-line history");
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void CollapsedLogMatchesAFullCollapse()
    {
        var ops = MixedOps();
        ops.Add(ReviewEditor.Undo(ops.Last(op => op.Op == PatchOpKind.Delete), PatchOpKind.UndoDelete).Op!);
        ops.Add(ReviewEditor.Undo(ops.Last(op => op.Op == PatchOpKind.Merge), PatchOpKind.UndoMerge).Op!);
        var log = new CollapsedLog();
        foreach (var op in ops)
        {
            log.Add(op);
        }

        Assert.Equal(
            PatchCollapse.Latest(ops).Select(Wire),
            log.Materialize().Select(Wire));
        Assert.Null(log.Last(PatchOpKind.Merge));
        Assert.Null(log.Last(PatchOpKind.Delete));
    }

    [Fact]
    public void CueEditMatchesAFullFold()
    {
        var ass = MixedAss();
        var ops = MixedOps();
        var folded = CueFold.Apply(ass, ops);
        var cues = CueFold.Apply(ass, Array.Empty<PatchOp>()).Cues.ToList();
        var spent = new HashSet<string>(StringComparer.Ordinal);
        var next = ass.Length;
        foreach (var op in ops)
        {
            var edit = CueEdit.Apply(cues, spent, op, ref next);
            Assert.False(edit.Refold);
        }

        Assert.Equal(folded.Cues.Select(Shown), cues.Select(Shown));
        Assert.Equal(folded.NextOrder, next);
        Assert.Equal(folded.SpentIdentities.OrderBy(item => item, StringComparer.Ordinal), spent.OrderBy(item => item, StringComparer.Ordinal));
    }

    [Fact]
    public void TextEditDoesNotRereadALargeHistory()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, _) = OpenLarge(queue);
            view.FlushWrites();
            var appends = queue.AppendedLines;
            var row = view.Rows[0];
            view.Selected = row;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
            {
                view.EditorText = "Line " + i;
                view.SetTextCommand.Execute(null);
            }

            var note = view.Rows.Single(item => item.Cue.Kind == CueKind.Note);
            view.Selected = note;
            view.EditorText = "Noted line";
            view.SetTextCommand.Execute(null);
            watch.Stop();
            Assert.Equal("Line 19", row.Text);
            Assert.Equal("Noted line", note.Text);
            Assert.True(watch.ElapsedMilliseconds < 400, $"text edits took {watch.ElapsedMilliseconds} ms with a 7200-line history");
            view.FlushWrites();
            Assert.Equal(21, queue.AppendedLines - appends);
            Assert.Contains("\"op\":\"set_text\"", File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitleHistory)));
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void LineNoteDoesNotRereadALargeHistory()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, _) = OpenLarge(queue);
            view.FlushWrites();
            var appends = queue.AppendedLines;
            var row = view.Rows[0];
            view.Selected = row;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 10; i++)
            {
                view.LineNoteText = "note " + i;
                view.AddLineNoteCommand.Execute(null);
            }

            for (var i = 0; i < 10; i++)
            {
                view.LineNotes[0].EditCommand.Execute(null);
                view.LineNoteText = "edited " + i;
                view.AddLineNoteCommand.Execute(null);
            }

            var note = view.Rows.Single(item => item.Cue.Kind == CueKind.Note);
            view.Selected = note;
            view.LineNoteText = "aside";
            view.AddLineNoteCommand.Execute(null);
            watch.Stop();
            Assert.Equal("edited 0", row.Cue.LineNotes[0]);
            Assert.Equal("edited 9", row.Cue.LineNotes[^1]);
            Assert.Equal(10, row.Cue.LineNotes.Count);
            Assert.DoesNotContain("note 0", row.Cue.LineNotes);
            Assert.Equal("aside", note.Cue.Notes);
            Assert.True(watch.ElapsedMilliseconds < 400, $"line notes took {watch.ElapsedMilliseconds} ms with a 7200-line history");
            view.FlushWrites();
            Assert.Equal(31, queue.AppendedLines - appends);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void RetimeDoesNotRereadALargeHistory()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, clock) = OpenLarge(queue);
            view.FlushWrites();
            var appends = queue.AppendedLines;
            var row = view.Rows[0];
            view.Selected = row;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
            {
                view.NudgeForwardFineCommand.Execute(null);
            }

            watch.Stop();
            Assert.Equal("0:00:01.20", row.Start);
            Assert.True(watch.ElapsedMilliseconds < 400, $"retimes took {watch.ElapsedMilliseconds} ms with a 7200-line history");

            clock.PositionSeconds = 2;
            view.PreviewNudge(moveStart: true, moveEnd: true, 0.05);
            view.CommitRetimeGesture();
            Assert.Equal("0:00:01.25", row.Start);
            view.FlushWrites();
            Assert.Equal(21, queue.AppendedLines - appends);
            var canonical = new SubtitlePatchLog().Read(view.ShowDirectory!);
            var retime = Assert.Single(canonical, op => op.Op == PatchOpKind.Retime);
            Assert.Equal("0:00:01.25", retime.NewStart);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void TimestampResetDoesNotRereadALargeHistory()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, _) = OpenLarge(queue);
            view.FlushWrites();
            var appends = queue.AppendedLines;
            var row = view.Rows[0];
            view.Selected = row;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
            {
                view.NudgeForwardFineCommand.Execute(null);
                view.ResetTimestamp(row, start: true);
            }

            watch.Stop();
            Assert.Equal("0:00:01.00", row.Start);
            Assert.Equal("0:00:03.40", row.End);
            Assert.True(row.Cue.WasRetimed);
            Assert.True(watch.ElapsedMilliseconds < 400, $"timestamp resets took {watch.ElapsedMilliseconds} ms with a 7200-line history");
            view.FlushWrites();
            Assert.Equal(40, queue.AppendedLines - appends);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void StructuralEditsDoNotRereadALargeHistory()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, clock) = OpenLarge(queue);
            view.FlushWrites();
            var appends = queue.AppendedLines;
            view.Selected = view.Rows[0];
            view.SyncPlayhead();
            clock.PositionSeconds = 2;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            view.SplitCommand.Execute(null);
            Assert.Equal(6, view.Rows.Count);
            Assert.True(view.Rows[0].Reviewed);
            Assert.True(view.Rows[1].Reviewed);
            view.MergeCommand.Execute(null);
            Assert.Equal(5, view.Rows.Count);
            view.SyncPlayhead();
            clock.PositionSeconds = 6.5;
            view.SelectedSpeaker = "Kokoha Eguchi";
            view.EditorText = "Inserted line";
            view.InsertCommand.Execute(null);
            var inserted = Assert.Single(view.Rows, row => row.Text == "Inserted line");
            view.Selected = inserted;
            view.DeleteCommand.Execute(null);
            watch.Stop();
            Assert.Equal(5, view.Rows.Count);
            Assert.DoesNotContain(view.Rows, row => row.Text == "Inserted line");
            Assert.True(watch.ElapsedMilliseconds < 400, $"structural edits took {watch.ElapsedMilliseconds} ms with a 7200-line history");
            view.FlushWrites();
            Assert.InRange(queue.AppendedLines - appends, 4, 8);
            var history = File.ReadAllText(Path.Combine(view.ShowDirectory!, ShowPaths.SubtitleHistory));
            Assert.Contains("\"op\":\"split\"", history);
            Assert.Contains("\"op\":\"merge\"", history);
            Assert.Contains("\"op\":\"insert\"", history);
            Assert.Contains("\"op\":\"delete\"", history);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void OverlapMarksCoalesceToOneRewrite()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var directory = CopySample();
            File.WriteAllText(
                Path.Combine(directory, OverlapReviewStore.FileName),
                """
                cue_start	cue_end	segment	text	ja_text	main_speaker	main_confidence	second_voice	change_from	change_to	change_time	conf	margin	sl	sr	n_cands	source_mode	cat
                0:00:01.00	0:00:03.20	intro	Hello	こんにちは	Kokoha Eguchi	medium	Yuka Akiyoshi	Kokoha Eguchi	Yuka Akiyoshi	0:00:02.50	0.5	0.1	0.5	0.4	1	bankonly	clean

                """);
            var view = OpenView(directory: directory, deferWrites: true, writes: queue).View;
            var item = Assert.Single(view.OverlapItems);
            queue.HoldWrites();
            var before = queue.RewrittenFiles;
            for (var i = 0; i < 10; i++)
            {
                item.Verdict = i % 2 == 0 ? "real_overlap" : "speaker_change";
            }

            Assert.Equal(before, queue.RewrittenFiles);
            queue.ReleaseWrites();
            view.FlushWrites();
            Assert.Equal(1, queue.RewrittenFiles - before);
            var stored = File.ReadAllText(Path.Combine(directory, OverlapReviewStore.StatePath));
            Assert.Contains("speaker_change", stored);
            Assert.DoesNotContain("real_overlap", stored);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void DeleteNeverSelectsTheLastRowOnTheWay()
    {
        var (view, _) = OpenView(deferWrites: true);
        var deleted = view.Rows[1];
        var next = view.Rows[2];
        var last = view.Rows[^1];
        view.Selected = deleted;
        var selected = new List<string?>();
        var scrolled = new List<string?>();
        var actions = new List<NotifyCollectionChangedAction>();
        var gridSelection = view.Selected;
        var removes = new List<(int Index, string Identity)>();

        void NoteSelection() => selected.Add(gridSelection?.Cue.Identity);

        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Selected))
            {
                gridSelection = view.Selected;
                NoteSelection();
            }
        };
        view.VisibleRows.CollectionChanged += (_, e) =>
        {
            actions.Add(e.Action);
            if (e.Action != NotifyCollectionChangedAction.Remove || e.OldItems is not [CueRow removed])
            {
                return;
            }

            removes.Add((e.OldStartingIndex, removed.Cue.Identity));
            // A DataGrid that loses its selected item selects the last row and scrolls there.
            if (ReferenceEquals(removed, gridSelection))
            {
                gridSelection = view.VisibleRows.Count == 0 ? null : view.VisibleRows[^1];
                NoteSelection();
                scrolled.Add(gridSelection?.Cue.Identity);
            }
        };
        view.RowFollowed += (_, follow) =>
        {
            if (follow.Scroll)
            {
                scrolled.Add(follow.Row.Cue.Identity);
            }
        };

        NoteSelection();
        view.DeleteCommand.Execute(null);

        Assert.Same(next, view.Selected);
        Assert.Equal([NotifyCollectionChangedAction.Remove], actions);
        Assert.Equal([(1, deleted.Cue.Identity)], removes);
        Assert.DoesNotContain(last.Cue.Identity, selected);
        Assert.DoesNotContain(last.Cue.Identity, scrolled);
        Assert.Equal([deleted.Cue.Identity, next.Cue.Identity], selected);
    }

    [Fact]
    public void InsertedSpeakerIsSavedAndSurvivesReloadRetimeAndExport()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, clock) = OpenView(deferWrites: true, writes: queue);
            var directory = view.ShowDirectory!;
            var assPath = Directory.GetFiles(directory, "*.ass").Single();
            var assBefore = File.ReadAllBytes(assPath);
            view.SyncPlayhead();
            clock.PositionSeconds = 6.5;
            view.SelectedSpeaker = "Kokoha Eguchi";
            view.EditorText = "A new line";
            view.SoloClean = true;
            view.InsertCommand.Execute(null);

            var inserted = view.Rows.Single(row => row.Text == "A new line");
            Assert.Equal("Kokoha Eguchi", inserted.NameText);
            Assert.StartsWith("✓", inserted.ReviewMark);
            Assert.Equal("insert:0:00:06.50", inserted.Cue.CueId);
            Assert.Equal("0:00:06.50", inserted.Cue.Identity);

            view.SpeakerNoteText = "heard clearly";
            view.SaveSpeakerNoteCommand.Execute(null);
            Assert.DoesNotContain("before a speaker note", view.Status);
            Assert.Contains("heard clearly", view.Detail);

            view.FlushWrites();
            var patch = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch));
            Assert.Contains("\"op\":\"insert\"", patch);
            Assert.Contains("\"name\":\"Kokoha Eguchi\"", patch);
            Assert.Contains("\"cue_id\":\"insert:0:00:06.50\"", patch);
            var speakers = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
            Assert.Contains("\"action\":\"fix\"", speakers);
            Assert.Contains("\"cue_id\":\"insert:0:00:06.50\"", speakers);
            Assert.Contains("\"cue_start\":\"0:00:06.50\"", speakers);
            Assert.Contains("\"solo_clean\":true", speakers);
            Assert.Contains("\"note\":\"heard clearly\"", speakers);
            Assert.Equal(assBefore, File.ReadAllBytes(assPath));

            var reloaded = OpenView(directory: directory).View;
            var again = reloaded.Rows.Single(row => row.Text == "A new line");
            reloaded.Selected = again;
            Assert.True(reloaded.SoloClean);
            Assert.Contains("heard clearly", reloaded.Detail);
            Assert.StartsWith("✓", again.ReviewMark);

            reloaded.PreviewNudgeEdge(startEdge: true, -1.0);
            reloaded.CommitRetimeGesture();
            Assert.Equal("0:00:05.50", again.Start);
            Assert.Equal("0:00:06.50", again.Cue.Identity);
            Assert.Equal("insert:0:00:06.50", again.Cue.CueId);
            reloaded.ToggleSoloClean();
            Assert.False(reloaded.SoloClean);
            Assert.DoesNotContain("next speaker action", reloaded.Status);

            var afterRetime = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
            Assert.Contains("\"cue_id\":\"insert:0:00:06.50\"", afterRetime);
            Assert.Contains("\"cue_start\":\"0:00:06.50\"", afterRetime);
            Assert.Contains("\"solo_clean\":false", afterRetime);
            Assert.DoesNotContain("\"cue_start\":\"0:00:05.50\"", afterRetime);

            reloaded.ToggleSoloClean();
            reloaded.SaveAndExportReview();
            var rows = DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines)));
            var line = Assert.Single(rows, row => row[2] == "insert");
            Assert.Equal("", line[1]);
            Assert.Equal("", line[5]);
            Assert.Equal("Kokoha Eguchi", line[6]);
            Assert.Equal("1", line[7]);
            Assert.Equal("0", line[8]);
            Assert.Equal("1", line[9]);
            Assert.Contains("heard clearly", line[15]);
            using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewSummary)));
            var counts = summary.RootElement.GetProperty("counts");
            Assert.Equal(1, counts.GetProperty("inserts").GetInt32());
            Assert.Equal(1, counts.GetProperty("solo_clean_ticks").GetInt32());
            Assert.Equal(1, rows.Count(row => row[7] == "1"));
            Assert.Equal(rows.Count(row => row[7] == "1"), summary.RootElement.GetProperty("speech_lines_reviewed").GetInt32());
            var zip = Directory.GetFiles(Path.Combine(directory, "review"), "*.zip").Single();
            var names = ZipNames(zip);
            Assert.Contains("speaker_decisions.jsonl", names);
            Assert.Contains("review_decisions.jsonl", names);
            Assert.Equal(assBefore, File.ReadAllBytes(assPath));
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void SplitHalfSoloAndNoteUseThePartCueId()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, clock) = OpenView(deferWrites: true, writes: queue);
            var directory = view.ShowDirectory!;
            view.Selected = view.Rows[0];
            view.SyncPlayhead();
            clock.PositionSeconds = 2;
            view.Part2Speaker = "Yuka Eura";
            view.SplitCommand.Execute(null);

            var second = view.Rows.Single(row => row.Cue.CueId == "0.1");
            view.Selected = second;
            Assert.StartsWith("✓", second.ReviewMark);
            Assert.Equal("Yuka Eura", second.NameText);
            view.ToggleSoloClean();
            Assert.True(view.SoloClean);
            Assert.DoesNotContain("next speaker action", view.Status);
            view.SpeakerNoteText = "second voice";
            view.SaveSpeakerNoteCommand.Execute(null);
            Assert.DoesNotContain("before a speaker note", view.Status);
            view.FlushWrites();

            var speakers = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
            Assert.Equal(1, speakers.Split("\"action\":\"split\"").Length - 1);
            Assert.Contains("\"cue_id\":\"0.1\"", speakers);
            Assert.Contains("\"solo_clean\":true", speakers);
            Assert.Contains("\"note\":\"second voice\"", speakers);

            var reloaded = OpenView(directory: directory).View;
            var half = reloaded.Rows.Single(row => row.Cue.CueId == "0.1");
            reloaded.Selected = half;
            Assert.True(reloaded.SoloClean);
            Assert.Contains("second voice", reloaded.Detail);
            var first = reloaded.Rows.Single(row => row.Cue.CueId == "0" && row.Cue.SubOrder == 0);
            reloaded.Selected = first;
            Assert.False(reloaded.SoloClean);

            reloaded.SaveAndExportReview();
            var rows = DataRows(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewLines)));
            var halves = rows.Where(row => row[2] == "split").ToArray();
            Assert.Equal(2, halves.Length);
            Assert.Equal("0", halves[0][9]);
            Assert.Equal("1", halves[1][9]);
            using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, ShowPaths.ReviewSummary)));
            Assert.Equal(1, summary.RootElement.GetProperty("counts").GetProperty("solo_clean_ticks").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("counts").GetProperty("splits").GetInt32());
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    [Fact]
    public void EditsKeepTheCaretOnTheLineThatBelongsThere()
    {
        var queue = new ReviewWriteQueue();
        try
        {
            var (view, clock) = OpenView(deferWrites: true, writes: queue);
            var followed = new List<RowFollow>();
            view.RowFollowed += (_, follow) => followed.Add(follow);

            var third = view.Rows[2];
            view.Selected = view.Rows[1];
            view.DeleteCommand.Execute(null);
            Assert.Same(third, view.Selected);
            Assert.Equal("0:00:05.00", view.Selected!.Cue.Identity);
            Assert.True(followed[^1].Focus);
            Assert.Same(third, followed[^1].Row);

            var last = view.Rows[^1];
            var beforeLast = view.Rows[^2];
            view.Selected = last;
            view.DeleteCommand.Execute(null);
            Assert.Same(beforeLast, view.Selected);
            Assert.DoesNotContain(view.Rows, row => ReferenceEquals(row, last));

            view.FlushWrites();
            Assert.Same(beforeLast, view.Selected);

            view.UndoDelete();
            Assert.Equal("0:00:10.00", view.Selected!.Cue.Identity);
            Assert.True(followed[^1].Focus);

            view.Selected = view.Rows[0];
            view.SyncPlayhead();
            clock.PositionSeconds = 2;
            var first = view.Rows[0];
            view.SplitCommand.Execute(null);
            Assert.Same(first, view.Selected);
            Assert.Equal(0, view.Selected!.Cue.SubOrder);

            view.MergeCommand.Execute(null);
            Assert.Equal("0:00:01.00", view.Selected!.Cue.Identity);
            view.UndoMerge();
            Assert.Equal("0:00:02.00", view.Selected!.Cue.Identity);

            view.SyncPlayhead();
            clock.PositionSeconds = 6.5;
            view.SelectedSpeaker = "Kokoha Eguchi";
            view.EditorText = "Inserted line";
            view.InsertCommand.Execute(null);
            Assert.Equal("Inserted line", view.Selected!.Text);

            var moving = view.Rows.Single(row => row.Cue.Identity == "0:00:08.00");
            view.Selected = moving;
            view.PreviewNudgeEdge(startEdge: true, -3.10);
            view.CommitRetimeGesture();
            Assert.Same(moving, view.Selected);
            Assert.Equal("0:00:04.90", moving.Start);
            Assert.Same(moving, followed[^1].Row);
            view.FlushWrites();
            Assert.Same(moving, view.Selected);
        }
        finally
        {
            queue.ReleaseWrites();
            queue.Dispose();
        }
    }

    private static (MainWindowViewModel View, FakeClock Clock) OpenLarge(ReviewWriteQueue queue)
    {
        var directory = CopySample();
        var history = Path.Combine(directory, ShowPaths.SubtitleHistory);
        Directory.CreateDirectory(Path.GetDirectoryName(history)!);
        var patch = new System.Text.StringBuilder();
        for (var i = 0; i < 7200; i++)
        {
            patch.Append("{\"op\":\"note\",\"start\":\"9:00:00.00\",\"comment\":\"n").Append(i).Append("\"}\n");
        }

        File.WriteAllText(history, patch.ToString());
        return OpenView(directory: directory, deferWrites: true, writes: queue);
    }

    private static AssCue[] MixedAss() =>
    [
        Sample("0:00:01.00", "0:00:03.20", "A", "Hello"),
        Sample("0:00:04.00", "0:00:06.00", "B", "Next"),
        Sample("0:00:08.00", "0:00:09.00", "Note", "Top", "Note"),
    ];

    private static List<PatchOp> MixedOps()
    {
        var ass = MixedAss();
        var ops = new List<PatchOp>();
        EffectiveCue At(string identity) => CueFold.Apply(ass, ops).Cues.Single(cue => cue.Identity == identity);
        void Push(EditResult result)
        {
            Assert.True(result.Ok, result.Error);
            ops.Add(result.Op!);
        }

        Push(ReviewEditor.SetText(At("0:00:01.00"), "One"));
        Push(ReviewEditor.SetText(At("0:00:01.00"), "Two"));
        Push(ReviewEditor.AddNote(At("0:00:01.00"), "keep"));
        Push(ReviewEditor.AddNote(At("0:00:01.00"), "drop"));
        Push(ReviewEditor.DeleteNote(At("0:00:01.00"), "drop", 1));
        Push(ReviewEditor.NudgeEdge(At("0:00:01.00"), start: true, 0.20));
        Push(ReviewEditor.ResetEdge(At("0:00:01.00"), start: true));
        Push(ReviewEditor.SetText(At("0:00:08.00"), "Noted"));
        Push(ReviewEditor.AddNote(At("0:00:08.00"), "on the note line"));
        Push(ReviewEditor.Split(At("0:00:01.00"), 1.6, null, "second half"));
        var folded = CueFold.Apply(ass, ops).Cues;
        Push(ReviewEditor.Merge(folded.Single(cue => cue.Identity == "0:00:04.00"), folded.Single(cue => cue.Identity == "0:00:08.00")));
        var inserted = ReviewEditor.Insert(CueFold.Apply(ass, ops).Cues, CueFold.Apply(ass, ops).SpentIdentities, 7.0, "Inserted", "A", note: false);
        Push(inserted);
        Push(ReviewEditor.Delete(CueFold.Apply(ass, ops).Cues.Single(cue => cue.Text == "Inserted")));
        return ops;
    }

    [Fact]
    public void MpvArgumentsUseInvariantTimesAndTheRequiredFlags()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var path = "/tmp/show files/LOD 映像.mp4";
            var args = MpvSlice.Arguments(path, 123.45, 130.5);

            Assert.Equal(
                [
                    "--no-config",
                    "--volume=130",
                    "--speed=0.5",
                    "--start=123.45",
                    "--ab-loop-a=123.45",
                    "--ab-loop-b=130.5",
                    "--loop-file=inf",
                    path,
                ],
                args);
            Assert.DoesNotContain(args, arg => arg.StartsWith("--end", StringComparison.Ordinal));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void MpvRejectsAnInvalidRangeAndAMissingMediaPath()
    {
        var media = Path.Combine(Path.GetTempPath(), "hkt-mpv-" + Guid.NewGuid().ToString("N") + ".mp4");
        File.WriteAllBytes(media, [0]);
        try
        {
            Assert.Equal(
                "This line ends at or before it starts, so mpv was not opened.",
                MpvSlice.Problem(media, 4, 4));
            Assert.Equal(
                "This line ends at or before it starts, so mpv was not opened.",
                MpvSlice.Problem(media, 5, 4));
        }
        finally
        {
            File.Delete(media);
        }
        Assert.Equal("Open a video before looping a line in mpv.", MpvSlice.Problem(null, 1, 2));
        Assert.Equal(
            "The video file is missing. Open it again before looping a line in mpv.",
            MpvSlice.Problem(Path.Combine(Path.GetTempPath(), "hkt-missing-" + Guid.NewGuid().ToString("N") + ".mp4"), 1, 2));
    }

    [Fact]
    public void MpvLoopUsesTheRetimedDisplayedTimes()
    {
        var mpv = new RecordingMpv();
        var (view, _) = OpenView(mpv: mpv);
        view.Selected = view.Rows[3];
        var originalStart = view.Rows[3].Cue.DisplayStartSeconds;
        var originalEnd = view.Rows[3].Cue.DisplayEndSeconds;
        view.NudgeStartBackCoarseCommand.Execute(null);
        view.NudgeEndForwardFineCommand.Execute(null);

        var row = view.Rows.Single(item => item.Cue.Identity == "0:00:08.00");
        Assert.NotEqual(originalStart, row.Cue.DisplayStartSeconds);
        Assert.NotEqual(originalEnd, row.Cue.DisplayEndSeconds);

        view.Selected = view.Rows[0];
        view.LoopInMpv(row);

        var launched = Assert.Single(mpv.Launches);
        Assert.Equal(MpvSlice.Arguments(Path.Combine(view.ShowDirectory!, "lod.mp4"), row.Cue.DisplayStartSeconds, row.Cue.DisplayEndSeconds), launched);
        Assert.Contains("--start=" + MpvSlice.FormatSeconds(row.Cue.DisplayStartSeconds), launched);
        Assert.Contains("--ab-loop-b=" + MpvSlice.FormatSeconds(row.Cue.DisplayEndSeconds), launched);
        Assert.DoesNotContain("--start=" + MpvSlice.FormatSeconds(originalStart), launched);
    }

    [Fact]
    public void MpvLoopUsesTheClickedRowAndADeletedLine()
    {
        var mpv = new RecordingMpv();
        var (view, _) = OpenView(mpv: mpv);
        var other = view.Rows[1];
        view.Selected = view.Rows[0];
        view.LoopInMpv(other);
        Assert.Equal(
            MpvSlice.Arguments(Path.Combine(view.ShowDirectory!, "lod.mp4"), other.Cue.DisplayStartSeconds, other.Cue.DisplayEndSeconds),
            Assert.Single(mpv.Launches));

        var identity = view.Rows[0].Cue.Identity;
        view.Selected = view.Rows[0];
        view.DeleteCommand.Execute(null);
        view.SetQueue(CueQueueMode.Deleted);
        var deleted = Assert.Single(view.VisibleRows, row => row.Cue.Identity == identity);
        mpv.Launches.Clear();
        view.LoopInMpv(deleted);
        Assert.Equal(
            MpvSlice.Arguments(Path.Combine(view.ShowDirectory!, "lod.mp4"), deleted.Cue.DisplayStartSeconds, deleted.Cue.DisplayEndSeconds),
            Assert.Single(mpv.Launches));
    }

    [Fact]
    public void MpvLaunchPausesPlaybackAndLeavesAPausedPlayerPaused()
    {
        var mpv = new RecordingMpv();
        var clock = new FakeClock { IsPlaying = true, PositionSeconds = 1.5, DurationSeconds = 12 };
        var (view, _) = OpenView(clock, mpv: mpv);
        Assert.True(clock.IsPlaying);

        view.LoopInMpv(view.Rows[0]);
        Assert.Single(mpv.Launches);
        Assert.False(clock.IsPlaying);
        Assert.Equal("Play", view.PlayLabel);

        view.LoopInMpv(view.Rows[1]);
        Assert.Equal(2, mpv.Launches.Count);
        Assert.False(clock.IsPlaying);
        Assert.Equal("Play", view.PlayLabel);

        clock.IsPlaying = true;
        mpv.Failure = new InvalidOperationException("mpv was not found");
        view.LoopInMpv(view.Rows[0]);
        Assert.True(clock.IsPlaying);
        Assert.Equal("Could not start mpv. mpv was not found", view.Status);

        mpv.Failure = null;
        var collapsed = new CueRow(view.Rows[0].Cue with { DisplayStart = "0:00:02.00", DisplayEnd = "0:00:02.00" }, null);
        view.LoopInMpv(collapsed);
        Assert.True(clock.IsPlaying);
        Assert.Equal("This line ends at or before it starts, so mpv was not opened.", view.Status);
    }

    [Fact]
    public void MpvLoopReportsMissingMediaInvalidRangeAndLaunchFailure()
    {
        var mpv = new RecordingMpv();
        var directory = CopySample();
        var bare = new MainWindowViewModel(
            new FakeClock { PositionSeconds = 1.5, DurationSeconds = 12 },
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(directory, "session.json")),
            mpv: mpv);
        bare.OpenPack(directory);
        bare.LoopInMpv(bare.Rows[0]);
        Assert.Equal("Open a video before looping a line in mpv.", bare.Status);
        Assert.Empty(mpv.Launches);

        var (view, _) = OpenView(mpv: mpv);
        var video = Path.Combine(view.ShowDirectory!, "lod.mp4");
        File.Delete(video);
        view.LoopInMpv(view.Rows[0]);
        Assert.Equal("The video file is missing. Open it again before looping a line in mpv.", view.Status);
        Assert.Empty(mpv.Launches);

        File.WriteAllBytes(video, [0]);
        var collapsed = new CueRow(view.Rows[0].Cue with { DisplayStart = "0:00:02.00", DisplayEnd = "0:00:02.00" }, null);
        view.LoopInMpv(collapsed);
        Assert.Equal("This line ends at or before it starts, so mpv was not opened.", view.Status);
        Assert.Empty(mpv.Launches);

        mpv.Failure = new InvalidOperationException("mpv was not found");
        view.LoopInMpv(view.Rows[0]);
        Assert.Equal("Could not start mpv. mpv was not found", view.Status);
        Assert.Empty(mpv.Launches);
    }

    private sealed class RecordingMpv : IMpvLauncher
    {
        public List<IReadOnlyList<string>> Launches { get; } = [];

        public Exception? Failure { get; set; }

        public void Start(IReadOnlyList<string> arguments)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Launches.Add(arguments.ToArray());
        }
    }

    private static string Wire(PatchOp op) =>
        System.Text.RegularExpressions.Regex.Replace(
            JsonSerializer.Serialize(op, ReviewJson.Options),
            "\"at\":\"[^\"]*\"",
            "\"at\":\"\"");

    private static string Shown(EffectiveCue cue) =>
        string.Join(
            "|",
            cue.Identity,
            cue.CueId,
            cue.Order,
            cue.SubOrder,
            cue.DisplayStart,
            cue.DisplayEnd,
            cue.SourceEnd,
            cue.Style,
            cue.Name,
            cue.Guest,
            cue.Text,
            cue.Kind,
            cue.WasRetimed,
            cue.Notes,
            string.Join("\u001f", cue.LineNotes));

    private static HashSet<string> ZipNames(string path)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        return zip.Entries.Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
    }


    private static string[][] DataRows(string tsv)
    {
        var lines = tsv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(ReviewLineExport.Header, lines[0]);
        return lines.Skip(1).Select(line => line.Split('\t')).ToArray();
    }

    private static string OverlapSampleTsv()
    {
        var upload = Path.Combine(
            "/home/ubuntu/.cursor/projects/agent-repos-hkt-ass-review-ui/uploads",
            "possible_overlaps_f26c.tsv");
        if (File.Exists(upload))
        {
            return File.ReadAllText(upload);
        }

        return """
            cue_start	cue_end	segment	text	ja_text	main_speaker	main_confidence	second_voice	change_from	change_to	change_time	conf	margin	sl	sr	n_cands	source_mode	cat
            0:34:19.04	0:34:21.16	intro	and you all think those slip-ups are cute,	抜けてるところをね、可愛いと思ってくれる	unsure	unsure	Ishibashi Ibuki->Toyonaga Aki	Ishibashi Ibuki	Toyonaga Aki	0:34:19.92	0.518	0.160	0.537	0.518	1	bankonly	clean
            0:34:19.04	0:34:21.16	intro	and you all think those slip-ups are cute,	抜けてるところをね、可愛いと思ってくれる	unsure	unsure	Ishibashi Ibuki->Toyonaga Aki	Ishibashi Ibuki	Toyonaga Aki	0:34:19.92	0.513	0.155	0.517	0.513	1	sameshow	clean
            2:14:34.42	2:14:38.96	grad_ep	that B-san thing she always does, and	Bさんのあれがいつもやってるんですけど	Yanase Reia	medium	Toyonaga Aki	Yanase Reia	Toyonaga Aki	2:14:35.74	0.420	0.142	0.655	0.420	2	bankonly	other
            2:14:34.42	2:14:38.96	grad_ep	that B-san thing she always does, and	Bさんのあれがいつもやってるんですけど	Yanase Reia	medium	Toyonaga Aki	Toyonaga Aki	Yanase Reia	2:14:37.11	0.448	0.172	0.448	0.607	1	sameshow	other

            """;
    }

    private static IReadOnlyList<OverlapRaw> OverlapReviewStoreRows()
    {
        var directory = Path.Combine(Path.GetTempPath(), "hkt-overlaps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, OverlapReviewStore.FileName), OverlapSampleTsv());
        var loaded = new OverlapReviewStore().Load(directory);
        Assert.Null(loaded.Error);
        return loaded.Items.SelectMany(item => item.Changes.Select(change => new OverlapRaw(
            item.CueStart,
            item.CueEnd,
            item.Segment,
            item.Text,
            item.JaText,
            item.MainSpeaker,
            item.MainConfidence,
            change.SecondVoice,
            change.From,
            change.To,
            change.ChangeTime,
            change.SourceMode))).ToArray();
    }

    private static string NormalizeExport(string directory)
    {
        var speaker = File.ReadAllText(Path.Combine(directory, ShowPaths.SpeakerDecisions));
        var subtitle = File.ReadAllText(Path.Combine(directory, ShowPaths.SubtitlePatch));
        return StripAt(speaker) + "\n---\n" + StripAt(subtitle);
    }

    private static string StripAt(string json) =>
        System.Text.RegularExpressions.Regex.Replace(json, "\"at\":\"[^\"]*\"", "\"at\":\"\"");

    private static (MainWindowViewModel View, FakeClock Clock) OpenView(
        FakeClock? clock = null,
        TimeProvider? time = null,
        string? directory = null,
        bool deferWrites = false,
        ReviewWriteQueue? writes = null,
        IMpvLauncher? mpv = null)
    {
        directory ??= CopySample();
        var media = clock ?? new FakeClock { PositionSeconds = 1.5, DurationSeconds = 12 };
        var view = new MainWindowViewModel(
            media,
            new ShowManifestReader(),
            new AssDialogueReader(),
            new SubtitlePatchLog(),
            new SpeakerHintSource(),
            new SpeakerDecisionLog(),
            new SessionStore(Path.Combine(directory, "session.json")),
            time,
            deferWrites,
            writes,
            mpv);
        view.OpenPack(directory);
        var video = Path.Combine(directory, "lod.mp4");
        File.WriteAllBytes(video, [0]);
        view.OpenVideo(video);
        return (view, media);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now.UtcTicks;
    }

    private static EffectiveCue Only(string start, string end, string name, string text) =>
        CueFold.Apply([Sample(start, end, name, text)], []).Cues[0];

    private static AssCue Sample(EffectiveCue cue) =>
        Sample(cue.Identity, cue.DisplayEnd, cue.Name, cue.Text, cue.Style);

    private static AssCue Sample(string start, string end, string name, string text, string style = "Default") =>
        new(0, start, end, style, name, 0, 0, 0, "", text, style == "Note" ? CueKind.Note : CueKind.Speech);

    private static string CopySample()
    {
        var source = Path.Combine(RepoRoot(), "samples", "one-show");
        var destination = Path.Combine(Path.GetTempPath(), "hkt-review-tests", Guid.NewGuid().ToString("N"));
        CopyTree(source, destination);
        return destination;
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(directory.Replace(source, destination));
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, file.Replace(source, destination));
        }
    }

    private sealed class FakeClock : IMediaClock
    {
        public bool IsAvailable => true;

        public string? Error => null;

        public bool IsPlaying { get; set; }

        public bool ReportTarget { get; set; } = true;

        public int SeekCount { get; private set; }

        public List<double> Seeks { get; } = [];

        public Action<double>? DuringSeek { get; set; }

        public double PositionSeconds { get; set; }

        public double DurationSeconds { get; set; }

        public void Open(string path)
        {
        }

        public double? PausedSeekTarget { get; private set; }

        public int RestartCount { get; private set; }

        public bool Ended => _end.Ended;

        private long? _lastAppliedMs;

        private readonly EndRestart _end = new();

        public void ForgetAppliedSeek() => _lastAppliedMs = null;

        public void ReachEnd()
        {
            IsPlaying = false;
            PausedSeekTarget = null;
            _lastAppliedMs = null;
            _end.MarkEnded();
        }

        public void Play()
        {
            if (_end.Play(PausedSeekTarget))
            {
                RestartCount++;
            }

            if (_end.Restarting)
            {
                FinishRestart();
                return;
            }

            if (PausedSeekTarget is double target)
            {
                var targetMs = ResumeSeek.Milliseconds(target);
                var reported = ResumeSeek.Milliseconds(PositionSeconds);
                var skip = _end.SkipSeek(_lastAppliedMs, reported, targetMs);
                PausedSeekTarget = null;
                IsPlaying = true;
                if (!skip)
                {
                    Seek(target);
                }

                return;
            }

            IsPlaying = true;
        }

        public void Pause()
        {
            _end.HoldPaused();
            IsPlaying = false;
        }

        public void Seek(double seconds)
        {
            if (_end.Seek(seconds, IsPlaying))
            {
                RestartCount++;
            }

            if (_end.Restarting)
            {
                FinishRestart();
                return;
            }

            RecordSeek(seconds);
        }

        private void FinishRestart()
        {
            var ready = _end.Poll(seekable: true);
            if (!ready.Completed)
            {
                return;
            }

            if (ready.SeekSeconds is double seconds)
            {
                IsPlaying = ready.Resume;
                RecordSeek(seconds);
                if (!ready.Resume)
                {
                    IsPlaying = false;
                }

                return;
            }

            IsPlaying = ready.Resume;
        }

        private void RecordSeek(double seconds)
        {
            SeekCount++;
            Seeks.Add(seconds);
            _lastAppliedMs = ResumeSeek.Milliseconds(seconds);
            PausedSeekTarget = IsPlaying ? null : seconds;
            if (ReportTarget)
            {
                PositionSeconds = seconds;
            }

            DuringSeek?.Invoke(seconds);
        }

        public void SetRate(double rate)
        {
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HktReview.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not find the repo root.");
    }
}
