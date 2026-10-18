using System.Text.Json;
using System.Text.Json.Serialization;

namespace HktReview.IO;

public sealed record SessionMemory(
    [property: JsonPropertyName("video")] string? Video,
    [property: JsonPropertyName("speed")] double Speed,
    [property: JsonPropertyName("follow_playback")] bool? FollowPlayback = null);

public sealed class SessionStore
{
    private readonly string _path;

    public SessionStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppDataDirectory(), "sessions.json");
    }

    public SessionMemory? Load(string showDirectory)
    {
        var all = Read();
        var key = Path.GetFullPath(showDirectory);
        return all.TryGetValue(key, out var memory) ? memory : null;
    }

    public void Save(string showDirectory, string? video, double speed, bool? followPlayback = null)
    {
        var all = Read();
        all[Path.GetFullPath(showDirectory)] = new SessionMemory(video, speed, followPlayback);
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(all, SessionJson.Options);
        File.WriteAllText(_path, json);
    }

    private Dictionary<string, SessionMemory> Read()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, SessionMemory>>(File.ReadAllText(_path), SessionJson.Options)
                ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string AppDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hkt-review");
        }

        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library",
                "Application Support",
                "hkt-review");
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(xdg))
        {
            xdg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }

        return Path.Combine(xdg, "hkt-review");
    }

    private static class SessionJson
    {
        public static JsonSerializerOptions Options { get; } = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = true,
        };
    }
}
