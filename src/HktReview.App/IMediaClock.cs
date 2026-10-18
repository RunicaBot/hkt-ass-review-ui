namespace HktReview.App;

public interface IMediaClock
{
    bool IsAvailable { get; }

    string? Error { get; }

    bool IsPlaying { get; }

    double PositionSeconds { get; }

    double DurationSeconds { get; }

    void Open(string path);

    void Play();

    void Pause();

    void Seek(double seconds);

    /// <summary>
    /// The timestamp of a seek issued while paused, until play flushes it.
    /// LibVLC does not flush audio for a paused seek, so resume must seek again.
    /// </summary>
    double? PausedSeekTarget => null;

    void SetRate(double rate);

    /// <summary>
    /// Applies a seek that was requested before the media could accept one.
    /// </summary>
    void Pump()
    {
    }
}
