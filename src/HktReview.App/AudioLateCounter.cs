namespace HktReview.App;

/// <summary>
/// Counts LibVLC audio warnings that match the stutter seen with Pulse:
/// <c>way too late</c> and <c>flushing buffers</c>. One log line counts once.
/// </summary>
public sealed class AudioLateCounter
{
    private int _count;

    public int Count => _count;

    public int Observe(string? message)
    {
        if (!IsWarning(message))
        {
            return 0;
        }

        return Interlocked.Increment(ref _count);
    }

    public static bool IsWarning(string? message) =>
        message is not null
        && (message.Contains("flushing buffers", StringComparison.OrdinalIgnoreCase)
            || message.Contains("way too late", StringComparison.OrdinalIgnoreCase));
}
