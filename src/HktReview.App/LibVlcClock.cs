using System.Globalization;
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
    private long _lastMediaTime = -1;
    private float _lastPosition;
    private long _lastClockLogAt;
    private long _lastLoggedMediaTime = long.MinValue;
    private float _lastBufferLogged = -100;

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
            _libvlc = new LibVLC(VlcLaunchOptions.Create(hardware, PlayerTrace.VerboseLaunch));
            _libvlc.Log += OnLibVlcLog;
            Player = new MediaPlayer(_libvlc)
            {
                EnableKeyInput = false,
                EnableMouseInput = false,
            };
            Player.Playing += OnPlaying;
            Player.Paused += OnPaused;
            Player.Buffering += OnBuffering;
            Player.EncounteredError += OnEncounteredError;
            Player.EndReached += OnEndReached;
            Player.TimeChanged += OnTimeChanged;
            Player.PositionChanged += OnPositionChanged;
            Player.SeekableChanged += OnSeekableChanged;
            Player.Vout += OnVout;
            Player.LengthChanged += OnLengthChanged;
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
        PlayerTrace.Write("player", "open " + path);
        Player.Play(_media);
        Player.SetRate((float)_rate);
    }

    public void Play()
    {
        PlayerTrace.Write("player", "play");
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

    public void Pause()
    {
        PlayerTrace.Write("player", "pause");
        Player?.SetPause(true);
    }

    public void Seek(double seconds)
    {
        if (Player is null)
        {
            return;
        }

        var target = Milliseconds(seconds);
        // A second seek that arrives while the first is still inside LibVLC is kept
        // as one pending target. Applying both nests pause/resume and the clock jumps.
        if (_seeking)
        {
            _pendingSeconds = seconds;
            PlayerTrace.Write("player", FormattableString.Invariant($"seek deferred target_ms={target} reason=busy"));
            return;
        }

        // Time set before the media is seekable is ignored by LibVLC, or applied
        // later against a clock that has already moved on.
        if (!ReadyToSeek())
        {
            _pendingSeconds = seconds;
            PlayerTrace.Write("player", FormattableString.Invariant($"seek deferred target_ms={target} reason=not-ready"));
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
        var target = Milliseconds(seconds);
        PlayerTrace.Write("player", FormattableString.Invariant($"seek apply target_ms={target} resume={resume}"));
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

            Player.SeekTo(TimeSpan.FromMilliseconds(target));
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
        PlayerTrace.Write("player", FormattableString.Invariant($"rate {rate:0.###}"));
        Player?.SetRate((float)rate);
    }

    public void Dispose()
    {
        if (_libvlc is not null)
        {
            _libvlc.Log -= OnLibVlcLog;
        }

        if (Player is not null)
        {
            Player.Playing -= OnPlaying;
            Player.Paused -= OnPaused;
            Player.Buffering -= OnBuffering;
            Player.EncounteredError -= OnEncounteredError;
            Player.EndReached -= OnEndReached;
            Player.TimeChanged -= OnTimeChanged;
            Player.PositionChanged -= OnPositionChanged;
            Player.SeekableChanged -= OnSeekableChanged;
            Player.Vout -= OnVout;
            Player.LengthChanged -= OnLengthChanged;
        }

        Player?.Dispose();
        _media?.Dispose();
        _libvlc?.Dispose();
    }

    private void OnLibVlcLog(object? sender, LogEventArgs e)
    {
        if (!PlayerTrace.Enabled)
        {
            return;
        }

        PlayerTrace.Write("libvlc", $"{e.Level} {e.Module}: {e.Message}");
    }

    private void OnPlaying(object? sender, EventArgs e) => PlayerTrace.Write("vlc", "playing");

    private void OnPaused(object? sender, EventArgs e) => PlayerTrace.Write("vlc", "paused");

    private void OnEncounteredError(object? sender, EventArgs e) => PlayerTrace.Write("vlc", "encountered error");

    private void OnEndReached(object? sender, EventArgs e) => PlayerTrace.Write("vlc", "end reached");

    private void OnBuffering(object? sender, MediaPlayerBufferingEventArgs e)
    {
        if (!PlayerTrace.Enabled)
        {
            return;
        }

        var cache = e.Cache;
        if (Math.Abs(cache - _lastBufferLogged) < 5f && cache is not 0f and not 100f)
        {
            return;
        }

        _lastBufferLogged = cache;
        PlayerTrace.Write("vlc", FormattableString.Invariant($"buffering {cache:0.#}"));
    }

    private void OnTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs e)
    {
        _lastMediaTime = e.Time;
        SampleClock("time");
    }

    private void OnPositionChanged(object? sender, MediaPlayerPositionChangedEventArgs e)
    {
        _lastPosition = e.Position;
        SampleClock("position");
    }

    private void OnSeekableChanged(object? sender, MediaPlayerSeekableChangedEventArgs e) =>
        PlayerTrace.Write("vlc", "seekable " + e.Seekable);

    private void OnVout(object? sender, MediaPlayerVoutEventArgs e) =>
        PlayerTrace.Write("vlc", "vout " + e.Count);

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e) =>
        PlayerTrace.Write("vlc", "length_ms " + e.Length);

    private void SampleClock(string via)
    {
        if (!PlayerTrace.Enabled)
        {
            return;
        }

        var now = Environment.TickCount64;
        var jump = _lastLoggedMediaTime != long.MinValue && Math.Abs(_lastMediaTime - _lastLoggedMediaTime) >= 1000;
        if (!jump && now - _lastClockLogAt < 500)
        {
            return;
        }

        _lastClockLogAt = now;
        _lastLoggedMediaTime = _lastMediaTime;
        PlayerTrace.Write(
            "vlc",
            FormattableString.Invariant($"clock time_ms={_lastMediaTime} position={_lastPosition:0.000} via={via}"));
    }
}
