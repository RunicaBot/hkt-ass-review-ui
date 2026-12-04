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
                var item = JsonSerializer.Deserialize<T>(line, ReviewJson.Options)
                    ?? throw new FormatException("empty object");
                list.Add(item);
            }
            catch (JsonException ex)
            {
                throw new FormatException($"Line {lineNumber} in {Path.GetFileName(path)} is not valid JSON. {ex.Message}");
            }
        }

        return list;
    }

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
        File.AppendAllText(path, json + "\n", Utf8);
    }

    public static void ReplaceRaw(string path, IEnumerable<string> jsonLines)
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

        var builder = new StringBuilder();
        foreach (var line in jsonLines)
        {
            builder.Append(line);
            builder.Append('\n');
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, builder.ToString(), Utf8);
        File.Move(temp, path, overwrite: true);
    }
}
