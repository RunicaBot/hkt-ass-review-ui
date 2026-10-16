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

    void SetRate(double rate);

    /// <summary>
    /// Applies a seek that was requested before the media could accept one.
    /// </summary>
    void Pump()
    {
    }
}
