using System.Text.Json;
using System.Text.Json.Serialization;
using HktReview.Domain;

namespace HktReview.IO;

public sealed record OverlapLoadResult(
    string? RelativePath,
    IReadOnlyList<OverlapItem> Items,
    string? Error);

/// <summary>
/// Reads <c>possible_overlaps.tsv</c> from the opened folder, then from <c>diarization/</c>.
/// Review state is a separate file and is not part of the subtitle or speaker export.
/// </summary>
public sealed class OverlapReviewStore
{
    public const string FileName = "possible_overlaps.tsv";

    public const string StatePath = "review/overlaps_review.jsonl";

    public const string ExportPath = "review/overlaps_review.tsv";

    private static readonly string[] Required =
    [
        "cue_start",
        "cue_end",
        "segment",
        "text",
        "ja_text",
        "main_speaker",
        "main_confidence",
        "second_voice",
        "change_from",
        "change_to",
        "change_time",
        "source_mode",
    ];

    public OverlapLoadResult Load(string showDirectory)
    {
        var path = Find(showDirectory);
        if (path is null)
        {
            return new OverlapLoadResult(null, [], null);
        }

        try
        {
            var rows = Read(path.FullPath);
            return new OverlapLoadResult(path.Relative, OverlapGrouping.Group(rows), null);
        }
        catch (Exception ex)
        {
            return new OverlapLoadResult(path.Relative, [], ex.Message);
        }
    }

    public IReadOnlyDictionary<string, OverlapReview> ReadState(string showDirectory)
    {
        var path = Path.Combine(showDirectory, StatePath);
        Dictionary<string, OverlapReview> map = [with(StringComparer.Ordinal)];
        if (!File.Exists(path))
        {
            return map;
        }

        foreach (var record in JsonlLog.Read<OverlapStateLine>(path))
        {
            if (string.IsNullOrWhiteSpace(record.CueStart) || string.IsNullOrWhiteSpace(record.CueEnd))
            {
                continue;
            }

            var review = new OverlapReview(
                record.CueStart,
                record.CueEnd,
                OverlapVerdicts.Parse(record.Verdict),
                record.LineSpeaker ?? "",
                record.CutOffSpeaker ?? "",
                record.StackSub ?? "",
                record.Note ?? "");
            map[OverlapReview.Key(review.CueStart, review.CueEnd)] = review;
        }

        return map;
    }

    public void WriteState(string showDirectory, IEnumerable<OverlapReview> reviews)
    {
        var path = Path.Combine(showDirectory, StatePath);
        JsonlLog.ReplaceRaw(path, StateLines(reviews));
    }

    /// <summary>Canonical overlap lines. Empty reviews are omitted, same as <see cref="WriteState"/>.</summary>
    public static IEnumerable<string> StateLines(IEnumerable<OverlapReview> reviews) =>
        reviews
            .Where(review => OverlapVerdicts.Wire(review.Verdict).Length > 0
                || review.LineSpeaker.Length > 0
                || review.CutOffSpeaker.Length > 0
                || review.StackSub.Length > 0
                || review.Note.Length > 0)
            .Select(review => JsonSerializer.Serialize(OverlapStateLine.From(review), ReviewJson.Options));

    public string WriteExport(string showDirectory, IReadOnlyList<OverlapItem> items, IReadOnlyDictionary<string, OverlapReview> reviews)
    {
        var path = Path.Combine(showDirectory, ExportPath);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, OverlapExport.Tsv(items, reviews));
        return path;
    }

    private static Found? Find(string showDirectory)
    {
        var beside = Path.Combine(showDirectory, FileName);
        if (File.Exists(beside))
        {
            return new Found(beside, FileName);
        }

        var nested = Path.Combine(showDirectory, ShowPaths.HintDirectory, FileName);
        if (File.Exists(nested))
        {
            return new Found(nested, ShowPaths.HintDirectory + "/" + FileName);
        }

        return null;
    }

    private static List<OverlapRaw> Read(string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length == 0)
        {
            return [];
        }

        var header = lines[0].Split('\t');
        Dictionary<string, int> index = [with(StringComparer.Ordinal)];
        for (var column = 0; column < header.Length; column++)
        {
            index[header[column].Trim()] = column;
        }

        foreach (var name in Required)
        {
            if (!index.ContainsKey(name))
            {
                throw new FormatException($"Overlaps were not loaded. Missing column {name}.");
            }
        }

        string Cell(string[] cells, string name)
        {
            var at = index[name];
            return at < cells.Length ? cells[at].Trim() : "";
        }

        var rows = new List<OverlapRaw>();
        for (var row = 1; row < lines.Length; row++)
        {
            if (string.IsNullOrWhiteSpace(lines[row]))
            {
                continue;
            }

            var cells = lines[row].Split('\t');
            var start = Cell(cells, "cue_start");
            var end = Cell(cells, "cue_end");
            if (start.Length == 0 || end.Length == 0)
            {
                throw new FormatException($"Overlaps were not loaded. Row {row + 1} has no cue time.");
            }

            if (!AssClock.TryParse(start, out _) || !AssClock.TryParse(end, out _) || !AssClock.TryParse(Cell(cells, "change_time"), out _))
            {
                throw new FormatException($"Overlaps were not loaded. Row {row + 1} has a time that is not H:MM:SS.cc.");
            }

            rows.Add(new OverlapRaw(
                start,
                end,
                Cell(cells, "segment"),
                Cell(cells, "text"),
                Cell(cells, "ja_text"),
                Cell(cells, "main_speaker"),
                Cell(cells, "main_confidence"),
                Cell(cells, "second_voice"),
                Cell(cells, "change_from"),
                Cell(cells, "change_to"),
                Cell(cells, "change_time"),
                Cell(cells, "source_mode")));
        }

        return rows;
    }

    private sealed record Found(string FullPath, string Relative);

    private sealed record OverlapStateLine
    {
        [JsonPropertyName("cue_start")]
        public string? CueStart { get; init; }

        [JsonPropertyName("cue_end")]
        public string? CueEnd { get; init; }

        [JsonPropertyName("verdict")]
        public string? Verdict { get; init; }

        [JsonPropertyName("line_speaker")]
        public string? LineSpeaker { get; init; }

        [JsonPropertyName("cut_off_speaker")]
        public string? CutOffSpeaker { get; init; }

        [JsonPropertyName("stack_sub")]
        public string? StackSub { get; init; }

        [JsonPropertyName("note")]
        public string? Note { get; init; }

        public static OverlapStateLine From(OverlapReview review) => new()
        {
            CueStart = review.CueStart,
            CueEnd = review.CueEnd,
            Verdict = OverlapVerdicts.Wire(review.Verdict),
            LineSpeaker = review.LineSpeaker,
            CutOffSpeaker = review.CutOffSpeaker,
            StackSub = review.StackSub,
            Note = review.Note,
        };
    }
}
