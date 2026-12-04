using System.Text;
using HktReview.Domain;

namespace HktReview.IO;

public sealed class AssDialogueReader : IAssDialogueReader
{
    public IReadOnlyList<AssCue> Read(string assPath)
    {
        var cues = new List<AssCue>();
        using var stream = File.OpenRead(assPath);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Dialogue:", StringComparison.Ordinal))
            {
                continue;
            }

            var body = trimmed["Dialogue:".Length..].TrimStart();
            var parts = body.Split(',', 10);
            if (parts.Length < 10)
            {
                throw new FormatException($"Line {lineNumber} is not a Dialogue row with 10 fields.");
            }

            if (!int.TryParse(parts[0].Trim(), out var layer)
                || !int.TryParse(parts[5].Trim(), out var marginL)
                || !int.TryParse(parts[6].Trim(), out var marginR)
                || !int.TryParse(parts[7].Trim(), out var marginV))
            {
                throw new FormatException($"Line {lineNumber} has a non-numeric layer or margin.");
            }

            var start = parts[1].Trim();
            var end = parts[2].Trim();
            if (!AssClock.TryParse(start, out _) || !AssClock.TryParse(end, out _))
            {
                throw new FormatException($"Line {lineNumber} has a time that is not H:MM:SS.cc.");
            }

            var style = parts[3].Trim();
            cues.Add(new AssCue(
                layer,
                start,
                end,
                style,
                parts[4].Trim(),
                marginL,
                marginR,
                marginV,
                parts[8].Trim(),
                parts[9],
                style == "Note" ? CueKind.Note : CueKind.Speech,
                cues.Count.ToString()));
        }

        return cues;
    }
}
