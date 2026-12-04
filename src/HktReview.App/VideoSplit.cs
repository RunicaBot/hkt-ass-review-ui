using System.Text.Json;
using System.Text.Json.Serialization;
using HktReview.IO;

namespace HktReview.App;

/// <summary>
/// Share of the flexible space given to the video. 0.5 is an even split
/// with the cue list. Values outside 0.2–0.8 are pulled back so neither
/// side can be dragged away.
/// </summary>
public static class VideoSplit
{
    public const double DefaultFraction = 0.5;

    public const double MinimumFraction = 0.2;

    public const double MaximumFraction = 0.8;

    public static double Normalize(double fraction)
    {
        if (double.IsNaN(fraction) || double.IsInfinity(fraction))
        {
            return DefaultFraction;
        }

        return Math.Clamp(fraction, MinimumFraction, MaximumFraction);
    }

    public static double Fraction(double videoHeight, double listHeight)
    {
        var total = videoHeight + listHeight;
        if (total <= 0)
        {
            return DefaultFraction;
        }

        return Normalize(videoHeight / total);
    }
}

/// <summary>
/// Last video/list ratio, beside <c>sessions.json</c> in the user data directory.
/// </summary>
public sealed class LayoutStore
{
    private readonly string _path;

    public LayoutStore(string? path = null)
    {
        _path = path ?? Path.Combine(SessionStore.AppDataDirectory(), "layout.json");
    }

    public double LoadVideoFraction()
    {
        if (!File.Exists(_path))
        {
            return VideoSplit.DefaultFraction;
        }

        try
        {
            var saved = JsonSerializer.Deserialize<LayoutFile>(File.ReadAllText(_path));
            return saved is null ? VideoSplit.DefaultFraction : VideoSplit.Normalize(saved.VideoFraction);
        }
        catch (JsonException)
        {
            return VideoSplit.DefaultFraction;
        }
    }

    public void SaveVideoFraction(double fraction)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(
            new LayoutFile(VideoSplit.Normalize(fraction)),
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_path, json);
    }

    private sealed record LayoutFile(
        [property: JsonPropertyName("video_fraction")] double VideoFraction);
}
