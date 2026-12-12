using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace HktReview.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) =>
            {
                try
                {
                    window.FlushReviewWrites();
                }
                catch (Exception)
                {
                    // OnClosed reports the same failure. Shutdown still proceeds.
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
