using System.Threading.Channels;

namespace HktReview.IO;

/// <summary>
/// One background consumer for review-file writes. Appends stay in enqueue order.
/// A second full rewrite of the same path replaces the one still waiting, so a burst
/// of edits does not rewrite that file once per click.
/// </summary>
public sealed class ReviewWriteQueue : IDisposable
{
    private readonly Channel<IWork> _channel = Channel.CreateUnbounded<IWork>(new UnboundedChannelOptions
    {
        SingleReader = true,
    });

    private readonly object _gate = new();
    private readonly Dictionary<string, RewriteWork> _pending = new(StringComparer.Ordinal);
    private readonly Task _worker;
    private int _hold;
    private Exception? _failure;
    private int _appended;
    private int _rewritten;
    private int _disposed;

    public ReviewWriteQueue()
    {
        _worker = Task.Run(Consume);
    }

    public int AppendedLines => Volatile.Read(ref _appended);

    public int RewrittenFiles => Volatile.Read(ref _rewritten);

    public event Action<string>? Failed;

    public void HoldWrites() => Interlocked.Exchange(ref _hold, 1);

    public void ReleaseWrites() => Interlocked.Exchange(ref _hold, 0);

    public void AppendLine(string path, string jsonLine)
    {
        Write(new AppendWork(path, jsonLine));
    }

    public void Rewrite(string path, IReadOnlyList<string> jsonLines)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var line in jsonLines)
        {
            builder.Append(line);
            builder.Append('\n');
        }

        lock (_gate)
        {
            if (_pending.TryGetValue(path, out var existing))
            {
                existing.Contents = builder.ToString();
                return;
            }

            var work = new RewriteWork(path, builder.ToString());
            _pending[path] = work;
            Write(work);
        }
    }

    /// <summary>Blocks until every write queued so far has finished. Throws the last write error.</summary>
    public void Flush()
    {
        var done = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Write(new FlushWork(done));
        var error = done.Task.GetAwaiter().GetResult();
        if (error is not null)
        {
            throw error;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        ReleaseWrites();
        _channel.Writer.TryComplete();
        _worker.Wait(TimeSpan.FromSeconds(5));
    }

    private void Write(IWork work)
    {
        if (!_channel.Writer.TryWrite(work))
        {
            throw new ObjectDisposedException(nameof(ReviewWriteQueue));
        }
    }

    private void Consume()
    {
        foreach (var work in _channel.Reader.ReadAllAsync().ToBlockingEnumerable())
        {
            while (Volatile.Read(ref _hold) == 1)
            {
                Thread.Sleep(1);
            }

            try
            {
                switch (work)
                {
                    case AppendWork append:
                        JsonlLog.AppendRaw(append.Path, append.Line);
                        Interlocked.Increment(ref _appended);
                        break;
                    case RewriteWork rewrite:
                        string contents;
                        lock (_gate)
                        {
                            contents = rewrite.Contents;
                            if (_pending.TryGetValue(rewrite.Path, out var current) && ReferenceEquals(current, rewrite))
                            {
                                _pending.Remove(rewrite.Path);
                            }
                        }

                        JsonlLog.ReplaceText(rewrite.Path, contents);
                        Interlocked.Increment(ref _rewritten);
                        break;
                    case FlushWork flush:
                        var error = _failure;
                        _failure = null;
                        flush.Done.TrySetResult(error);
                        break;
                }
            }
            catch (Exception ex)
            {
                _failure = ex;
                try
                {
                    Failed?.Invoke("Review file was not written. " + ex.Message);
                }
                catch (Exception handler)
                {
                    _failure = handler;
                }
            }
        }
    }

    private interface IWork;

    private sealed record AppendWork(string Path, string Line) : IWork;

    private sealed class RewriteWork(string path, string contents) : IWork
    {
        public string Path { get; } = path;

        public string Contents { get; set; } = contents;
    }

    private sealed record FlushWork(TaskCompletionSource<Exception?> Done) : IWork;
}
