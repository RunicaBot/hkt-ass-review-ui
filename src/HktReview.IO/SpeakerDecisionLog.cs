using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HktReview.Domain;

namespace HktReview.IO;

public sealed class SpeakerDecisionLog : ISpeakerDecisionLog
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public IReadOnlyList<SpeakerDecision> Read(string showDirectory)
    {
        var path = Path.Combine(showDirectory, ShowPaths.SpeakerDecisions);
        return ReadFile(path).Decisions;
    }

    public void Append(string showDirectory, SpeakerDecision decision, SpeakerExportContext? context = null)
    {
        context ??= new SpeakerExportContext();
        var canonical = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerDecisions));
        var history = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SpeakerHistory));
        if (canonical.EndsWith(".ass", StringComparison.OrdinalIgnoreCase)
            || history.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to write an ASS file.");
        }

        MigrateLegacy(canonical, history);
        JsonlLog.Append(history, decision);
        var collapsed = Collapse(JsonlLog.Read<SpeakerDecision>(history).Select(Normalize).ToList(), context.CueOrder);
        var lines = new List<string>
        {
            JsonSerializer.Serialize(new SpeakerExportHeader
            {
                ShowId = context.ShowId,
                HintsFile = context.HintsFile,
                HintsSha256 = context.HintsSha256,
            }, ReviewJson.Options),
        };
        lines.AddRange(collapsed.Select(item => JsonSerializer.Serialize(item, ReviewJson.Options)));
        JsonlLog.ReplaceRaw(canonical, lines);
    }

    internal static SpeakerDecision Normalize(SpeakerDecision decision)
    {
        var parts = decision.Parts?.Select(part => part with
        {
            Speaker = part.Speaker ?? part.LegacyName,
            LegacyName = null,
        }).ToList();
        return decision with
        {
            Speaker = decision.Speaker ?? decision.LegacyName,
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

    private static (SpeakerExportHeader? Header, List<SpeakerDecision> Decisions) ReadFile(string path)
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

        SpeakerExportHeader? header = null;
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
        ref SpeakerExportHeader? header,
        List<SpeakerDecision> decisions)
    {
        try
        {
            if (IsHeader(element))
            {
                header = element.Deserialize<SpeakerExportHeader>(ReviewJson.Options);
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

    private static List<SpeakerDecision> Collapse(IReadOnlyList<SpeakerDecision> lines, IReadOnlyList<string>? cueOrder)
    {
        var latestAt = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            latestAt[lines[i].CueStart] = i;
        }

        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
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

    private sealed record SpeakerExportHeader
    {
        [JsonPropertyName("record")]
        public string Record { get; init; } = "header";

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        [JsonPropertyName("show_id")]
        public string? ShowId { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        [JsonPropertyName("hints_file")]
        public string? HintsFile { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        [JsonPropertyName("hints_sha256")]
        public string? HintsSha256 { get; init; }
    }
}
