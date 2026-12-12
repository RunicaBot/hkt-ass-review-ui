using System.IO.Compression;
using System.Text.RegularExpressions;

namespace HktReview.IO;

/// <summary>
/// Names and writes <c>&lt;show&gt;_reviewN_YYYYMMDD.zip</c> without replacing an earlier number.
/// </summary>
public static partial class ReviewBundle
{
    public static string ShowToken(string? showId, string showDirectory)
    {
        var raw = string.IsNullOrWhiteSpace(showId)
            ? new DirectoryInfo(showDirectory).Name
            : showId.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(raw.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return cleaned.Length == 0 ? "show" : cleaned;
    }

    public static string NextZipName(string showDirectory, string showToken, DateTimeOffset when)
    {
        var directory = Path.Combine(showDirectory, ShowPaths.ReviewDirectory);
        var next = 1;
        if (Directory.Exists(directory))
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*.zip"))
            {
                var match = ZipPattern().Match(Path.GetFileName(path));
                if (match.Success && int.TryParse(match.Groups["n"].Value, out var number) && number >= next)
                {
                    next = number + 1;
                }
            }
        }

        string name;
        do
        {
            name = $"{showToken}_review{next}_{when:yyyyMMdd}.zip";
            next++;
        }
        while (File.Exists(Path.Combine(directory, name)));

        return name;
    }

    public static int NumberOf(string zipName)
    {
        var match = ZipPattern().Match(zipName);
        return match.Success && int.TryParse(match.Groups["n"].Value, out var number) ? number : 0;
    }

    public static string WriteZip(string showDirectory, string zipName, bool includeOverlapsTsv)
    {
        var directory = Path.Combine(showDirectory, ShowPaths.ReviewDirectory);
        Directory.CreateDirectory(directory);
        var zipPath = Path.Combine(directory, zipName);
        if (File.Exists(zipPath))
        {
            throw new IOException($"Refusing to overwrite {zipName}.");
        }

        List<string> entries =
        [
            ShowPaths.ReviewSummary,
            ShowPaths.ReviewLines,
            ShowPaths.SubtitlePatch,
            ShowPaths.SubtitleHistory,
            ShowPaths.SpeakerDecisions,
        ];
        if (includeOverlapsTsv)
        {
            entries.Add(OverlapReviewStore.ExportPath);
        }

        if (File.Exists(Path.Combine(showDirectory, OverlapReviewStore.StatePath)))
        {
            entries.Add(OverlapReviewStore.StatePath);
        }

        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var relative in entries)
        {
            var absolute = Path.Combine(showDirectory, relative);
            if (!File.Exists(absolute))
            {
                continue;
            }

            zip.CreateEntryFromFile(absolute, Path.GetFileName(relative));
        }

        return zipPath;
    }

    [GeneratedRegex(@"_review(?<n>\d+)_\d{8}\.zip$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ZipPattern();
}
