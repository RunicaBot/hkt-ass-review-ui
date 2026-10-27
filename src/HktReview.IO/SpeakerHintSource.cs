using System.Globalization;
using System.Text.Json;
using HktReview.Domain;

namespace HktReview.IO;

public sealed class SpeakerHintSource : ISpeakerHintSource
{
    private static readonly string[] RequiredColumns =
    [
        "start",
        "end",
        "segment",
        "current_tag",
        "ja_text",
        "hint_name",
        "confidence",
        "top_cos",
        "margin",
        "runner_up",
    ];

    public IReadOnlyList<SpeakerHint> Load(string showDirectory)
    {
        var directory = Path.Combine(showDirectory, ShowPaths.HintDirectory);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var jsonPath = Path.Combine(showDirectory, ShowPaths.HintJson);
        var tsvPath = Path.Combine(showDirectory, ShowPaths.HintTsv);
        var jsonExists = File.Exists(jsonPath);
        var tsvExists = File.Exists(tsvPath);
        if (!jsonExists && !tsvExists)
        {
            return [];
        }

        if (jsonExists)
        {
            try
            {
                return ReadJson(jsonPath);
            }
            catch (Exception) when (tsvExists)
            {
                return ReadTsv(tsvPath);
            }
        }

        return ReadTsv(tsvPath);
    }

    public string? LoadedRelativePath(string showDirectory)
    {
        var directory = Path.Combine(showDirectory, ShowPaths.HintDirectory);
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var jsonPath = Path.Combine(showDirectory, ShowPaths.HintJson);
        var tsvPath = Path.Combine(showDirectory, ShowPaths.HintTsv);
        var jsonExists = File.Exists(jsonPath);
        var tsvExists = File.Exists(tsvPath);
        if (!jsonExists && !tsvExists)
        {
            return null;
        }

        if (jsonExists)
        {
            try
            {
                _ = ReadJson(jsonPath);
                return ShowPaths.HintJson;
            }
            catch (Exception) when (tsvExists)
            {
                return ShowPaths.HintTsv;
            }
        }

        return ShowPaths.HintTsv;
    }

    private static IReadOnlyList<SpeakerHint> ReadJson(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<List<SpeakerHint>>(stream, ReviewJson.Options)
            ?? throw new FormatException("speaker_hints.json is empty.");
    }

    private static IReadOnlyList<SpeakerHint> ReadTsv(string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length == 0)
        {
            return [];
        }

        var header = lines[0].Split('\t');
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var column = 0; column < header.Length; column++)
        {
            index[header[column].Trim()] = column;
        }

        foreach (var name in RequiredColumns)
        {
            if (!index.ContainsKey(name))
            {
                throw new HintFormatException(name, $"Hints are disabled. Missing column {name}.");
            }
        }

        var hints = new List<SpeakerHint>();
        for (var row = 1; row < lines.Length; row++)
        {
            if (string.IsNullOrWhiteSpace(lines[row]))
            {
                continue;
            }

            var cells = lines[row].Split('\t');
            string Cell(string name)
            {
                var at = index[name];
                return at < cells.Length ? cells[at].Trim() : "";
            }

            string? Optional(string name)
            {
                var value = Cell(name);
                return value.Length == 0 ? null : value;
            }

            hints.Add(new SpeakerHint
            {
                Start = Cell("start"),
                End = Cell("end"),
                Segment = Cell("segment"),
                CurrentTag = Cell("current_tag"),
                JaText = Cell("ja_text"),
                HintName = Cell("hint_name"),
                Confidence = ParseConfidence(Cell("confidence")),
                TopCos = ParseDouble(Optional("top_cos")),
                Margin = ParseDouble(Optional("margin")),
                RunnerUp = Optional("runner_up"),
            });
        }

        return hints;
    }

    private static HintConfidence ParseConfidence(string value)
    {
        if (value.Equals("high", StringComparison.OrdinalIgnoreCase))
        {
            return HintConfidence.High;
        }

        if (value.Equals("medium", StringComparison.OrdinalIgnoreCase))
        {
            return HintConfidence.Medium;
        }

        if (value.Equals("unsure", StringComparison.OrdinalIgnoreCase))
        {
            return HintConfidence.Unsure;
        }

        throw new HintFormatException("confidence", $"Hints are disabled. Unknown confidence \"{value}\".");
    }

    private static double? ParseDouble(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            throw new HintFormatException("top_cos", $"Hints are disabled. \"{value}\" is not a number.");
        }

        return number;
    }
}
