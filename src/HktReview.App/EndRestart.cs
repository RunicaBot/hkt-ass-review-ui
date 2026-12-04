namespace HktReview.App;

/// <summary>
/// After LibVLC raises EndReached the player is stopped. Seek, pause, and
/// play on that instance are ignored, and a skip-seek must not treat the dead
/// clock as already parked on the target. The next click or Play stops and
/// opens the same file again, then seeks once the new playback is seekable.
/// </summary>
public sealed class EndRestart
{
    private readonly object _gate = new();
    private bool _ended;
    private bool _restarting;
    private double? _pending;
    private bool _resume;

    public bool Ended
    {
        get
        {
            lock (_gate)
            {
                return _ended;
            }
        }
    }

    public bool Restarting
    {
        get
        {
            lock (_gate)
            {
                return _restarting;
            }
        }
    }

    public double? PendingSeek
    {
        get
        {
            lock (_gate)
            {
                return _pending;
            }
        }
    }

    public void MarkEnded()
    {
        lock (_gate)
        {
            _ended = true;
            _restarting = false;
            _pending = null;
            _resume = false;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _ended = false;
            _restarting = false;
            _pending = null;
            _resume = false;
        }
    }

    /// <summary>
    /// Returns true when the caller must stop and play the media. A click
    /// while ended stays paused. A later click only moves the pending target.
    /// </summary>
    public bool Seek(double seconds, bool playing)
    {
        lock (_gate)
        {
            if (!_ended && !_restarting)
            {
                return false;
            }

            _pending = seconds;
            if (!_restarting)
            {
                _resume = false;
                _restarting = true;
                return true;
            }

            if (!playing)
            {
                _resume = false;
            }

            return false;
        }
    }

    /// <summary>
    /// A pause that arrives while the file is opening again lands paused
    /// once the seek is applied.
    /// </summary>
    public void HoldPaused()
    {
        lock (_gate)
        {
            if (_restarting)
            {
                _resume = false;
            }
        }
    }

    /// <summary>
    /// Returns true when the caller must stop and play the media. Play starts
    /// from a click that is already pending, or from <paramref name="pausedSeekTarget"/>.
    /// </summary>
    public bool Play(double? pausedSeekTarget)
    {
        lock (_gate)
        {
            if (!_ended && !_restarting)
            {
                return false;
            }

            if (_pending is null && pausedSeekTarget is double target)
            {
                _pending = target;
            }

            _resume = true;
            var start = !_restarting;
            _restarting = true;
            return start;
        }
    }

    /// <summary>
    /// Skip-seek is only valid on a live player whose seek already landed.
    /// </summary>
    public bool SkipSeek(long? lastAppliedMs, long reportedMs, long targetMs)
    {
        lock (_gate)
        {
            if (_ended || _restarting)
            {
                return false;
            }
        }

        return ResumeSeek.AlreadyThere(lastAppliedMs, reportedMs, targetMs);
    }

    /// <summary>
    /// Once the restarted player can seek, hand back the target and clear the
    /// ended state. With no target, playback is already starting and this
    /// completes immediately.
    /// </summary>
    public RestartReady Poll(bool seekable)
    {
        lock (_gate)
        {
            if (!_restarting)
            {
                return default;
            }

            if (_pending is double seconds)
            {
                if (!seekable)
                {
                    return default;
                }

                var resume = _resume;
                ClearRunning();
                return new RestartReady(true, seconds, resume);
            }

            var play = _resume;
            ClearRunning();
            return new RestartReady(true, null, play);
        }
    }

    private void ClearRunning()
    {
        _ended = false;
        _restarting = false;
        _pending = null;
        _resume = false;
    }
}

public readonly record struct RestartReady(bool Completed, double? SeekSeconds, bool Resume);
