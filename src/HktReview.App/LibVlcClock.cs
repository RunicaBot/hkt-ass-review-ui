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
    private long? _lastAppliedMs;
    private bool _seeking;
    private readonly AudioLateCounter _audioLate = new();
    private int _audioSummaryWritten;
    private long _lastMediaTime = -1;
    private float _lastPosition;
    private long _lastClockLogAt;
    private long _lastLoggedMediaTime = long.MinValue;
    private float _lastBufferLogged = -100;
    private readonly bool _warmupEnabled;
    private readonly PlaybackWarmup _warmup = new();
    private readonly object _warmupGate = new();
    private Timer? _warmupTimer;
    private int _warmupGen;
    private int _finishedGen = -1;
    private int _disposed;
    private readonly EndRestart _end = new();
    private string? _openedPath;

    public LibVlcClock()
    {
        var hardware = Environment.GetEnvironmentVariable(VlcLaunchOptions.HardwareDecodeVariable);
        _hardwareOption = VlcLaunchOptions.HardwareArgument(hardware);
        _warmupEnabled = !PlaybackWarmup.IsDisabled(
            Environment.GetCommandLineArgs(),
            Environment.GetEnvironmentVariable(PlaybackWarmup.Variable));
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
            var launch = VlcLaunchOptions.Resolve(
                Environment.GetCommandLineArgs(),
                hardware,
                Environment.GetEnvironmentVariable(VlcLaunchOptions.AudioOutputVariable),
                Environment.GetEnvironmentVariable(VlcLaunchOptions.AudioDeviceVariable),
                Environment.GetEnvironmentVariable(VlcLaunchOptions.ExtraArgsVariable));
            var vlcArgs = VlcLaunchOptions.Create(
                launch.Hardware,
                PlayerTrace.VerboseLaunch,
                launch.AudioOutput,
                launch.AudioDevice,
                launch.ExtraArgs);
            PlayerTrace.Write("app", "aout " + VlcLaunchOptions.ChosenAudioOutput(launch.AudioOutput));
            PlayerTrace.Write("app", VlcLaunchOptions.LastArgLine ?? "vlc-args");
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
            _libvlc = new LibVLC(vlcArgs);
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

    public bool IsPlaying
    {
        get
        {
            if (Player?.IsPlaying != true)
            {
                return false;
            }

            // Video is already running, muted, during the open hold. Report
            // not-playing so Play still starts the sound immediately.
            lock (_warmupGate)
            {
                return !_warmup.Active;
            }
        }
    }

    public double? PausedSeekTarget => _pausedSeekTarget;

    public double PositionSeconds => Player is null || Player.Time < 0 ? 0 : Player.Time / 1000.0;

    public double DurationSeconds => Player is null || Player.Length <= 0 ? 0 : Player.Length / 1000.0;

    public void Open(string path)
    {
        if (Player is null || _libvlc is null)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _warmupGen);
        _warmupTimer?.Dispose();
        _warmupTimer = null;
        _pausedSeekTarget = null;
        _pendingSeconds = null;
        _lastAppliedMs = null;
        _end.Reset();
        _openedPath = path;
        _media?.Dispose();
        _media = new Media(_libvlc, path, FromType.FromPath);
        _media.AddOption(":" + _hardwareOption.TrimStart('-'));
        PlayerTrace.Write("player", "open " + path);
        if (!_warmupEnabled)
        {
            lock (_warmupGate)
            {
                _warmup.Finish();
            }

            Player.Mute = false;
            Player.Play(_media);
            Player.SetRate((float)_rate);
            return;
        }

        // Muting, not pausing. A pause here makes libmp4 seek on resume
        // (about a second of preroll) and the playhead jumps. The picture
        // runs; audio is unmuted after the first frame and a full buffer
        // have settled. A later seek is not held.
        lock (_warmupGate)
        {
            _warmup.Begin(Environment.TickCount64);
        }

        Player.Mute = true;
        PlayerTrace.Write("app", FormattableString.Invariant($"warmup start settle_ms={PlaybackWarmup.SettleMs}"));
        Player.Play(_media);
        Player.SetRate((float)_rate);
        var captured = generation;
        _warmupTimer = new Timer(_ => OnWarmupTick(captured), null, 50, 50);
    }

    public void Play()
    {
        PlayerTrace.Write("player", "play");
        if (Player is null)
        {
            return;
        }

        if (_end.Ended || _end.Restarting)
        {
            // Play/Seek on an ended player are ignored. Open the file again
            // and seek once it is seekable. This is not the open warm-up.
            var start = _end.Play(_pausedSeekTarget ?? _pendingSeconds);
            LogRestart();
            if (start)
            {
                BeginRestart();
            }

            return;
        }

        var generation = Volatile.Read(ref _warmupGen);
        PlaybackWarmup.Decision decision;
        lock (_warmupGate)
        {
            decision = _warmup.PlayNow();
        }

        if (decision.Step == WarmupStep.Release)
        {
            // The press is not queued behind the settle. Unmute now.
            FinishWarmup(generation, decision.Reason);
        }

        // The paused seek already moved the demuxer. Seeking to that same
        // timestamp again on unpause starts another preroll. Unpause only.
        // A seek that never landed is still applied here. An ended player
        // never counts as already there: that seek was ignored.
        if (ReadyToSeek() && (_pausedSeekTarget ?? _pendingSeconds) is double target)
        {
            var targetMs = ResumeSeek.Milliseconds(target);
            var reported = Player.Time < 0 ? -1 : Player.Time;
            if (_end.SkipSeek(_lastAppliedMs, reported, targetMs))
            {
                _pausedSeekTarget = null;
                if (_pendingSeconds is double pending && ResumeSeek.Milliseconds(pending) != targetMs)
                {
                    _pendingSeconds = null;
                    Apply(pending, resume: true);
                    return;
                }

                _pendingSeconds = null;
                PlayerTrace.Write("player", FormattableString.Invariant($"resume target_ms={targetMs} skip-seek"));
                Unpause();
                return;
            }

            _pausedSeekTarget = null;
            _pendingSeconds = null;
            Apply(target, resume: true);
            return;
        }

        Unpause();
    }

    private void Unpause()
    {
        if (Player is null)
        {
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
        _end.HoldPaused();
        var generation = Volatile.Read(ref _warmupGen);
        PlaybackWarmup.Decision decision;
        lock (_warmupGate)
        {
            decision = _warmup.Cancel();
        }

        if (decision.Step == WarmupStep.Release)
        {
            FinishWarmup(generation, decision.Reason);
            return;
        }

        Player?.SetPause(true);
    }

    public void Seek(double seconds)
    {
        if (Player is null)
        {
            return;
        }

        if (_end.Ended || _end.Restarting)
        {
            // A click while ended lands on the line and stays paused, the same
            // as a click while paused. The seek is applied after the restart
            // is seekable, not on the stopped player.
            var start = _end.Seek(seconds, Player.IsPlaying);
            LogRestart();
            if (start)
            {
                BeginRestart();
            }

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

        var resume = Player.IsPlaying == true;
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
            _lastAppliedMs = target;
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
        if (CompleteRestart())
        {
            return;
        }

        if (_pendingSeconds is not double pending || _seeking || !ReadyToSeek())
        {
            return;
        }

        _pendingSeconds = null;
        Seek(pending);
    }

    private void LogRestart()
    {
        if (_end.PendingSeek is double seconds)
        {
            PlayerTrace.Write(
                "player",
                FormattableString.Invariant($"restart-after-end target_ms={Milliseconds(seconds)}"));
            return;
        }

        PlayerTrace.Write("player", "restart-after-end");
    }

    /// <summary>
    /// Stop and play the same file. LibVLC ignores Play and Seek after
    /// EndReached, and Stop from that callback deadlocks, so this runs on the
    /// next click or Play. The open warm-up is not started and audio is not muted.
    /// </summary>
    private void BeginRestart()
    {
        if (Player is null)
        {
            return;
        }

        AbandonWarmup();
        _pendingSeconds = null;
        Player.Stop();
        // Re-assign the media. Play on the association that already ended is ignored.
        if (_media is not null)
        {
            Player.Media = null;
        }

        var started = _media is not null && Player.Play(_media);
        if (!started && _libvlc is not null && _openedPath is not null)
        {
            _media?.Dispose();
            _media = new Media(_libvlc, _openedPath, FromType.FromPath);
            _media.AddOption(":" + _hardwareOption.TrimStart('-'));
            Player.Play(_media);
        }

        Player.Mute = false;
        Player.SetRate((float)_rate);
        CompleteRestart();
    }

    private void AbandonWarmup()
    {
        var generation = Volatile.Read(ref _warmupGen);
        lock (_warmupGate)
        {
            _warmup.Finish();
        }

        _warmupTimer?.Dispose();
        _warmupTimer = null;
        ClaimFinish(generation);
        if (Player is not null)
        {
            Player.Mute = false;
        }
    }

    /// <summary>
    /// Returns true when a restart is still in progress, so a normal pending
    /// seek is left alone until the restarted player can take the target.
    /// </summary>
    private bool CompleteRestart()
    {
        if (!_end.Restarting || Player is null)
        {
            return false;
        }

        var ready = _end.Poll(ReadyToSeek());
        if (!ready.Completed)
        {
            return true;
        }

        if (ready.SeekSeconds is not double seconds)
        {
            return false;
        }

        // The seek on the stopped player never happened. Do not skip it.
        _lastAppliedMs = null;
        if (!ready.Resume && Player.IsPlaying)
        {
            Player.SetPause(true);
        }

        if (!ready.Resume)
        {
            _pausedSeekTarget = seconds;
        }

        Apply(seconds, ready.Resume);
        return false;
    }

    private bool ReadyToSeek() => Player is { IsSeekable: true, Length: > 0 };

    private static long Milliseconds(double seconds) => ResumeSeek.Milliseconds(seconds);

    public void SetRate(double rate)
    {
        _rate = rate;
        PlayerTrace.Write("player", FormattableString.Invariant($"rate {rate:0.###}"));
        Player?.SetRate((float)rate);
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _disposed, 1);
        Interlocked.Increment(ref _warmupGen);
        _warmupTimer?.Dispose();
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        WriteAudioLateSummary();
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

        var message = e.Message ?? "";
        PlayerTrace.Write("libvlc", $"{e.Level} {e.Module}: {message}");
        var count = _audioLate.Observe(message);
        if (count > 0)
        {
            PlayerTrace.Write("app", FormattableString.Invariant($"audio late #{count} {message.Replace('\n', ' ')}"));
        }
    }

    private void OnProcessExit(object? sender, EventArgs e) => WriteAudioLateSummary();

    private void WriteAudioLateSummary()
    {
        if (Interlocked.Exchange(ref _audioSummaryWritten, 1) == 1)
        {
            return;
        }

        PlayerTrace.Write("app", FormattableString.Invariant($"audio late summary count={_audioLate.Count}"));
    }

    private void OnPlaying(object? sender, EventArgs e) => PlayerTrace.Write("vlc", "playing");

    private void OnPaused(object? sender, EventArgs e) => PlayerTrace.Write("vlc", "paused");

    private void OnEncounteredError(object? sender, EventArgs e) => PlayerTrace.Write("vlc", "encountered error");

    private void OnEndReached(object? sender, EventArgs e)
    {
        // Do not Stop here. LibVLC deadlocks if Stop runs on this callback.
        // The next Seek or Play restarts the media on the UI thread.
        _end.MarkEnded();
        _lastAppliedMs = null;
        _pausedSeekTarget = null;
        PlayerTrace.Write("player", "ended");
        PlayerTrace.Write("vlc", "end reached");
    }

    private void OnBuffering(object? sender, MediaPlayerBufferingEventArgs e)
    {
        lock (_warmupGate)
        {
            _warmup.ObserveBuffer(e.Cache, Environment.TickCount64);
        }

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

    private void OnVout(object? sender, MediaPlayerVoutEventArgs e)
    {
        if (e.Count > 0)
        {
            lock (_warmupGate)
            {
                _warmup.ObserveFrame(Environment.TickCount64);
            }
        }

        PlayerTrace.Write("vlc", "vout " + e.Count);
    }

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

    private void OnWarmupTick(int generation)
    {
        if (generation != Volatile.Read(ref _warmupGen) || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        var now = Environment.TickCount64;
        PlaybackWarmup.Decision decision;
        lock (_warmupGate)
        {
            if (generation != _warmupGen || !_warmup.Active)
            {
                return;
            }

            decision = _warmup.Poll(now);
        }

        if (decision.Step == WarmupStep.Wait && Player is not null && Volatile.Read(ref _finishedGen) != generation)
        {
            // Mute before the audio output exists is ignored. Keep applying it
            // until the hold ends.
            Player.Mute = true;
            if (Volatile.Read(ref _finishedGen) == generation)
            {
                Player.Mute = false;
            }
        }

        if (decision.Step == WarmupStep.Release)
        {
            FinishWarmup(generation, decision.Reason);
        }
    }


    private void FinishWarmup(int generation, string reason)
    {
        if (!ClaimFinish(generation))
        {
            return;
        }

        _warmupTimer?.Dispose();
        lock (_warmupGate)
        {
            _warmup.Finish();
        }

        var playing = reason != "pause";
        var elapsed = Math.Max(0, Environment.TickCount64 - _warmup.StartedAt);
        if (Player is not null)
        {
            Player.Mute = false;
            if (!playing)
            {
                Player.SetPause(true);
            }
        }

        PlayerTrace.Write(
            "app",
            FormattableString.Invariant(
                $"warmup end reason={reason} frame={(_warmup.FrameReady ? 1 : 0)} buffer={(_warmup.BufferReady ? 100 : 0)} settle_ms={PlaybackWarmup.SettleMs} elapsed_ms={elapsed}"));
    }

    private bool ClaimFinish(int generation)
    {
        while (true)
        {
            if (generation != Volatile.Read(ref _warmupGen) || Volatile.Read(ref _disposed) == 1)
            {
                return false;
            }

            var finished = Volatile.Read(ref _finishedGen);
            if (finished == generation)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _finishedGen, generation, finished) == finished)
            {
                return generation == Volatile.Read(ref _warmupGen) && Volatile.Read(ref _disposed) == 0;
            }
        }
    }
}
