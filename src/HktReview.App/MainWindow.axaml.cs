using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LibVLCSharp.Avalonia;

namespace HktReview.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly LibVlcClock _clock;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _holdTimer;
    private Action? _holdStep;
    private bool _holding;
    private Avalonia.Vector? _cueScroll;
    private readonly LayoutStore _layout = new();
    private readonly DispatcherTimer _splitSave;

    public MainWindow()
    {
        InitializeComponent();
        ApplySavedSplit();
        _clock = new LibVlcClock();
        _viewModel = new MainWindowViewModel(
            _clock,
            new HktReview.IO.ShowManifestReader(),
            new HktReview.IO.AssDialogueReader(),
            new HktReview.IO.SubtitlePatchLog(),
            new HktReview.IO.SpeakerHintSource(),
            new HktReview.IO.SpeakerDecisionLog(),
            new HktReview.IO.SessionStore(),
            deferWrites: true);
        DataContext = _viewModel;
        _viewModel.ActiveRowChanged += OnActiveRowChanged;
        _viewModel.RowsStructureChanging += (_, _) => SaveCueScroll();
        _viewModel.RowsStructureChanged += (_, _) => RestoreCueScroll();
        _viewModel.RowFollowed += (_, follow) => FollowRow(follow);
        if (this.FindControl<Slider>("TransportSlider") is { } slider)
        {
            slider.AddHandler(InputElement.PointerPressedEvent, OnTransportPointerPressed, RoutingStrategies.Tunnel);
            slider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => _viewModel.EndScrub(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
            slider.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => _viewModel.EndScrub(), RoutingStrategies.Bubble);
            slider.AddHandler(InputElement.KeyDownEvent, OnTransportKeyDown, RoutingStrategies.Tunnel);
            slider.AddHandler(InputElement.KeyUpEvent, OnTransportKeyUp, RoutingStrategies.Bubble);
            slider.ValueChanged += OnTransportValueChanged;
        }

        if (this.FindControl<DataGrid>("CueGrid") is { } cues)
        {
            cues.AddHandler(InputElement.PointerPressedEvent, OnCuePointerPressed, RoutingStrategies.Tunnel);
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => _viewModel.SyncPlayhead();
        _timer.Start();
        _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        _holdTimer.Tick += (_, _) =>
        {
            _holdTimer.Interval = TimeSpan.FromMilliseconds(50);
            _holdStep?.Invoke();
        };
        HookHoldNudge("NudgeBackCoarse", () => _viewModel.PreviewNudge(moveStart: true, moveEnd: true, -0.10));
        HookHoldNudge("NudgeBackFine", () => _viewModel.PreviewNudge(moveStart: true, moveEnd: true, -0.01));
        HookHoldNudge("NudgeForwardFine", () => _viewModel.PreviewNudge(moveStart: true, moveEnd: true, 0.01));
        HookHoldNudge("NudgeForwardCoarse", () => _viewModel.PreviewNudge(moveStart: true, moveEnd: true, 0.10));
        HookHoldNudge("NudgeStartBackCoarse", () => _viewModel.PreviewNudgeEdge(startEdge: true, -0.10));
        HookHoldNudge("NudgeStartBackFine", () => _viewModel.PreviewNudgeEdge(startEdge: true, -0.01));
        HookHoldNudge("NudgeStartForwardFine", () => _viewModel.PreviewNudgeEdge(startEdge: true, 0.01));
        HookHoldNudge("NudgeStartForwardCoarse", () => _viewModel.PreviewNudgeEdge(startEdge: true, 0.10));
        HookHoldNudge("NudgeEndBackCoarse", () => _viewModel.PreviewNudgeEdge(startEdge: false, -0.10));
        HookHoldNudge("NudgeEndBackFine", () => _viewModel.PreviewNudgeEdge(startEdge: false, -0.01));
        HookHoldNudge("NudgeEndForwardFine", () => _viewModel.PreviewNudgeEdge(startEdge: false, 0.01));
        HookHoldNudge("NudgeEndForwardCoarse", () => _viewModel.PreviewNudgeEdge(startEdge: false, 0.10));
        SpeakerMenu.PickedSame += (_, name) => _viewModel.ApplyPickedSpeaker(name);
        _splitSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _splitSave.Tick += (_, _) =>
        {
            _splitSave.Stop();
            SaveSplit();
        };
        if (VideoBand is { } video)
        {
            video.PropertyChanged += OnSplitRowChanged;
        }

        if (CueBand is { } cueBand)
        {
            cueBand.PropertyChanged += OnSplitRowChanged;
        }

        if (this.FindControl<GridSplitter>("VideoDivider") is { } split)
        {
            split.AddHandler(
                InputElement.PointerReleasedEvent,
                (_, _) => SaveSplit(),
                RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                handledEventsToo: true);
        }

        Opened += OnOpened;
    }

    private void OnSplitRowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != RowDefinition.HeightProperty)
        {
            return;
        }

        _splitSave.Stop();
        _splitSave.Start();
    }

    private RowDefinition? VideoBand => (Content as Grid)?.RowDefinitions.ElementAtOrDefault(2);

    private RowDefinition? CueBand => (Content as Grid)?.RowDefinitions.ElementAtOrDefault(4);

    private void ApplySavedSplit()
    {
        if (VideoBand is not { } video || CueBand is not { } cues)
        {
            return;
        }

        var fraction = _layout.LoadVideoFraction();
        video.Height = new GridLength(fraction, GridUnitType.Star);
        cues.Height = new GridLength(1 - fraction, GridUnitType.Star);
    }

    private void SaveSplit()
    {
        if (VideoBand is not { } video || CueBand is not { } cues)
        {
            return;
        }

        if (video.ActualHeight <= 0 || cues.ActualHeight <= 0)
        {
            return;
        }

        _layout.SaveVideoFraction(VideoSplit.Fraction(video.ActualHeight, cues.ActualHeight));
    }

    private void HookHoldNudge(string name, Action preview)
    {
        if (this.FindControl<Button>(name) is not { } button)
        {
            return;
        }

        button.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed || !button.IsEffectivelyEnabled)
            {
                return;
            }

            e.Pointer.Capture(button);
            e.Handled = true;
            BeginHold(preview);
        }, RoutingStrategies.Tunnel);
        button.AddHandler(InputElement.PointerReleasedEvent, (_, _) => EndHold(), RoutingStrategies.Bubble);
        button.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => EndHold(), RoutingStrategies.Bubble);
    }

    private void BeginHold(Action preview)
    {
        EndHold(commit: false);
        _holding = true;
        _holdStep = preview;
        _holdTimer.Interval = TimeSpan.FromMilliseconds(380);
        preview();
        _holdTimer.Start();
    }

    private void EndHold(bool commit = true)
    {
        if (!_holding && !_holdTimer.IsEnabled)
        {
            return;
        }

        _holding = false;
        _holdTimer.Stop();
        _holdStep = null;
        if (commit)
        {
            _viewModel.CommitRetimeGesture();
        }
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (this.FindControl<VideoView>("VideoView") is { } video && _clock.Player is not null)
        {
            video.MediaPlayer = _clock.Player;
            // Zero means the picture fits the view, so a drag of the divider
            // does not leave the last frame at the old size.
            _clock.Player.Scale = 0;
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

    private void OnCuePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            if (e.Source is Visual hit
                && TimeEdge(hit) is { } edge
                && (hit as DataGridRow ?? hit.FindAncestorOfType<DataGridRow>())?.DataContext is CueRow clicked)
            {
                _viewModel.ResetTimestamp(clicked, edge == "start");
                e.Handled = true;
            }

            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is not Visual source)
        {
            return;
        }

        var row = source as DataGridRow ?? source.FindAncestorOfType<DataGridRow>();
        if (row?.DataContext is CueRow cue)
        {
            _viewModel.ActivateRow(cue);
        }
    }

    private void OnNameClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CueRow row })
        {
            return;
        }

        _viewModel.ActivateRow(row);
        if (row.Cue.Kind != HktReview.Domain.CueKind.Speech)
        {
            return;
        }

        // The speaker row may just have become visible. Place the popup after layout.
        Dispatcher.UIThread.Post(() => SpeakerMenu.Show(), DispatcherPriority.Background);
        e.Handled = true;
    }

    private static string? TimeEdge(Visual source)
    {
        for (Visual? node = source; node is not null; node = node.GetVisualParent())
        {
            if (node is Border { Tag: string tag } && tag is "start" or "end")
            {
                return tag;
            }
        }

        return null;
    }

    private void OnTimeContextRequested(object? sender, ContextRequestedEventArgs e) => e.Handled = true;

    private void OnNamePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Button button || !e.GetCurrentPoint(button).Properties.IsRightButtonPressed)
        {
            return;
        }

        if (button.DataContext is not CueRow row)
        {
            return;
        }

        _viewModel.ConfirmUnconfirmedHint(row);
        e.Handled = true;
    }

    private void OnMergePointerPressed(object? sender, PointerPressedEventArgs e) =>
        UndoOnRightClick(sender, e, _viewModel.UndoMerge);

    private void OnDeletePointerPressed(object? sender, PointerPressedEventArgs e) =>
        UndoOnRightClick(sender, e, _viewModel.UndoDelete);

    private void OnPurgePointerPressed(object? sender, PointerPressedEventArgs e) =>
        UndoOnRightClick(sender, e, _viewModel.UndoPurge);

    private static void UndoOnRightClick(object? sender, PointerPressedEventArgs e, Action undo)
    {
        if (sender is not Button button || !e.GetCurrentPoint(button).Properties.IsRightButtonPressed)
        {
            return;
        }

        undo();
        e.Handled = true;
    }

    private void OnMpvClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CueRow row })
        {
            return;
        }

        _viewModel.LoopInMpv(row);
        e.Handled = true;
    }

    private void OnHintClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CueRow row })
        {
            return;
        }

        _viewModel.AcceptHint(row);
        e.Handled = true;
    }

    private void FollowRow(RowFollow follow)
    {
        if (this.FindControl<DataGrid>("CueGrid") is not { } grid)
        {
            return;
        }

        // Selection is already the row that stays. Focus returns to the grid.
        // Scroll only when that row may have left the view. Do not assign SelectedItem again.
        Dispatcher.UIThread.Post(() =>
        {
            if (follow.Scroll)
            {
                grid.ScrollIntoView(follow.Row, null);
            }

            if (follow.Focus)
            {
                grid.Focus();
            }
        }, DispatcherPriority.Background);
    }

    private void OnActiveRowChanged(object? sender, CueRow? row)
    {
        if (row is not null && this.FindControl<DataGrid>("CueGrid") is { } grid)
        {
            grid.ScrollIntoView(row, null);
        }
    }

    private void OnTransportPointerPressed(object? sender, PointerPressedEventArgs e) => _viewModel.BeginScrub();

    private void OnTransportKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            _viewModel.BeginScrub();
        }
    }

    private void OnTransportKeyUp(object? sender, KeyEventArgs e) => _viewModel.EndScrub();

    private void OnTransportValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_viewModel.SuppressSliderSeek)
        {
            return;
        }

        _viewModel.ScrubTo(e.NewValue);
    }

    private void SaveCueScroll()
    {
        if (CueScroll() is { } scroll)
        {
            _cueScroll = scroll.Offset;
        }
    }

    private void RestoreCueScroll()
    {
        if (_cueScroll is not { } offset || this.FindControl<DataGrid>("CueGrid") is not { } grid)
        {
            return;
        }

        var passes = 0;
        void Apply(object? sender, EventArgs e)
        {
            if (CueScroll() is { } scroll)
            {
                scroll.Offset = offset;
            }

            if (++passes >= 2)
            {
                grid.LayoutUpdated -= Apply;
            }
        }

        grid.LayoutUpdated += Apply;
        Dispatcher.UIThread.Post(() =>
        {
            if (CueScroll() is { } scroll)
            {
                scroll.Offset = offset;
            }
        }, DispatcherPriority.Background);
    }

    private ScrollViewer? CueScroll() =>
        this.FindControl<DataGrid>("CueGrid") is { } grid ? FindScrollViewer(grid) : null;

    private static ScrollViewer? FindScrollViewer(Control control)
    {
        if (control is ScrollViewer viewer)
        {
            return viewer;
        }

        foreach (var child in control.GetVisualChildren())
        {
            if (child is Control next && FindScrollViewer(next) is { } found)
            {
                return found;
            }
        }

        return null;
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
        if (e.Key == Key.Delete && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                _viewModel.DeleteSpeakerNoteCommand.Execute(null);
            }
            else
            {
                _viewModel.DeleteLineNoteCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (e.Handled || e.Source is TextBox or ComboBox || InsideSpeakerPicker(e.Source))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                _viewModel.TogglePlay();
                e.Handled = true;
                break;
            case Key.C:
                _viewModel.ConfirmCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.S:
                _viewModel.ToggleSoloClean();
                e.Handled = true;
                break;
            case Key.M:
                _viewModel.ToggleTextMismatch();
                e.Handled = true;
                break;
            case Key.Q:
                PreviewNudge(start: true, -0.10, -0.01, e);
                break;
            case Key.W:
                PreviewNudge(start: true, 0.10, 0.01, e);
                break;
            case Key.E:
                PreviewNudge(start: false, -0.10, -0.01, e);
                break;
            case Key.R:
                PreviewNudge(start: false, 0.10, 0.01, e);
                break;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.Q or Key.W or Key.E or Key.R)
        {
            _viewModel.CommitRetimeGesture();
        }
    }

    private void PreviewNudge(bool start, double coarse, double fine, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            return;
        }

        _viewModel.PreviewNudgeEdge(start, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? fine : coarse);
        e.Handled = true;
    }

    private static bool InsideSpeakerPicker(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is SpeakerPicker)
            {
                return true;
            }
        }

        return false;
    }

    public void FlushReviewWrites() => _viewModel.FlushWrites();

    protected override void OnClosed(EventArgs e)
    {
        EndHold(commit: false);
        _splitSave.Stop();
        SaveSplit();
        _timer.Stop();
        try
        {
            _viewModel.FlushWrites();
        }
        catch (Exception ex)
        {
            _viewModel.Status = "Review file was not written. " + ex.Message;
        }

        _clock.Dispose();
        base.OnClosed(e);
    }
}
