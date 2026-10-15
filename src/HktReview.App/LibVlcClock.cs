using LibVLCSharp.Shared;

namespace HktReview.App;

public sealed class LibVlcClock : IMediaClock, IDisposable
{
    private readonly LibVLC? _libvlc;
    private Media? _media;
    private double _rate = 1;

    public LibVlcClock()
    {
        try
        {
            var plugins = "/usr/lib/x86_64-linux-gnu/vlc/plugins";
            if (Directory.Exists(plugins)
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VLC_PLUGIN_PATH")))
            {
                Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", plugins);
            }

            Core.Initialize();
            _libvlc = new LibVLC("--no-video-title-show", "--no-sub-autodetect-file");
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
        Player.Play(_media);
        Player.SetRate((float)_rate);
    }

    public void Play()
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

    public void Pause() => Player?.SetPause(true);

    public void Seek(double seconds)
    {
        if (Player is null)
        {
            return;
        }

        Player.Time = (long)Math.Round(Math.Max(0, seconds) * 1000, MidpointRounding.AwayFromZero);
    }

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
