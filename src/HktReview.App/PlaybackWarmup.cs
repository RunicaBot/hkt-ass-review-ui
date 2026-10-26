namespace HktReview.App;

/// <summary>
/// Holds the first open of a file until a picture is up and the buffer is full,
/// then for a short settle, before audio is allowed to run. A seek does not
/// enter this path: only <see cref="Begin"/> starts a hold. Play during the
/// hold releases it immediately.
/// </summary>
public sealed class PlaybackWarmup
{
    public const int SettleMs = 400;

    public const int BufferGraceMs = 400;

    public const int GiveUpMs = 2000;

    public const string Variable = "HKT_REVIEW_NO_WARMUP";

    private bool _sawBuffer;
    private long _frameAt = -1;
    private long _readyAt = -1;

    public bool Active { get; private set; }

    public bool FrameReady { get; private set; }

    public bool BufferReady { get; private set; }

    public long StartedAt { get; private set; }

    public static bool IsDisabled(IEnumerable<string> args, string? environment)
    {
        bool? flag = null;
        foreach (var arg in args)
        {
            var parsed = Flag(arg);
            if (parsed is not null)
            {
                flag = parsed;
            }
        }

        return flag ?? EnvDisables(environment);
    }

    public static string[] Strip(IReadOnlyList<string> args)
    {
        var kept = new List<string>(args.Count);
        foreach (var arg in args)
        {
            if (Flag(arg) is null)
            {
                kept.Add(arg);
            }
        }

        return kept.ToArray();
    }

    public void Begin(long nowMs)
    {
        Active = true;
        FrameReady = false;
        BufferReady = false;
        _sawBuffer = false;
        StartedAt = nowMs;
        _frameAt = -1;
        _readyAt = -1;
    }

    public void Finish() => Active = false;

    public void ObserveFrame(long nowMs)
    {
        if (!Active || FrameReady)
        {
            return;
        }

        FrameReady = true;
        _frameAt = nowMs;
        NoteReady(nowMs);
    }

    public void ObserveBuffer(float cache, long nowMs)
    {
        if (!Active)
        {
            return;
        }

        _sawBuffer = true;
        if (cache >= 100f)
        {
            BufferReady = true;
            NoteReady(nowMs);
        }
    }

    public Decision Poll(long nowMs)
    {
        if (!Active)
        {
            return Decision.Waiting;
        }

        if (_readyAt < 0 && IsReady(nowMs))
        {
            _readyAt = nowMs;
        }

        if (_readyAt >= 0 && nowMs - _readyAt >= SettleMs)
        {
            Active = false;
            return new Decision(WarmupStep.Release, "ready");
        }

        if (nowMs - StartedAt >= GiveUpMs)
        {
            Active = false;
            return new Decision(WarmupStep.Release, "timeout");
        }

        return Decision.Waiting;
    }

    /// <summary>Play was pressed. Do not keep the caller waiting for the settle.</summary>
    public Decision PlayNow()
    {
        if (!Active)
        {
            return Decision.Waiting;
        }

        Active = false;
        return new Decision(WarmupStep.Release, "play");
    }

    public Decision Cancel()
    {
        if (!Active)
        {
            return Decision.Waiting;
        }

        Active = false;
        return new Decision(WarmupStep.Release, "pause");
    }

    private void NoteReady(long nowMs)
    {
        if (_readyAt < 0 && IsReady(nowMs))
        {
            _readyAt = nowMs;
        }
    }

    private bool IsReady(long nowMs)
    {
        if (!FrameReady)
        {
            return false;
        }

        if (BufferReady)
        {
            return true;
        }

        // A local file often never emits a buffering event. Don't wait forever
        // for one, but do leave a gap so a late "buffering 0" can still count.
        return !_sawBuffer && _frameAt >= 0 && nowMs - _frameAt >= BufferGraceMs;
    }

    private static bool EnvDisables(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Trim().ToLowerInvariant() is "1" or "true" or "on" or "yes";
    }

    private static bool? Flag(string arg)
    {
        if (arg.Equals("--no-warmup", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        const string prefix = "--no-warmup=";
        if (!arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var value = arg[prefix.Length..].Trim().ToLowerInvariant();
        if (value is "0" or "false" or "off" or "no")
        {
            return false;
        }

        return true;
    }

    public readonly record struct Decision(WarmupStep Step, string Reason)
    {
        public static Decision Waiting { get; } = new(WarmupStep.Wait, "");
    }
}

public enum WarmupStep
{
    Wait,
    Release,
}
