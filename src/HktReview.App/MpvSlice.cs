using System.Diagnostics;
using System.Globalization;

namespace HktReview.App;

/// <summary>
/// Builds the mpv argument list for one cue slice and starts mpv.
/// Times are the cue's displayed start and end, in seconds.
/// </summary>
public static class MpvSlice
{
    public const string Executable = "mpv";

    public static string FormatSeconds(double seconds) =>
        seconds.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Returns a status message when the slice cannot be opened.</summary>
    public static string? Problem(string? mediaPath, double startSeconds, double endSeconds)
    {
        if (string.IsNullOrWhiteSpace(mediaPath))
        {
            return "Open a video before looping a line in mpv.";
        }

        if (!File.Exists(mediaPath))
        {
            return "The video file is missing. Open it again before looping a line in mpv.";
        }

        if (!(endSeconds > startSeconds))
        {
            return "This line ends at or before it starts, so mpv was not opened.";
        }

        return null;
    }

    public static IReadOnlyList<string> Arguments(string mediaPath, double startSeconds, double endSeconds)
    {
        var start = FormatSeconds(startSeconds);
        var end = FormatSeconds(endSeconds);
        return
        [
            "--no-config",
            "--volume=130",
            "--speed=0.5",
            "--start=" + start,
            "--ab-loop-a=" + start,
            "--ab-loop-b=" + end,
            "--loop-file=inf",
            mediaPath,
        ];
    }
}

public interface IMpvLauncher
{
    void Start(IReadOnlyList<string> arguments);
}

/// <summary>Starts <c>mpv</c> from PATH. Each call is its own process.</summary>
public sealed class ProcessMpvLauncher : IMpvLauncher
{
    public void Start(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo
        {
            FileName = MpvSlice.Executable,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (Process.Start(start) is null)
        {
            throw new InvalidOperationException("mpv did not start.");
        }
    }
}
