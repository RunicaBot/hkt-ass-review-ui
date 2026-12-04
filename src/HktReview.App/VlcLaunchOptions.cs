using System.Runtime.InteropServices;

namespace HktReview.App;

/// <summary>
/// LibVLC arguments. Software decoding is the default because VA-API and VDPAU
/// drop H.264 frames after a seek and the picture then stutters forward.
/// </summary>
public static class VlcLaunchOptions
{
    public const string HardwareDecodeVariable = "HKT_REVIEW_HW_DECODE";

    public const string AudioOutputVariable = "HKT_REVIEW_AOUT";

    public const string AudioDeviceVariable = "HKT_REVIEW_AUDIO_DEVICE";

    public const string ExtraArgsVariable = "HKT_REVIEW_VLC_ARGS";

    /// <summary>
    /// Linux default. Pulse was picking up Easy Effects and stuttering.
    /// Windows and macOS keep LibVLC's own output unless one is named.
    /// </summary>
    public const string DefaultAudioOutput = "alsa";

    public static string? LastArgLine { get; private set; }

    public static void QuietNativeLogs()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // libva reads the process environment with secure_getenv. The managed
        // Environment.SetEnvironmentVariable does not update that block.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LIBVA_MESSAGING_LEVEL")))
        {
            setenv("LIBVA_MESSAGING_LEVEL", "0", 1);
            Environment.SetEnvironmentVariable("LIBVA_MESSAGING_LEVEL", "0");
        }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int setenv(string name, string value, int overwrite);

    public static string[] Create(
        string? hardwareDecode,
        bool trace = false,
        string? audioOutput = null,
        string? audioDevice = null,
        IReadOnlyList<string>? extraArgs = null)
    {
        var args = new List<string>
        {
            "--no-video-title-show",
            "--no-sub-autodetect-file",
            trace ? "--verbose=2" : "--quiet",
            HardwareArgument(hardwareDecode),
        };
        var chosen = ChosenAudioOutput(audioOutput);
        if (AudioOutputArgument(chosen) is { } output)
        {
            args.Add(output);
        }

        if (DeviceArgument(chosen, audioDevice) is { } device)
        {
            args.Add(device);
        }

        if (extraArgs is not null)
        {
            args.AddRange(extraArgs.Where(item => !string.IsNullOrWhiteSpace(item)));
        }

        LastArgLine = "vlc-args " + string.Join(' ', args);
        return args.ToArray();
    }

    /// <summary>
    /// Env values are the defaults. <c>--aout</c>, <c>--audio-device</c>, and
    /// repeated <c>--vlc-arg</c> on the command line replace or extend them.
    /// </summary>
    public static VlcLaunch Resolve(
        IReadOnlyList<string> args,
        string? hardwareEnv,
        string? audioOutputEnv,
        string? audioDeviceEnv,
        string? extraArgsEnv)
    {
        var output = audioOutputEnv;
        var device = audioDeviceEnv;
        var extra = new List<string>(SplitArgs(extraArgsEnv));
        for (var i = 0; i < args.Count; i++)
        {
            if (TryValue("--aout", args, ref i, out var parsedOutput))
            {
                output = parsedOutput;
            }
            else if (TryValue("--audio-device", args, ref i, out var parsedDevice))
            {
                device = parsedDevice;
            }
            else if (TryValue("--vlc-arg", args, ref i, out var parsedArg))
            {
                extra.Add(parsedArg);
            }
        }

        return new VlcLaunch(hardwareEnv, output, device, extra);
    }

    /// <summary>
    /// The module that will actually be requested. Blank means ALSA on Linux
    /// and LibVLC's own default elsewhere. <c>none</c> is <c>--no-audio</c>.
    /// </summary>
    public static string ChosenAudioOutput(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return OperatingSystem.IsLinux() ? DefaultAudioOutput : "default";
        }

        if (IsAudioDisabled(output))
        {
            return "none";
        }

        var module = output.Trim().ToLowerInvariant();
        return module is "pulseaudio" ? "pulse" : module;
    }

    public static string? AudioOutputArgument(string? output)
    {
        if (string.IsNullOrWhiteSpace(output) || output.Trim().Equals("default", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (IsAudioDisabled(output))
        {
            return "--no-audio";
        }

        var module = output.Trim().ToLowerInvariant();
        if (module is "pulseaudio")
        {
            module = "pulse";
        }

        return "--aout=" + module;
    }

    public static string? DeviceArgument(string? output, string? device)
    {
        if (string.IsNullOrWhiteSpace(device) || IsAudioDisabled(output))
        {
            return null;
        }

        var module = string.IsNullOrWhiteSpace(output) || output.Trim().Equals("default", StringComparison.OrdinalIgnoreCase)
            ? (OperatingSystem.IsLinux() ? DefaultAudioOutput : "pulse")
            : output.Trim().ToLowerInvariant();
        if (module is "pulseaudio")
        {
            module = "pulse";
        }

        var option = module switch
        {
            "alsa" => "alsa-audio-device",
            "pulse" => "pulse-audio-device",
            "mmdevice" or "wasapi" or "directsound" => "mmdevice-audio-device",
            "auhal" or "audiounit" or "coreaudio" => "auhal-audio-device",
            _ => module + "-audio-device",
        };
        return "--" + option + "=" + device.Trim();
    }

    public static IReadOnlyList<string> SplitArgs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var list = new List<string>();
        var current = new System.Text.StringBuilder();
        var quote = '\0';
        foreach (var character in text)
        {
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
                else
                {
                    current.Append(character);
                }

                continue;
            }

            if (character is '"' or '\'')
            {
                quote = character;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                if (current.Length > 0)
                {
                    list.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(character);
        }

        if (current.Length > 0)
        {
            list.Add(current.ToString());
        }

        return list;
    }

    private static bool TryValue(string name, IReadOnlyList<string> args, ref int index, out string value)
    {
        var arg = args[index];
        var prefix = name + "=";
        if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = arg[prefix.Length..];
            return true;
        }

        if (arg.Equals(name, StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
        {
            index++;
            value = args[index];
            return true;
        }

        value = "";
        return false;
    }

    private static bool IsAudioDisabled(string? output) =>
        output is not null && output.Trim().ToLowerInvariant() is "0" or "false" or "off" or "none" or "no";

    public static string HardwareArgument(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || IsDisabled(value))
        {
            return "--avcodec-hw=none";
        }

        if (IsAny(value))
        {
            return "--avcodec-hw=any";
        }

        var token = value.Trim().ToLowerInvariant();
        if (token is "vaapi" or "vdpau" or "dxva2" or "d3d11va" or "nvdec" or "videotoolbox")
        {
            return "--avcodec-hw=" + token;
        }

        return "--avcodec-hw=none";
    }

    private static bool IsDisabled(string value) =>
        value.Trim().ToLowerInvariant() is "0" or "false" or "off" or "none" or "no";

    private static bool IsAny(string value) =>
        value.Trim().ToLowerInvariant() is "1" or "true" or "on" or "any" or "yes";
}

public sealed record VlcLaunch(
    string? Hardware,
    string? AudioOutput,
    string? AudioDevice,
    IReadOnlyList<string> ExtraArgs);
