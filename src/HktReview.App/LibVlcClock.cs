using LibVLCSharp.Shared;

namespace HktReview.App;

public sealed class LibVlcClock : IMediaClock, IDisposable
{
    private readonly LibVLC? _libvlc;
    private Media? _media;
    private readonly string _hardwareOption;
    private double _rate = 1;
    private double? _pendingSeconds;
    private double? _pausedSeekTarget;
    private bool _seeking;

    public LibVlcClock()
    {
        var hardware = Environment.GetEnvironmentVariable(VlcLaunchOptions.HardwareDecodeVariable);
        _hardwareOption = VlcLaunchOptions.HardwareArgument(hardware);
        try
        {
            var plugins = "/usr/lib/x86_64-linux-gnu/vlc/plugins";
            if (Directory.Exists(plugins)
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VLC_PLUGIN_PATH")))
            {
                Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", plugins);
            }

            VlcLaunchOptions.QuietNativeLogs();
            Core.Initialize();
            _libvlc = new LibVLC(VlcLaunchOptions.Create(hardware));
            Player = new MediaPlayer(_libvlc)
            {
                EnableKeyInput = false,
                EnableMouseInput = false,
            };
            IsAvailable = true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            IsAvailable = false;
        }
    }

    public MediaPlayer? Player { get; }

    public bool IsAvailable { get; }

    public string? Error { get; }

    public bool IsPlaying => Player?.IsPlaying == true;

    public double? PausedSeekTarget => _pausedSeekTarget;

    public double PositionSeconds => Player is null || Player.Time < 0 ? 0 : Player.Time / 1000.0;

    public double DurationSeconds => Player is null || Player.Length <= 0 ? 0 : Player.Length / 1000.0;

    public void Open(string path)
    {
        if (Player is null || _libvlc is null)
        {
            return;
        }

        _media?.Dispose();
        _media = new Media(_libvlc, path, FromType.FromPath);
        _media.AddOption(":" + _hardwareOption.TrimStart('-'));
        Player.Play(_media);
        Player.SetRate((float)_rate);
    }

    public void Play()
    {
        if (Player is null)
        {
            return;
        }

        // A seek while paused updates the picture but leaves the audio output
        // holding samples from before the seek. Unpausing then plays those,
        // underruns, and jumps until a later seek flushes the output.
        // Re-issue that seek in the same turn as the unpause.
        if (ReadyToSeek() && (_pausedSeekTarget ?? _pendingSeconds) is double target)
        {
            _pausedSeekTarget = null;
            _pendingSeconds = null;
            Apply(target, resume: true);
            return;
        }

        if (!Player.Play())
        {
            Player.SetPause(false);
        }
    }

    public void Pause() => Player?.SetPause(true);

    public void Seek(double seconds)
    {
        if (Player is null)
        {
            return;
        }

        // A second seek that arrives while the first is still inside LibVLC is kept
        // as one pending target. Applying both nests pause/resume and the clock jumps.
        if (_seeking)
        {
            _pendingSeconds = seconds;
            return;
        }

        // Time set before the media is seekable is ignored by LibVLC, or applied
        // later against a clock that has already moved on.
        if (!ReadyToSeek())
        {
            _pendingSeconds = seconds;
            return;
        }

        var resume = Player.IsPlaying;
        if (!resume)
        {
            _pausedSeekTarget = seconds;
        }

        Apply(seconds, resume);
    }

    private void Apply(double seconds, bool resume)
    {
        if (Player is null)
        {
            return;
        }

        _seeking = true;
        try
        {
            // Setting Time while playing seeks asynchronously. The clock keeps
            // running and the picture then stutters forward until another seek
            // lands. Pause, one absolute seek, then resume.
            if (resume)
            {
                _pausedSeekTarget = null;
                Player.SetPause(true);
            }

            Player.SeekTo(TimeSpan.FromMilliseconds(Milliseconds(seconds)));
            Player.SetRate((float)_rate);
            if (resume)
            {
                Player.SetPause(false);
            }
        }
        finally
        {
            _seeking = false;
        }
    }

    public void Pump()
    {
        if (_pendingSeconds is not double pending || _seeking || !ReadyToSeek())
        {
            return;
        }

        _pendingSeconds = null;
        Seek(pending);
    }

    private bool ReadyToSeek() => Player is { IsSeekable: true, Length: > 0 };

    private static long Milliseconds(double seconds) =>
        (long)Math.Round(Math.Max(0, seconds) * 1000.0, MidpointRounding.AwayFromZero);

    public void SetRate(double rate)
    {
        _rate = rate;
        Player?.SetRate((float)rate);
    }

    public void Dispose()
    {
        Player?.Dispose();
        _media?.Dispose();
        _libvlc?.Dispose();
    }
}
