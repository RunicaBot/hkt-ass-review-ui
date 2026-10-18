using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace HktReview.App;

/// <summary>
/// Speaker menu that opens as a multi-column grid. Names stay in picker order.
/// </summary>
public partial class SpeakerPicker : UserControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<SpeakerPicker, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<string?> SelectedItemProperty =
        AvaloniaProperty.Register<SpeakerPicker, string?>(
            nameof(SelectedItem),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> WatermarkProperty =
        AvaloniaProperty.Register<SpeakerPicker, string?>(nameof(Watermark), "Speaker");

    public static readonly StyledProperty<IReadOnlyDictionary<string, string>?> LabelsProperty =
        AvaloniaProperty.Register<SpeakerPicker, IReadOnlyDictionary<string, string>?>(nameof(Labels));

    private readonly List<string> _names = [];
    private readonly List<Button> _buttons = [];
    private readonly List<Control> _coveredSiblings = [];
    private INotifyCollectionChanged? _watched;
    private int _columns = SpeakerGridLayout.MinColumns;
    private int _highlight = -1;
    private bool _updatingFilter;

    /// <summary>
    /// Raised when the reviewer picks the name that is already selected.
    /// A different name updates <see cref="SelectedItem"/> instead.
    /// </summary>
    public event EventHandler<string>? PickedSame;

    public SpeakerPicker()
    {
        InitializeComponent();
        PopupRoot.AddHandler(KeyDownEvent, OnPopupKeyDown, RoutingStrategies.Tunnel);
        FilterBox.TextChanged += (_, _) => OnFilterChanged();
        PickerPopup.Closed += (_, _) =>
        {
            ClearFilter();
            RestoreSiblingControls();
        };
        UpdateFace();
    }

    static SpeakerPicker()
    {
        ItemsSourceProperty.Changed.AddClassHandler<SpeakerPicker>((picker, _) => picker.WatchItems());
        SelectedItemProperty.Changed.AddClassHandler<SpeakerPicker>((picker, _) => picker.OnSelectedChanged());
        WatermarkProperty.Changed.AddClassHandler<SpeakerPicker>((picker, _) => picker.UpdateFace());
        LabelsProperty.Changed.AddClassHandler<SpeakerPicker>((picker, _) => picker.OnLabelsChanged());
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string? Watermark
    {
        get => GetValue(WatermarkProperty);
        set => SetValue(WatermarkProperty, value);
    }

    public IReadOnlyDictionary<string, string>? Labels
    {
        get => GetValue(LabelsProperty);
        set => SetValue(LabelsProperty, value);
    }

    public void Show() => Open();

    private void OnFaceClick(object? sender, RoutedEventArgs e)
    {
        if (PickerPopup.IsOpen)
        {
            PickerPopup.IsOpen = false;
            return;
        }

        Open();
    }

    private void Open()
    {
        var root = this.GetVisualRoot() as Visual;
        var windowWidth = root?.Bounds.Width ?? 1240;
        var names = ReadNames();
        _columns = SpeakerGridLayout.ColumnCount(windowWidth, Math.Max(names.Count, 1));
        Host.Columns = _columns;
        // Cover the editor row. A narrower popup leaves the timing buttons
        // visible beside the last column.
        PickerPopup.Width = Math.Max(_columns * SpeakerGridLayout.ColumnWidth + 16, windowWidth - 36);
        FitPopup(root);
        _highlight = Math.Max(0, names.FindIndex(name => name == SelectedItem));
        ClearFilter();
        PickerPopup.IsOpen = true;
        CoverSiblingControls();
        Rebuild(names);
        Dispatcher.UIThread.Post(() => FilterBox.Focus(), DispatcherPriority.Input);
    }

    private void CoverSiblingControls()
    {
        if (_coveredSiblings.Count > 0 || this.Parent is not Panel panel)
        {
            return;
        }

        foreach (var child in panel.Children)
        {
            if (!ReferenceEquals(child, this) && child is Control control && control.IsVisible)
            {
                control.IsVisible = false;
                _coveredSiblings.Add(control);
            }
        }
    }

    private void RestoreSiblingControls()
    {
        foreach (var control in _coveredSiblings)
        {
            control.IsVisible = true;
        }

        _coveredSiblings.Clear();
    }

    private void FitPopup(Visual? root)
    {
        var origin = root is null ? null : FaceButton.TranslatePoint(new Point(0, 0), root);
        var above = origin?.Y ?? 480;
        var below = (root?.Bounds.Height ?? 860) - above - FaceButton.Bounds.Height;
        var openUp = above >= below;
        PickerPopup.Placement = openUp ? PlacementMode.TopEdgeAlignedLeft : PlacementMode.BottomEdgeAlignedLeft;
        PickerPopup.VerticalOffset = 0;
        var room = Math.Max(180, (openUp ? above : below) - 8);
        PopupRoot.MaxHeight = room;
        GridScroll.MaxHeight = Math.Max(120, room - 64);
    }

    private void WatchItems()
    {
        if (_watched is not null)
        {
            _watched.CollectionChanged -= OnItemsCollectionChanged;
        }

        _watched = ItemsSource as INotifyCollectionChanged;
        if (_watched is not null)
        {
            _watched.CollectionChanged += OnItemsCollectionChanged;
        }

        if (PickerPopup.IsOpen)
        {
            Rebuild(ReadNames());
        }
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (PickerPopup.IsOpen)
        {
            Rebuild(ReadNames());
        }
    }

    private void OnSelectedChanged()
    {
        UpdateFace();
        if (PickerPopup.IsOpen)
        {
            MarkCurrent();
        }
    }

    private void UpdateFace()
    {
        var selected = SelectedItem;
        if (string.IsNullOrEmpty(selected))
        {
            FaceLabel.Text = Watermark ?? "Speaker";
            FaceLabel.Opacity = 0.55;
            ToolTip.SetTip(FaceButton, null);
            return;
        }

        FaceLabel.Text = Label(selected);
        FaceLabel.Opacity = 1;
        ToolTip.SetTip(FaceButton, selected);
    }

    private void OnLabelsChanged()
    {
        UpdateFace();
        if (PickerPopup.IsOpen)
        {
            Rebuild(ReadNames());
        }
    }

    private string Label(string name) =>
        Labels is not null && Labels.TryGetValue(name, out var label) && !string.IsNullOrWhiteSpace(label)
            ? label
            : name;

    private void OnFilterChanged()
    {
        if (_updatingFilter || !PickerPopup.IsOpen)
        {
            return;
        }

        var keep = _highlight >= 0 && _highlight < _names.Count ? _names[_highlight] : SelectedItem;
        var names = ReadNames();
        var index = keep is null ? 0 : names.FindIndex(name => name == keep);
        _highlight = names.Count == 0 ? -1 : index >= 0 ? index : 0;
        Rebuild(names);
    }

    private void ClearFilter()
    {
        _updatingFilter = true;
        FilterBox.Text = "";
        _updatingFilter = false;
    }

    private List<string> ReadNames()
    {
        var names = ItemsSource?.OfType<string>().ToList() ?? [];
        var query = FilterBox.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            return names;
        }

        var term = query.Trim();
        return names.Where(name =>
            name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || Label(name).Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void Rebuild(List<string> names)
    {
        _names.Clear();
        _names.AddRange(names);
        _buttons.Clear();
        Host.Children.Clear();
        Host.Columns = _columns;
        if (_highlight >= _names.Count)
        {
            _highlight = _names.Count - 1;
        }

        for (var i = 0; i < _names.Count; i++)
        {
            var name = _names[i];
            var button = new Button
            {
                Classes = { "speaker" },
                Content = new TextBlock
                {
                    Text = Label(name),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            ToolTip.SetTip(button, name);
            var index = i;
            button.Click += (_, _) => Choose(index);
            Host.Children.Add(button);
            _buttons.Add(button);
        }

        EmptyLabel.IsVisible = _names.Count == 0;
        MarkCurrent();
        ApplyHighlight();
    }

    private void MarkCurrent()
    {
        for (var i = 0; i < _buttons.Count; i++)
        {
            if (_names[i] == SelectedItem)
            {
                _buttons[i].Classes.Add("current");
            }
            else
            {
                _buttons[i].Classes.Remove("current");
            }
        }
    }

    private void ApplyHighlight()
    {
        for (var i = 0; i < _buttons.Count; i++)
        {
            if (i == _highlight)
            {
                _buttons[i].Classes.Add("highlight");
            }
            else
            {
                _buttons[i].Classes.Remove("highlight");
            }
        }

        if (_highlight >= 0 && _highlight < _buttons.Count)
        {
            _buttons[_highlight].BringIntoView();
        }
    }

    private void Choose(int index)
    {
        if ((uint)index >= (uint)_names.Count)
        {
            return;
        }

        var name = _names[index];
        var changed = !string.Equals(SelectedItem, name, StringComparison.Ordinal);
        SelectedItem = name;
        PickerPopup.IsOpen = false;
        if (!changed)
        {
            PickedSame?.Invoke(this, name);
        }
    }

    private void OnPopupKeyDown(object? sender, KeyEventArgs e)
    {
        if (!PickerPopup.IsOpen)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                PickerPopup.IsOpen = false;
                e.Handled = true;
                break;
            case Key.Enter:
                Choose(_highlight);
                e.Handled = true;
                break;
            case Key.Left:
                Move(SpeakerGridMove.Left);
                e.Handled = true;
                break;
            case Key.Right:
                Move(SpeakerGridMove.Right);
                e.Handled = true;
                break;
            case Key.Up:
                Move(SpeakerGridMove.Up);
                e.Handled = true;
                break;
            case Key.Down:
                Move(SpeakerGridMove.Down);
                e.Handled = true;
                break;
        }
    }

    private void Move(SpeakerGridMove move)
    {
        _highlight = SpeakerGridLayout.Move(_highlight, _names.Count, _columns, move);
        ApplyHighlight();
    }
}
