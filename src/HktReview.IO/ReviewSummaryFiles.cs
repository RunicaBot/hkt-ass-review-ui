using System.Text;
using System.Text.Json;
using HktReview.Domain;

namespace HktReview.IO;

/// <summary>Writes the two bot-facing review files. Does not touch the JSONL logs or the overlap TSV.</summary>
public static class ReviewSummaryFiles
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions Indented = new(ReviewJson.Options)
    {
        WriteIndented = true,
    };

    public static void Write(string showDirectory, ReviewPackage package)
    {
        var directory = Path.Combine(showDirectory, ShowPaths.ReviewDirectory);
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(showDirectory, ShowPaths.ReviewSummary),
            JsonSerializer.Serialize(package.Summary, Indented) + "\n",
            Utf8);
        File.WriteAllText(Path.Combine(showDirectory, ShowPaths.ReviewLines), package.LinesTsv, Utf8);
    }
}
