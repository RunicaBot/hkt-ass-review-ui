using System.Text;
using System.Text.Json;

namespace HktReview.IO;

internal static class JsonlLog
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static IReadOnlyList<T> Read<T>(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var text = File.ReadAllText(path);
        var trimmed = text.TrimStart();
        if (trimmed.Length == 0)
        {
            return [];
        }

        if (trimmed[0] == '[')
        {
            try
            {
                return JsonSerializer.Deserialize<List<T>>(text, ReviewJson.Options) ?? [];
            }
            catch (JsonException ex)
            {
                throw new FormatException($"{Path.GetFileName(path)} is not a JSON array. {ex.Message}");
            }
        }

        var list = new List<T>();
        var pieces = text.Split('\n');
        for (var index = 0; index < pieces.Length; index++)
        {
            var line = pieces[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                var item = JsonSerializer.Deserialize<T>(line, ReviewJson.Options)
                    ?? throw new FormatException("empty object");
                list.Add(item);
            }
            catch (JsonException) when (IsTornTail(text, index, pieces.Length))
            {
                // A crash can leave a partial last line. The earlier lines stay valid.
            }
            catch (JsonException ex)
            {
                throw new FormatException($"Line {index + 1} in {Path.GetFileName(path)} is not valid JSON. {ex.Message}");
            }
        }

        return list;
    }

    /// <summary>The last line of a file that does not end in a newline and failed to parse.</summary>
    internal static bool IsTornTail(string text, int lineIndex, int lineCount) =>
        text.Length > 0 && text[^1] != '\n' && lineIndex == lineCount - 1;

    public static void Append<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (path.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to write an ASS file.");
        }

        var json = JsonSerializer.Serialize(value, ReviewJson.Options);
        AppendRaw(path, json);
    }

    public static void AppendRaw(string path, string jsonLine)
    {
        Prepare(path);
        if (jsonLine.EndsWith('\n'))
        {
            jsonLine = jsonLine.TrimEnd('\n');
        }

        var bytes = Utf8.GetBytes(jsonLine + "\n");
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    public static void ReplaceRaw(string path, IEnumerable<string> jsonLines)
    {
        var builder = new StringBuilder();
        foreach (var line in jsonLines)
        {
            builder.Append(line);
            builder.Append('\n');
        }

        ReplaceText(path, builder.ToString());
    }

    public static void ReplaceText(string path, string contents)
    {
        Prepare(path);
        var temp = path + ".tmp";
        var bytes = Utf8.GetBytes(contents);
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, path, overwrite: true);
    }

    private static void Prepare(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (path.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to write an ASS file.");
        }
    }
}
