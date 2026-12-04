using Avalonia;

namespace HktReview.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Before Avalonia loads EGL, which initializes libva.
        VlcLaunchOptions.QuietNativeLogs();
        args = PlayerTrace.ConsumeLaunchArgs(args);
        args = PlaybackWarmup.Strip(args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
