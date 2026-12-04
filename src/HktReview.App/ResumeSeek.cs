namespace HktReview.App;

/// <summary>
/// A paused seek already moved the demuxer. Playing again must not issue that
/// same seek a second time: LibVLC then prerolls for more than a second.
/// While paused, <c>Player.Time</c> often still reports the pre-seek clock, so
/// a seek that was already applied counts as arrived.
/// </summary>
public static class ResumeSeek
{
    public const long ToleranceMs = 400;

    public static bool AlreadyThere(long? lastAppliedMs, long reportedMs, long targetMs)
    {
        if (lastAppliedMs == targetMs)
        {
            return true;
        }

        if (reportedMs < 0)
        {
            return false;
        }

        return Math.Abs(reportedMs - targetMs) <= ToleranceMs;
    }

    public static long Milliseconds(double seconds) =>
        (long)Math.Round(Math.Max(0, seconds) * 1000.0, MidpointRounding.AwayFromZero);
}
