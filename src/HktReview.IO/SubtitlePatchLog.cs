using System.Text;
using System.Text.Json;
using HktReview.Domain;

namespace HktReview.IO;

public sealed class SubtitlePatchLog : ISubtitlePatchLog
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public IReadOnlyList<PatchOp> Read(string showDirectory)
    {
        MoveLegacyIntoReview(showDirectory);
        var canonical = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SubtitlePatch));
        var history = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SubtitleHistory));
        MigrateLegacy(canonical, history);
        if (File.Exists(history) && new FileInfo(history).Length > 0)
        {
            return PatchCollapse.Latest(JsonlLog.Read<PatchOp>(history)).ToList();
        }

        return ReadFile(canonical).Ops;
    }

    /// <summary>Canonical <c>review_decisions.jsonl</c> lines for an already collapsed op list.</summary>
    public static IReadOnlyList<string> CanonicalLines(IReadOnlyList<PatchOp> collapsed, ExportContext context)
    {
        var lines = new List<string> { JsonSerializer.Serialize(context.Header(), ReviewJson.Options) };
        lines.AddRange(collapsed.Select(op => JsonSerializer.Serialize(op, ReviewJson.Options)));
        return lines;
    }

    public ExportHeader? ReadHeader(string showDirectory)
    {
        MoveLegacyIntoReview(showDirectory);
        var path = Path.Combine(showDirectory, ShowPaths.SubtitlePatch);
        return ReadFile(path).Header;
    }

    public void Append(string showDirectory, PatchOp op, ExportContext? context = null)
    {
        context ??= new ExportContext();
        MoveLegacyIntoReview(showDirectory);
        var canonical = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SubtitlePatch));
        var history = Path.GetFullPath(Path.Combine(showDirectory, ShowPaths.SubtitleHistory));
        if (canonical.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to write an ASS file.");
        }

        var historyDirectory = Path.GetDirectoryName(history);
        if (!string.IsNullOrEmpty(historyDirectory))
        {
            Directory.CreateDirectory(historyDirectory);
        }

        MigrateLegacy(canonical, history);
        JsonlLog.Append(history, op);
        var collapsed = PatchCollapse.Canonical(JsonlLog.Read<PatchOp>(history));
        var lines = new List<string> { JsonSerializer.Serialize(context.Header(), ReviewJson.Options) };
        lines.AddRange(collapsed.Select(item => JsonSerializer.Serialize(item, ReviewJson.Options)));
        JsonlLog.ReplaceRaw(canonical, lines);
    }

    /// <summary>
    /// A pack that still has the subtitle files next to the ASS is moved into <c>review/</c>
    /// the first time it is read or written. A file already in <c>review/</c> wins.
    /// </summary>
    private static void MoveLegacyIntoReview(string showDirectory)
    {
        MoveOnce(
            Path.Combine(showDirectory, ShowPaths.LegacySubtitlePatch),
            Path.Combine(showDirectory, ShowPaths.SubtitlePatch));
        MoveOnce(
            Path.Combine(showDirectory, ShowPaths.LegacySubtitleHistory),
            Path.Combine(showDirectory, ShowPaths.SubtitleHistory));
    }

    private static void MoveOnce(string legacy, string current)
    {
        if (!File.Exists(legacy) || File.Exists(current))
        {
            return;
        }

        var directory = Path.GetDirectoryName(current);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.Move(legacy, current);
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

        foreach (var line in RawLines(canonical))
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

    private static IEnumerable<string> RawLines(string path)
    {
        var text = File.ReadAllText(path);
        var trimmed = text.TrimStart();
        if (trimmed.Length == 0)
        {
            yield break;
        }

        if (trimmed[0] == '[')
        {
            foreach (var op in ReadFile(path).Ops)
            {
                yield return JsonSerializer.Serialize(op, ReviewJson.Options);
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

    private static (ExportHeader? Header, List<PatchOp> Ops) ReadFile(string path)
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
        var ops = new List<PatchOp>();
        if (trimmed[0] == '[')
        {
            using var document = JsonDocument.Parse(text);
            var index = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                index++;
                Take(element, path, index, ref header, ops);
            }

            return (header, ops);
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
            Take(document.RootElement, path, lineNumber, ref header, ops);
        }

        return (header, ops);
    }

    private static void Take(
        JsonElement element,
        string path,
        int lineNumber,
        ref ExportHeader? header,
        List<PatchOp> ops)
    {
        try
        {
            if (IsHeader(element))
            {
                header = element.Deserialize<ExportHeader>(ReviewJson.Options);
                return;
            }

            var op = element.Deserialize<PatchOp>(ReviewJson.Options)
                ?? throw new FormatException("empty object");
            ops.Add(op);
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

        return !element.TryGetProperty("op", out var op) || op.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
    }
}
