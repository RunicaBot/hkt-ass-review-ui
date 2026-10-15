using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LibVLCSharp.Avalonia;

namespace HktReview.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly LibVlcClock _clock;
    private readonly DispatcherTimer _timer;

    public MainWindow()
    {
        InitializeComponent();
        _clock = new LibVlcClock();
        _viewModel = new MainWindowViewModel(
            _clock,
            new HktReview.IO.ShowManifestReader(),
            new HktReview.IO.AssDialogueReader(),
            new HktReview.IO.SubtitlePatchLog(),
            new HktReview.IO.SpeakerHintSource(),
            new HktReview.IO.SpeakerDecisionLog(),
            new HktReview.IO.SessionStore());
        DataContext = _viewModel;
        _viewModel.ActiveRowChanged += OnActiveRowChanged;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => _viewModel.SyncPlayhead();
        _timer.Start();
        Opened += OnOpened;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (this.FindControl<VideoView>("VideoView") is { } video && _clock.Player is not null)
        {
            video.MediaPlayer = _clock.Player;
        }

        foreach (var argument in Environment.GetCommandLineArgs().Skip(1))
        {
            if (Directory.Exists(argument))
            {
                _viewModel.OpenPack(Path.GetFullPath(argument));
            }
            else if (File.Exists(argument))
            {
                var full = Path.GetFullPath(argument);
                if (full.EndsWith(".ass", StringComparison.OrdinalIgnoreCase))
                {
                    _viewModel.OpenAss(full);
                }
                else
                {
                    _viewModel.OpenVideo(full);
                }
            }
        }
    }

    private void OnActiveRowChanged(object? sender, CueRow? row)
    {
        if (row is not null && this.FindControl<DataGrid>("CueGrid") is { } grid)
        {
            grid.ScrollIntoView(row, null);
        }
    }

    private async void OpenPackClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open feedback pack",
            AllowMultiple = false,
        });
        if (folders.Count == 0)
        {
            return;
        }

        var path = folders[0].TryGetLocalPath();
        if (path is null)
        {
            _viewModel.Status = "That folder has no local path.";
            return;
        }

        _viewModel.OpenPack(path);
        if (_viewModel.NeedsAssPick)
        {
            await PickAss();
        }
    }

    private async void OpenVideoClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open LOD video",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Video")
                {
                    Patterns = ["*.mp4", "*.mkv", "*.webm", "*.mov", "*.m4v"],
                },
            ],
        });
        if (files.Count == 0)
        {
            return;
        }

        var path = files[0].TryGetLocalPath();
        if (path is null)
        {
            _viewModel.Status = "That video has no local path.";
            return;
        }

        _viewModel.OpenVideo(path);
    }

    private async Task PickAss()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open English ASS",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("ASS") { Patterns = ["*.ass"] }],
        });
        if (files.Count == 0)
        {
            return;
        }

        var path = files[0].TryGetLocalPath();
        if (path is not null)
        {
            _viewModel.OpenAss(path);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Space || e.Source is TextBox)
        {
            return;
        }

        _viewModel.TogglePlay();
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _clock.Dispose();
        base.OnClosed(e);
    }
}
