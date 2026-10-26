using System.Globalization;
using System.Text;
using HktReview.IO;

namespace HktReview.App;

/// <summary>
/// Rotating player log at <c>review/player_trace.log</c>. Lines written before
/// a show folder is open are kept and flushed into that file.
/// </summary>
public sealed class PlayerTraceLog : IDisposable
{
    private readonly object _gate = new();
    private readonly bool _mirrorConsole;
    private readonly int _maxBytes;
    private readonly List<string> _pending = [];
    private string? _directory;
    private bool _ioFailed;

    public PlayerTraceLog(bool mirrorConsole = false, int maxBytes = 2 * 1024 * 1024)
    {
        _mirrorConsole = mirrorConsole;
        _maxBytes = Math.Max(256, maxBytes);
    }

    public void SetDirectory(string showDirectory)
    {
        lock (_gate)
        {
            _directory = showDirectory;
            if (_pending.Count == 0)
            {
                return;
            }

            var buffered = _pending.ToArray();
            _pending.Clear();
            foreach (var line in buffered)
            {
                Append(line);
            }
        }
    }

    public void Write(string source, string message)
    {
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} {source} {message}\n");
        lock (_gate)
        {
            if (_directory is null)
            {
                _pending.Add(line);
                if (_pending.Count > 4000)
                {
                    _pending.RemoveAt(0);
                }
            }
            else
            {
                Append(line);
            }
        }

        if (_mirrorConsole)
        {
            Console.Error.Write(line);
        }
    }

    public void Dispose()
    {
    }

    private void Append(string line)
    {
        if (_directory is null)
        {
            return;
        }

        try
        {
            var path = Path.Combine(_directory, ShowPaths.PlayerTrace);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var incoming = Encoding.UTF8.GetByteCount(line);
            if (File.Exists(path) && new FileInfo(path).Length + incoming > _maxBytes)
            {
                Rotate(path);
            }

            File.AppendAllText(path, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_ioFailed)
            {
                return;
            }

            _ioFailed = true;
            Console.Error.WriteLine("player trace failed: " + ex.Message);
        }
    }

    private static void Rotate(string path)
    {
        var directory = Path.GetDirectoryName(path) ?? "";
        var previous = Path.Combine(directory, "player_trace.1.log");
        var oldest = Path.Combine(directory, "player_trace.2.log");
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        if (File.Exists(previous))
        {
            File.Move(previous, oldest);
        }

        if (File.Exists(path))
        {
            File.Move(path, previous);
        }
    }
}

/// <summary>
/// Process-wide player trace. Off until <c>--trace-player</c>, <c>HKT_TRACE_PLAYER=1</c>,
/// or the window checkbox turns it on.
/// </summary>
public static class PlayerTrace
{
    private static readonly object Gate = new();
    private static PlayerTraceLog? _log;
    private static string? _directory;

    public static bool VerboseLaunch { get; private set; }

    public static bool Enabled
    {
        get
        {
            lock (Gate)
            {
                return _log is not null;
            }
        }
    }

    public static string[] ConsumeLaunchArgs(string[] args)
    {
        VerboseLaunch = Requested(args, Environment.GetEnvironmentVariable("HKT_TRACE_PLAYER"));
        if (VerboseLaunch)
        {
            Enable();
            Write("app", "trace start verbose=1");
        }

        return Strip(args);
    }

    public static bool Requested(IEnumerable<string> args, string? environment)
    {
        bool? flag = null;
        foreach (var arg in args)
        {
            if (IsOn(arg))
            {
                flag = true;
            }
            else if (IsOff(arg))
            {
                flag = false;
            }
        }

        return flag ?? EnvOn(environment);
    }

    public static string[] Strip(IReadOnlyList<string> args)
    {
        var kept = new List<string>(args.Count);
        foreach (var arg in args)
        {
            if (!IsOn(arg) && !IsOff(arg))
            {
                kept.Add(arg);
            }
        }

        return kept.ToArray();
    }

    public static void Enable(bool mirrorConsole = true)
    {
        lock (Gate)
        {
            _log ??= new PlayerTraceLog(mirrorConsole);
            if (_directory is not null)
            {
                _log.SetDirectory(_directory);
            }

            if (VlcLaunchOptions.LastArgLine is { Length: > 0 } args)
            {
                _log.Write("app", args);
            }
        }
    }

    public static void Disable()
    {
        lock (Gate)
        {
            _log?.Dispose();
            _log = null;
        }
    }

    public static void SetShowDirectory(string showDirectory)
    {
        lock (Gate)
        {
            _directory = showDirectory;
            _log?.SetDirectory(showDirectory);
        }
    }

    public static void Write(string source, string message)
    {
        lock (Gate)
        {
            _log?.Write(source, message);
        }
    }

    private static bool EnvOn(string? value) =>
        value is not null && value.Trim().ToLowerInvariant() is "1" or "true" or "on" or "yes";

    private static bool IsOn(string arg)
    {
        if (arg.Equals("--trace-player", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!arg.StartsWith("--trace-player=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var value = arg["--trace-player=".Length..];
        return value.Trim().ToLowerInvariant() is not ("0" or "false" or "off" or "no");
    }

    private static bool IsOff(string arg)
    {
        if (!arg.StartsWith("--trace-player=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var value = arg["--trace-player=".Length..];
        return value.Trim().ToLowerInvariant() is "0" or "false" or "off" or "no";
    }
}
