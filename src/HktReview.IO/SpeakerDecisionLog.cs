using System.Text;
using System.Text.Json;
using HktReview.Domain;

namespace HktReview.IO;

public sealed class SpeakerDecisionLog : ISpeakerDecisionLog
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public IReadOnlyList<SpeakerDecision> Read(string showDirectory)
    {
        var canonical = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerDecisions));
        var history = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerHistory));
        MigrateLegacy(canonical, history);
        if (File.Exists(history) && new FileInfo(history).Length > 0)
        {
            return Collapse(ReadHistory(history), cueOrder: null);
        }

        return ReadFile(canonical).Decisions;
    }

    /// <summary>
    /// Canonical <c>speaker_decisions.jsonl</c> lines: a header, then the latest decision per cue.
    /// </summary>
    public IReadOnlyList<string> CanonicalLines(IReadOnlyList<SpeakerDecision> latestInWriteOrder, ExportContext context)
    {
        var collapsed = Collapse(latestInWriteOrder.Select(Normalize).ToList(), context.CueOrder);
        var lines = new List<string> { JsonSerializer.Serialize(context.Header(), ReviewJson.Options) };
        lines.AddRange(collapsed.Select(item => JsonSerializer.Serialize(item, ReviewJson.Options)));
        return lines;
    }

    public void Append(string showDirectory, SpeakerDecision decision, ExportContext? context = null)
    {
        context ??= new ExportContext();
        var canonical = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerDecisions));
        var history = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerHistory));
        if (canonical.EndsWith(".ass", StringComparison.OrdinalIgnoreCase)
            || history.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to write an ASS file.");
        }

        MigrateLegacy(canonical, history);
        JsonlLog.Append(history, decision);
        Rewrite(showDirectory, canonical, history, context);
    }

    public void AppendNoteDeletion(string showDirectory, SpeakerDecision decision, ExportContext? context = null)
    {
        context ??= new ExportContext();
        var canonical = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerDecisions));
        var history = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerHistory));
        if (canonical.EndsWith(".ass", StringComparison.OrdinalIgnoreCase)
            || history.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to write an ASS file.");
        }

        MigrateLegacy(canonical, history);
        JsonlLog.Append(history, ReviewEditor.DeleteSpeakerNote(decision));
        Rewrite(showDirectory, canonical, history, context);
    }

    public void ReplaceCanonical(string showDirectory, IReadOnlyList<SpeakerDecision> latestInWriteOrder, ExportContext? context = null)
    {
        context ??= new ExportContext();
        var canonical = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerDecisions));
        if (canonical.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to write an ASS file.");
        }

        var directory = Path.GetDirectoryName(canonical);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var kept = WithoutPurged(latestInWriteOrder, showDirectory);
        JsonlLog.ReplaceRaw(canonical, CanonicalLines(kept, context));
    }

    private static void Rewrite(string showDirectory, string canonical, string history, ExportContext context)
    {
        var collapsed = WithoutPurged(Collapse(ReadHistory(history), context.CueOrder), showDirectory);
        var lines = new List<string>
        {
            JsonSerializer.Serialize(context.Header(), ReviewJson.Options),
        };
        lines.AddRange(collapsed.Select(item => JsonSerializer.Serialize(item, ReviewJson.Options)));
        JsonlLog.ReplaceRaw(canonical, lines);
    }

    private static List<SpeakerDecision> WithoutPurged(IReadOnlyList<SpeakerDecision> decisions, string showDirectory)
    {
        var purges = ActivePurges(showDirectory);
        if (purges.Count == 0)
        {
            return decisions as List<SpeakerDecision> ?? decisions.ToList();
        }

        var kept = new List<SpeakerDecision>(decisions.Count);
        foreach (var decision in decisions)
        {
            if (!IsPurged(decision, purges))
            {
                kept.Add(decision);
            }
        }

        return kept;
    }

    private static bool IsPurged(SpeakerDecision decision, IReadOnlyList<PatchOp> purges)
    {
        if (decision.Parts is { Count: > 0 } parts)
        {
            return parts.All(part => purges.Any(purge =>
                !string.IsNullOrEmpty(part.CueId) && part.CueId == purge.CueId));
        }

        foreach (var purge in purges)
        {
            if (PatchCollapse.SameCue(purge, new PatchOp { Op = PatchOpKind.Purge, Start = decision.CueStart, CueId = decision.CueId }))
            {
                return true;
            }
        }

        return false;
    }

    private static List<PatchOp> ActivePurges(string showDirectory)
    {
        var history = Path.Combine(showDirectory, ShowPaths.SubtitleHistory);
        if (!File.Exists(history) || new FileInfo(history).Length == 0)
        {
            return [];
        }

        var purges = new List<PatchOp>();
        foreach (var op in PatchCollapse.Latest(JsonlLog.Read<PatchOp>(history)))
        {
            if (op.Op == PatchOpKind.Purge)
            {
                purges.Add(op);
            }
        }

        return purges;
    }

    internal static SpeakerDecision Normalize(SpeakerDecision decision)
    {
        var speaker = decision.Speaker ?? decision.LegacyName;
        var guest = decision.Guest;
        if (speaker is not null && speaker.StartsWith("Guest:", StringComparison.Ordinal))
        {
            guest = true;
            speaker = speaker["Guest:".Length..].Trim();
        }

        var parts = decision.Parts?.Select(part =>
        {
            var partSpeaker = part.Speaker ?? part.LegacyName;
            var partGuest = part.Guest;
            if (partSpeaker is not null && partSpeaker.StartsWith("Guest:", StringComparison.Ordinal))
            {
                partGuest = true;
                partSpeaker = partSpeaker["Guest:".Length..].Trim();
            }

            return part with
            {
                Speaker = partSpeaker,
                Guest = partGuest,
                LegacyName = null,
            };
        }).ToList();
        return decision with
        {
            Speaker = speaker,
            Guest = guest,
            LegacyName = null,
            Parts = parts,
        };
    }

    private static void MigrateLegacy(string canonical, string history)
    {
        if (!File.Exists(canonical) || HasHeader(canonical))
        {
            return;
        }

        var existing = File.Exists(history) ? File.ReadAllText(history) : "";
        var directory = Path.GetDirectoryName(history);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var builder = new StringBuilder(existing);
        if (existing.Length > 0 && !existing.EndsWith('\n'))
        {
            builder.Append('\n');
        }

        foreach (var line in RawDecisionLines(canonical))
        {
            if (existing.Contains(line, StringComparison.Ordinal))
            {
                continue;
            }

            builder.Append(line);
            builder.Append('\n');
        }

        File.WriteAllText(history, builder.ToString(), Utf8);
    }

    private static bool HasHeader(string path)
    {
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var trimmed = line.Trim();
            if (trimmed.StartsWith('['))
            {
                return false;
            }

            using var document = JsonDocument.Parse(trimmed);
            return IsHeader(document.RootElement);
        }

        return false;
    }

    private static IEnumerable<string> RawDecisionLines(string path)
    {
        var text = File.ReadAllText(path);
        var trimmed = text.TrimStart();
        if (trimmed.Length == 0)
        {
            yield break;
        }

        if (trimmed[0] == '[')
        {
            foreach (var decision in ReadFile(path).Decisions)
            {
                yield return JsonSerializer.Serialize(decision, ReviewJson.Options);
            }

            yield break;
        }

        foreach (var line in text.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var value = line.Trim();
            using var document = JsonDocument.Parse(value);
            if (!IsHeader(document.RootElement))
            {
                yield return value;
            }
        }
    }

    public ExportHeader? ReadHeader(string showDirectory)
    {
        var path = Path.Combine(showDirectory, ShowPaths.SpeakerDecisions);
        return ReadFile(path).Header;
    }

    private static (ExportHeader? Header, List<SpeakerDecision> Decisions) ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            return (null, []);
        }

        var text = File.ReadAllText(path);
        var trimmed = text.TrimStart();
        if (trimmed.Length == 0)
        {
            return (null, []);
        }

        ExportHeader? header = null;
        var decisions = new List<SpeakerDecision>();
        if (trimmed[0] == '[')
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new FormatException($"{Path.GetFileName(path)} is not a JSON array.");
            }

            var index = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                index++;
                Take(element, path, index, ref header, decisions);
            }

            return (header, decisions);
        }

        var lineNumber = 0;
        foreach (var line in text.Split('\n'))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var document = JsonDocument.Parse(line);
            Take(document.RootElement, path, lineNumber, ref header, decisions);
        }

        return (header, decisions);
    }

    private static void Take(
        JsonElement element,
        string path,
        int lineNumber,
        ref ExportHeader? header,
        List<SpeakerDecision> decisions)
    {
        try
        {
            if (IsHeader(element))
            {
                header = element.Deserialize<ExportHeader>(ReviewJson.Options);
                return;
            }

            var decision = element.Deserialize<SpeakerDecision>(ReviewJson.Options)
                ?? throw new FormatException("empty object");
            decisions.Add(Normalize(decision));
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Line {lineNumber} in {Path.GetFileName(path)} is not valid JSON. {ex.Message}");
        }
    }

    private static bool IsHeader(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (element.TryGetProperty("record", out var record)
            && record.ValueKind == JsonValueKind.String
            && record.GetString() == "header")
        {
            return true;
        }

        return !element.TryGetProperty("action", out var action) || action.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
    }

    private static List<SpeakerDecision> ReadHistory(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var text = File.ReadAllText(path);
        var decisions = new List<SpeakerDecision>();
        Dictionary<string, int> latest = [with(StringComparer.Ordinal)];
        var lineNumber = 0;
        foreach (var line in text.Split('\n'))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var element = document.RootElement;
                if (element.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException("expected an object");
                }

                if (element.TryGetProperty("record", out var record)
                    && record.ValueKind == JsonValueKind.String
                    && record.GetString() == "delete_note")
                {
                    var cueStart = element.TryGetProperty("cue_start", out var start) ? start.GetString() : null;
                    if (string.IsNullOrEmpty(cueStart))
                    {
                        throw new FormatException("delete_note requires cue_start");
                    }

                    var index = FindLatest(latest, cueStart);
                    if (index is int slot)
                    {
                        decisions[slot] = decisions[slot] with { Note = null };
                    }

                    continue;
                }

                if (IsHeader(element))
                {
                    continue;
                }

                var decision = Normalize(element.Deserialize<SpeakerDecision>(ReviewJson.Options)
                    ?? throw new FormatException("empty object"));
                decisions.Add(decision);
                latest[decision.CueStart] = decisions.Count - 1;
            }
            catch (JsonException) when (JsonlLog.IsTornTail(text, lineNumber - 1, text.Split('\n').Length))
            {
                // A crash can leave a partial last line. The earlier lines stay valid.
            }
            catch (JsonException ex)
            {
                throw new FormatException($"Line {lineNumber} in {Path.GetFileName(path)} is not valid JSON. {ex.Message}");
            }
        }

        return decisions;
    }

    private static int? FindLatest(Dictionary<string, int> latest, string cueStart)
    {
        if (latest.TryGetValue(cueStart, out var exact))
        {
            return exact;
        }

        int? found = null;
        var matches = 0;
        foreach (var (key, index) in latest)
        {
            if (!AssClock.SameInstant(key, cueStart))
            {
                continue;
            }

            found = index;
            matches++;
        }

        return matches == 1 ? found : null;
    }

    private static List<SpeakerDecision> Collapse(IReadOnlyList<SpeakerDecision> lines, IReadOnlyList<string>? cueOrder)
    {
        Dictionary<string, int> latestAt = [with(StringComparer.Ordinal)];
        for (var i = 0; i < lines.Count; i++)
        {
            latestAt[lines[i].CueStart] = i;
        }

        Dictionary<string, int> rank = [with(StringComparer.Ordinal)];
        if (cueOrder is not null)
        {
            for (var i = 0; i < cueOrder.Count; i++)
            {
                rank.TryAdd(cueOrder[i], i);
            }
        }

        return latestAt
            .OrderBy(pair => rank.TryGetValue(pair.Key, out var place) ? place : int.MaxValue)
            .ThenBy(pair => pair.Value)
            .Select(pair => lines[pair.Value])
            .ToList();
    }
}
