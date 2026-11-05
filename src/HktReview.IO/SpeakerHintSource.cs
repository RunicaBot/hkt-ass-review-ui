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
        var located = Locate(showDirectory);
        if (located is null)
        {
            return [];
        }

        if (located.JsonExists)
        {
            try
            {
                return ReadJson(located.JsonPath);
            }
            catch (Exception) when (located.TsvExists)
            {
                return ReadTsv(located.TsvPath);
            }
        }

        return ReadTsv(located.TsvPath);
    }

    public string? LoadedRelativePath(string showDirectory)
    {
        var located = Locate(showDirectory);
        if (located is null)
        {
            return null;
        }

        if (located.JsonExists)
        {
            try
            {
                _ = ReadJson(located.JsonPath);
                return located.JsonRelative;
            }
            catch (Exception) when (located.TsvExists)
            {
                return located.TsvRelative;
            }
        }

        return located.TsvRelative;
    }

    /// <summary>
    /// Hints beside the ASS win. <c>diarization/</c> is only the fallback for packs that still nest them.
    /// </summary>
    private static HintPlace? Locate(string showDirectory)
    {
        var beside = Place(showDirectory, "", ShowPaths.HintFileNameJson, ShowPaths.HintFileNameTsv);
        if (beside is not null)
        {
            return beside;
        }

        return Place(showDirectory, ShowPaths.HintDirectory, ShowPaths.HintFileNameJson, ShowPaths.HintFileNameTsv);
    }

    private static HintPlace? Place(string showDirectory, string folder, string jsonName, string tsvName)
    {
        var jsonRelative = string.IsNullOrEmpty(folder) ? jsonName : folder + "/" + jsonName;
        var tsvRelative = string.IsNullOrEmpty(folder) ? tsvName : folder + "/" + tsvName;
        var jsonPath = Path.Combine(showDirectory, jsonRelative);
        var tsvPath = Path.Combine(showDirectory, tsvRelative);
        var jsonExists = File.Exists(jsonPath);
        var tsvExists = File.Exists(tsvPath);
        if (!jsonExists && !tsvExists)
        {
            return null;
        }

        return new HintPlace(jsonPath, tsvPath, jsonRelative, tsvRelative, jsonExists, tsvExists);
    }

    private sealed record HintPlace(
        string JsonPath,
        string TsvPath,
        string JsonRelative,
        string TsvRelative,
        bool JsonExists,
        bool TsvExists);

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
