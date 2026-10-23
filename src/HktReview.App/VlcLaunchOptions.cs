using System.Runtime.InteropServices;

namespace HktReview.App;

/// <summary>
/// LibVLC arguments. Software decoding is the default because VA-API and VDPAU
/// drop H.264 frames after a seek and the picture then stutters forward.
/// </summary>
public static class VlcLaunchOptions
{
    public const string HardwareDecodeVariable = "HKT_REVIEW_HW_DECODE";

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

    public static string[] Create(string? hardwareDecode, bool trace = false)
    {
        var args = new List<string>
        {
            "--no-video-title-show",
            "--no-sub-autodetect-file",
            trace ? "--verbose=2" : "--quiet",
            HardwareArgument(hardwareDecode),
        };
        return args.ToArray();
    }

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
