using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using HktReview.Domain;
using HktReview.IO;

namespace HktReview.App;

public sealed class MainWindowViewModel : Observable
{
    public static readonly double[] Speeds = [0.5, 0.75, 1, 1.25, 1.5, 2];

    private readonly IMediaClock _clock;
    private readonly IShowManifestReader _manifests;
    private readonly IAssDialogueReader _assReader;
    private readonly ISubtitlePatchLog _patches;
    private readonly ISpeakerHintSource _hintSource;
    private readonly ISpeakerDecisionLog _decisionsLog;
    private readonly SessionStore _sessions;
    private readonly TimeProvider _time;
    private readonly OverlapReviewStore _overlapStore = new();
    private readonly bool _deferWrites;
    private readonly ReviewWriteQueue? _writes;
    private readonly IMpvLauncher _mpv;
    private readonly SynchronizationContext? _ui;
    private readonly object _modelGate = new();
    private readonly Dictionary<string, SpeakerDecision> _decisionMap = new(StringComparer.Ordinal);
    private readonly List<string> _decisionOrder = [];

    private readonly List<AssCue> _assCues = [];
    private List<PatchOp> _ops = [];
    private IReadOnlyList<SpeakerHint> _hints = [];
    private IReadOnlyDictionary<string, SpeakerHint> _hintMap = new Dictionary<string, SpeakerHint>();
    private IReadOnlyDictionary<string, SpeakerDecision> _decisions = new Dictionary<string, SpeakerDecision>();
    private List<EffectiveCue> _cues = [];
    private readonly List<EffectiveCue> _deleted = [];
    private readonly List<CueRow> _deletedRows = [];
    private readonly List<EffectiveCue> _purged = [];
    private readonly Dictionary<string, SpeakerDecision> _hiddenDecisions = new(StringComparer.Ordinal);
    private CancellationTokenSource? _canonicalDelay;
    private bool _speakerDirty;
    private bool _patchDirty;
    private string? _hashAssPath;
    private string? _hashAss;
    private string? _hashHintsPath;
    private string? _hashHints;
    private readonly HashSet<string> _spent = new(StringComparer.Ordinal);
    private int _nextOrder;
    private CollapsedLog? _collapsed;
    private int _speedIndex = 2;
    private bool _restoring;
    private bool _scrubbing;
    private bool _inRequestSeek;
    private double? _queuedSeek;
    private double? _seekTarget;
    private long _seekIssuedAt;
    private CueRow? _lastActive;
    private CueQueueMode _queueMode = CueQueueMode.All;
    private string? _soloSubject;
    private bool _followPlayback = true;
    private bool _loadingSolo;
    private bool _applyingSpeaker;
    private bool _suppressSeek;
    private CueRow? _playingRow;
    private bool _gestureOpen;
    private bool _committingGesture;
    private string? _gestureIdentity;
    private double _gestureStart;
    private double _gestureEnd;
    private bool _subtitleStale;
    private bool _speakerStale;
    private string? _subtitleStaleMessage;
    private string? _speakerStaleMessage;

    private string? _showDirectory;
    private ShowManifest? _manifest;
    private string? _assPath;
    private string? _videoPath;
    private string _status;
    private string _hintStatus = "Hints: absent";
    private string? _memberWarning;
    private string _editorText = "";
    private string _guestText = "";
    private string _lineNoteText = "";
    private string _speakerNoteText = "";
    private int? _editingLineIndex;
    private bool _tracePlayer;
    private string _part2Text = "";
    private string? _selectedSpeaker;
    private string? _part2Speaker;
    private bool _soloClean;
    private bool _part2Solo;
    private CueRow? _selected;
    private double _seekSeconds;
    private double _durationSeconds;
    private string _playheadText = "0:00:00.00";
    private bool _hasVideo;
    private bool _hasOverlaps;
    private bool _overlapsOpen;
    private bool _writesEnabled;
    private bool _hintsDisabled;
    private bool _isPlaying;
    private string _detail = "Open a cue to see the hint.";

    public MainWindowViewModel(
        IMediaClock clock,
        IShowManifestReader manifests,
        IAssDialogueReader assReader,
        ISubtitlePatchLog patches,
        ISpeakerHintSource hintSource,
        ISpeakerDecisionLog decisionsLog,
        SessionStore sessions,
        TimeProvider? time = null,
        bool deferWrites = false,
        ReviewWriteQueue? writes = null,
        IMpvLauncher? mpv = null)
    {
        _clock = clock;
        _manifests = manifests;
        _assReader = assReader;
        _patches = patches;
        _hintSource = hintSource;
        _decisionsLog = decisionsLog;
        _sessions = sessions;
        _time = time ?? TimeProvider.System;
        _deferWrites = deferWrites;
        _mpv = mpv ?? new ProcessMpvLauncher();
        if (deferWrites)
        {
            _ui = SynchronizationContext.Current;
            _writes = writes ?? new ReviewWriteQueue();
            _writes.Failed += OnWriteFailed;
        }
        _tracePlayer = PlayerTrace.Enabled;
        _status = clock.IsAvailable
            ? "Open a feedback pack and a local LOD video."
            : "Cue list works. Video playback is unavailable: " + clock.Error;

        PlayCommand = new RelayCommand(TogglePlay, () => HasVideo);
        SpeedDownCommand = new RelayCommand(SpeedDown);
        SpeedUpCommand = new RelayCommand(SpeedUp);
        PreviousCueCommand = new RelayCommand(PreviousCue);
        NextCueCommand = new RelayCommand(NextCue);
        SetInCommand = new RelayCommand(SetIn, () => CanTimeEdit);
        SetOutCommand = new RelayCommand(SetOut, () => CanTimeEdit);
        NudgeBackCoarseCommand = new RelayCommand(() => Nudge(-0.10), () => CanTimeEdit);
        NudgeBackFineCommand = new RelayCommand(() => Nudge(-0.01), () => CanTimeEdit);
        NudgeForwardFineCommand = new RelayCommand(() => Nudge(0.01), () => CanTimeEdit);
        NudgeForwardCoarseCommand = new RelayCommand(() => Nudge(0.10), () => CanTimeEdit);
        NudgeStartBackCoarseCommand = new RelayCommand(() => NudgeEdge(start: true, -0.10), () => HasSelection);
        NudgeStartForwardCoarseCommand = new RelayCommand(() => NudgeEdge(start: true, 0.10), () => HasSelection);
        NudgeStartBackFineCommand = new RelayCommand(() => NudgeEdge(start: true, -0.01), () => HasSelection);
        NudgeStartForwardFineCommand = new RelayCommand(() => NudgeEdge(start: true, 0.01), () => HasSelection);
        NudgeEndBackCoarseCommand = new RelayCommand(() => NudgeEdge(start: false, -0.10), () => HasSelection);
        NudgeEndForwardCoarseCommand = new RelayCommand(() => NudgeEdge(start: false, 0.10), () => HasSelection);
        NudgeEndBackFineCommand = new RelayCommand(() => NudgeEdge(start: false, -0.01), () => HasSelection);
        NudgeEndForwardFineCommand = new RelayCommand(() => NudgeEdge(start: false, 0.01), () => HasSelection);
        SplitCommand = new RelayCommand(SplitAtPlayhead, () => CanTimeEdit);
        MergeCommand = new RelayCommand(MergeNext, () => HasSelection);
        DeleteCommand = new RelayCommand(DeleteSelected, () => HasSelection);
        PurgeCommand = new RelayCommand(PurgeSelected, () => CanPurge);
        InsertCommand = new RelayCommand(() => Insert(note: false), () => HasVideo && HasShow);
        InsertNoteCommand = new RelayCommand(() => Insert(note: true), () => HasVideo && HasShow);
        SetTextCommand = new RelayCommand(ApplyText, () => HasSelection);
        AddLineNoteCommand = new RelayCommand(AddLineNote, () => HasSelection);
        DeleteLineNoteCommand = new RelayCommand(DeleteArmedLineNote, () => HasSelection);
        SaveSpeakerNoteCommand = new RelayCommand(SaveSpeakerNote, () => IsSpeechSelected);
        DeleteSpeakerNoteCommand = new RelayCommand(DeleteSpeakerNote, () => IsSpeechSelected);
        ConfirmCommand = new RelayCommand(ConfirmHint, () => IsSpeechSelected);
        FixCommand = new RelayCommand(FixSpeaker, () => IsSpeechSelected);
        UnsureCommand = new RelayCommand(MarkUnsure, () => IsSpeechSelected);
        TextMismatchCommand = new RelayCommand(ToggleTextMismatch, () => IsSpeechSelected);
        SplitSpeakersCommand = new RelayCommand(SplitSpeakers, () => IsSpeechSelected && HasVideo);
        ShowAllCommand = new RelayCommand(() => SetQueue(CueQueueMode.All));
        ShowHighCommand = new RelayCommand(() => SetQueue(CueQueueMode.High));
        ShowMediumCommand = new RelayCommand(() => SetQueue(CueQueueMode.Medium));
        ShowUnsureCommand = new RelayCommand(() => SetQueue(CueQueueMode.Unsure));
        ShowSpotCheckCommand = new RelayCommand(() => SetQueue(CueQueueMode.SpotCheck));
        ShowDeletedCommand = new RelayCommand(() => SetQueue(CueQueueMode.Deleted));
        SaveAndExportReviewCommand = new RelayCommand(SaveAndExportReview);
    }

    public ObservableCollection<CueRow> Rows { get; } = [];

    public ObservableCollection<CueRow> VisibleRows { get; } = [];

    public ObservableCollection<string> Speakers { get; } = [];

    public Dictionary<string, string> SpeakerLabels { get; } = [with(StringComparer.Ordinal)];

    public event EventHandler<CueRow?>? ActiveRowChanged;

    public event EventHandler? RowsStructureChanging;

    public event EventHandler? RowsStructureChanged;

    /// <summary>The row the caret should stay on after an edit. The grid scrolls it into view and can take keyboard focus back.</summary>
    public event EventHandler<RowFollow>? RowFollowed;

    public RelayCommand PlayCommand { get; }

    public RelayCommand SpeedDownCommand { get; }

    public RelayCommand SpeedUpCommand { get; }

    public RelayCommand PreviousCueCommand { get; }

    public RelayCommand NextCueCommand { get; }

    public RelayCommand SetInCommand { get; }

    public RelayCommand SetOutCommand { get; }

    public RelayCommand NudgeBackCoarseCommand { get; }

    public RelayCommand NudgeBackFineCommand { get; }

    public RelayCommand NudgeForwardFineCommand { get; }

    public RelayCommand NudgeForwardCoarseCommand { get; }

    public RelayCommand NudgeStartBackCoarseCommand { get; }

    public RelayCommand NudgeStartForwardCoarseCommand { get; }

    public RelayCommand NudgeStartBackFineCommand { get; }

    public RelayCommand NudgeStartForwardFineCommand { get; }

    public RelayCommand NudgeEndBackCoarseCommand { get; }

    public RelayCommand NudgeEndForwardCoarseCommand { get; }

    public RelayCommand NudgeEndBackFineCommand { get; }

    public RelayCommand NudgeEndForwardFineCommand { get; }

    public RelayCommand SplitCommand { get; }

    public RelayCommand MergeCommand { get; }

    public RelayCommand DeleteCommand { get; }

    public RelayCommand PurgeCommand { get; }

    public RelayCommand InsertCommand { get; }

    public RelayCommand InsertNoteCommand { get; }

    public RelayCommand SetTextCommand { get; }

    public RelayCommand AddLineNoteCommand { get; }

    public RelayCommand DeleteLineNoteCommand { get; }

    public RelayCommand SaveSpeakerNoteCommand { get; }

    public RelayCommand DeleteSpeakerNoteCommand { get; }

    public ObservableCollection<SavedNote> LineNotes { get; } = [];

    public ObservableCollection<SavedNote> SpeakerNotes { get; } = [];

    public RelayCommand ConfirmCommand { get; }

    public RelayCommand FixCommand { get; }

    public RelayCommand UnsureCommand { get; }

    public RelayCommand TextMismatchCommand { get; }

    public RelayCommand SplitSpeakersCommand { get; }

    public RelayCommand ShowAllCommand { get; }

    public RelayCommand ShowHighCommand { get; }

    public RelayCommand ShowMediumCommand { get; }

    public RelayCommand ShowUnsureCommand { get; }

    public RelayCommand ShowSpotCheckCommand { get; }

    public RelayCommand ShowDeletedCommand { get; }

    public string DeleteButtonText => Selected?.Cue.Deleted == true ? "Undelete" : "Delete";

    /// <summary>True only in Deleted lines while a deleted line is selected.</summary>
    public bool CanPurge => _queueMode == CueQueueMode.Deleted && Selected?.Cue.Deleted == true;

    /// <summary>The permanent-delete button is on screen only in the Deleted lines filter.</summary>
    public bool ShowPurgeButton => _queueMode == CueQueueMode.Deleted;

    public CueQueueMode QueueMode => _queueMode;

    public string QueueLabel => _queueMode switch
    {
        CueQueueMode.High => $"High: {VisibleRows.Count}",
        CueQueueMode.Medium => $"Medium: {VisibleRows.Count}",
        CueQueueMode.Unsure => $"Unsure hints: {VisibleRows.Count}",
        CueQueueMode.SpotCheck => $"Spot-check: {VisibleRows.Count} high",
        CueQueueMode.Deleted => $"Deleted: {VisibleRows.Count}",
        _ => $"{Rows.Count} cues",
    };

    public bool SoloEnabled => SpeakerCatalog.AllowsSeed(_soloSubject);

    public string? ShowDirectory => _showDirectory;

    public bool NeedsAssPick { get; private set; }

    public string ShowTitle => _manifest?.Title ?? "HKT ASS Review";

    public string AssLabel => _assPath ?? "No ASS";

    public string VideoLabel => _videoPath ?? "No video";

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public string HintStatus
    {
        get => _hintStatus;
        private set => Set(ref _hintStatus, value);
    }

    public string? MemberWarning
    {
        get => _memberWarning;
        private set => Set(ref _memberWarning, value);
    }

    public string EditorText
    {
        get => _editorText;
        set => Set(ref _editorText, value);
    }

    public string GuestText
    {
        get => _guestText;
        set
        {
            if (!Set(ref _guestText, value))
            {
                return;
            }

            if (!_restoring && !string.IsNullOrWhiteSpace(value))
            {
                RetargetSolo(SpeakerCatalog.ParseGuest(value)?.Name);
            }
        }
    }

    public string LineNoteText
    {
        get => _lineNoteText;
        set => Set(ref _lineNoteText, value);
    }

    public string LineNoteButton => _editingLineIndex is null ? "Add line note" : "Update line note";

    public bool TracePlayer
    {
        get => _tracePlayer;
        set
        {
            if (!Set(ref _tracePlayer, value))
            {
                return;
            }

            if (value)
            {
                PlayerTrace.Enable();
                if (_showDirectory is not null)
                {
                    PlayerTrace.SetShowDirectory(_showDirectory);
                }

                PlayerTrace.Write("app", PlayerTrace.VerboseLaunch ? "trace on verbose=1" : "trace on verbose=0");
                Status = PlayerTrace.VerboseLaunch
                    ? "Player trace is on. The log is review/player_trace.log in the show folder, and LibVLC debug lines are included."
                    : "Player trace is on. The log is review/player_trace.log in the show folder. Restart with --trace-player to include LibVLC debug lines.";
                return;
            }

            PlayerTrace.Write("app", "trace off");
            PlayerTrace.Disable();
            Status = "Player trace is off.";
        }
    }

    public string SpeakerNoteText
    {
        get => _speakerNoteText;
        set => Set(ref _speakerNoteText, value);
    }

    public string Part2Text
    {
        get => _part2Text;
        set => Set(ref _part2Text, value);
    }

    public string? SelectedSpeaker
    {
        get => _selectedSpeaker;
        set
        {
            if (!Set(ref _selectedSpeaker, value))
            {
                return;
            }

            if (!_restoring)
            {
                if (!string.IsNullOrWhiteSpace(_guestText))
                {
                    _restoring = true;
                    GuestText = "";
                    _restoring = false;
                }

                RetargetSolo(value);
                WarnIfOffCast(value);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    ApplyPickedSpeaker(value, guest: false);
                }
            }
        }
    }

    public string? Part2Speaker
    {
        get => _part2Speaker;
        set => Set(ref _part2Speaker, value);
    }

    public bool SoloClean
    {
        get => _soloClean;
        set
        {
            if (!Set(ref _soloClean, value) || _loadingSolo || _restoring)
            {
                return;
            }

            PersistSolo(value);
        }
    }

    public bool FollowPlayback
    {
        get => _followPlayback;
        set
        {
            if (!Set(ref _followPlayback, value))
            {
                return;
            }

            PersistSession();
            if (value && _playingRow is not null)
            {
                _lastActive = _playingRow;
                ActiveRowChanged?.Invoke(this, _playingRow);
            }
        }
    }

    public bool Part2Solo
    {
        get => _part2Solo;
        set => Set(ref _part2Solo, value);
    }

    public bool SuppressSliderSeek { get; private set; }

    public CueRow? Selected
    {
        get => _selected;
        set
        {
            if (!_restoring && _gestureOpen && !ReferenceEquals(_selected, value))
            {
                CommitRetimeGesture();
            }

            if (!Set(ref _selected, value))
            {
                // The row object did not change, but its deleted flag may have.
                Raise(nameof(DeleteButtonText));
                return;
            }

            if (_restoring)
            {
                NotifySelection();
                return;
            }

            EditorText = value?.Cue.Text ?? "";
            _editingLineIndex = null;
            LineNoteText = "";
            Raise(nameof(LineNoteButton));
            SpeakerNoteText = value is null
                ? ""
                : DecisionFor(value.Cue)?.Note ?? "";
            _restoring = true;
            GuestText = "";
            _restoring = false;
            Part2Text = "";
            Part2Solo = false;
            Part2Speaker = value?.Hint?.RunnerUp is { Length: > 0 } runner && Speakers.Contains(runner)
                ? runner
                : null;
            ApplySoloFromRow(value);
            RefreshDetail();
            NotifySelection();
            if (value is not null && _hasVideo && !_suppressSeek)
            {
                RequestSeek(value.Cue.DisplayStartSeconds);
            }
        }
    }

    public double SeekSeconds
    {
        get => _seekSeconds;
        private set => Set(ref _seekSeconds, value);
    }

    public double DurationSeconds
    {
        get => _durationSeconds;
        private set => Set(ref _durationSeconds, value);
    }

    public string PlayheadText
    {
        get => _playheadText;
        private set => Set(ref _playheadText, value);
    }

    public string SpeedText => Speeds[_speedIndex].ToString("0.##", CultureInfo.InvariantCulture) + "×";

    public string PlayLabel => _isPlaying ? "Pause" : "Play";

    public bool HasVideo
    {
        get => _hasVideo;
        private set
        {
            if (Set(ref _hasVideo, value))
            {
                NotifySelection();
            }
        }
    }

    public bool HasShow => _showDirectory is not null && _writesEnabled;

    public bool HasOverlaps
    {
        get => _hasOverlaps;
        private set => Set(ref _hasOverlaps, value);
    }

    public bool OverlapsOpen
    {
        get => _overlapsOpen;
        set => Set(ref _overlapsOpen, value);
    }

    public ObservableCollection<OverlapItemView> OverlapItems { get; } = [];

    public RelayCommand SaveAndExportReviewCommand { get; }

    public bool HasSelection => _selected is not null;

    public bool IsSpeechSelected => _selected is { Cue.Kind: CueKind.Speech };

    public bool CanTimeEdit => HasSelection && HasVideo;

    public string Detail
    {
        get => _detail;
        private set => Set(ref _detail, value);
    }

    public void OpenPack(string directory)
    {
        if (!Directory.Exists(directory))
        {
            Status = "That folder does not exist.";
            return;
        }

        var next = Path.GetFullPath(directory);
        if (_showDirectory is not null && !string.Equals(_showDirectory, next, StringComparison.Ordinal))
        {
            try
            {
                FlushWrites();
            }
            catch (Exception ex)
            {
                Status = "Review file was not written. " + ex.Message;
            }
        }

        _hashAssPath = null;
        _hashAss = null;
        _hashHintsPath = null;
        _hashHints = null;
        _showDirectory = next;
        PlayerTrace.SetShowDirectory(_showDirectory);
        NeedsAssPick = false;
        try
        {
            _manifest = _manifests.Read(_showDirectory);
            MemberWarning = SpeakerCatalog.PairWarning(_manifest);
            _assPath = ResolveInside(_showDirectory, _manifest.Ass);
        }
        catch (FileNotFoundException)
        {
            _manifest = null;
            MemberWarning = "Member list is incomplete.";
            var assFiles = Directory.GetFiles(_showDirectory, "*.ass");
            _assPath = assFiles.Length == 1 ? assFiles[0] : null;
            NeedsAssPick = _assPath is null;
            Status = NeedsAssPick
                ? "No show.json. Choose the ASS file."
                : "No show.json. Member list is incomplete.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            RaiseTitles();
            LoadOverlaps();
            return;
        }

        RaiseTitles();
        if (_assPath is null || !File.Exists(_assPath))
        {
            Status = "ASS file was not found. Cue list is closed.";
            ClearCues();
        }
        else
        {
            LoadCues();
        }

        var video = ResolveVideo();
        if (video is not null)
        {
            OpenVideo(video);
        }

        LoadOverlaps();
    }

    private void LoadOverlaps()
    {
        OverlapItems.Clear();
        OverlapsOpen = false;
        HasOverlaps = false;
        if (_showDirectory is null)
        {
            return;
        }

        var loaded = _overlapStore.Load(_showDirectory);
        if (loaded.Error is not null)
        {
            Status = loaded.Error;
            return;
        }

        if (loaded.Items.Count == 0)
        {
            return;
        }

        var saved = _overlapStore.ReadState(_showDirectory);
        var choices = OverlapSpeakerChoices();
        foreach (var item in loaded.Items)
        {
            var match = MatchOverlap(item);
            var view = new OverlapItemView(
                item,
                match is not null,
                choices,
                () => JumpToOverlap(item),
                PlayOverlapChange,
                PersistOverlaps);
            if (saved.TryGetValue(OverlapReview.Key(item.CueStart, item.CueEnd), out var review))
            {
                view.Restore(review, choices);
            }

            OverlapItems.Add(view);
        }

        HasOverlaps = true;
    }

    private IReadOnlyList<string> OverlapSpeakerChoices()
    {
        var names = new List<string> { "", "both" };
        foreach (var name in Speakers)
        {
            if (!names.Contains(name, StringComparer.Ordinal))
            {
                names.Add(name);
            }
        }

        return names;
    }

    private CueRow? MatchOverlap(OverlapItem item) =>
        Rows.FirstOrDefault(row =>
            AssClock.SameInstant(row.Cue.DisplayStart, item.CueStart)
            && AssClock.SameInstant(row.Cue.DisplayEnd, item.CueEnd));

    private void JumpToOverlap(OverlapItem item)
    {
        var row = MatchOverlap(item);
        if (row is null)
        {
            Status = "No cue matches " + item.CueStart + ".";
            return;
        }

        ActivateRow(row);
    }

    private void PlayOverlapChange(string changeTime)
    {
        if (!HasVideo)
        {
            Status = "Open a video before playing an overlap.";
            return;
        }

        RequestSeek(OverlapExport.PlaySeconds(changeTime));
    }

    private void PersistOverlaps()
    {
        if (_showDirectory is null)
        {
            return;
        }

        var reviews = OverlapItems.Select(item => item.ToReview()).ToArray();
        if (_deferWrites && _writes is not null)
        {
            _writes.Rewrite(
                Path.Combine(_showDirectory, OverlapReviewStore.StatePath),
                OverlapReviewStore.StateLines(reviews).ToArray());
            return;
        }

        _overlapStore.WriteState(_showDirectory, reviews);
    }

    public void SaveAndExportReview()
    {
        if (_showDirectory is null || _assPath is null)
        {
            Status = "Open a pack before exporting the review.";
            return;
        }

        if (_gestureOpen)
        {
            CommitRetimeGesture();
        }

        if (HasOverlaps)
        {
            PersistOverlaps();
        }

        try
        {
            FlushWrites();
        }
        catch (Exception ex)
        {
            Status = "The review export was not written. " + ex.Message;
            return;
        }

        var exportedAt = DateTimeOffset.Now;
        var token = ReviewBundle.ShowToken(_manifest?.Id, _showDirectory);
        var zipName = ReviewBundle.NextZipName(_showDirectory, token, exportedAt);
        var header = CurrentExport();
        var reviews = OverlapItems.ToDictionary(
            item => OverlapReview.Key(item.Item.CueStart, item.Item.CueEnd),
            item => item.ToReview(),
            StringComparer.Ordinal);
        var package = ReviewLineExport.Build(new ReviewExportInput
        {
            Source = _assCues,
            Ops = LiveOps(),
            Cues = _cues,
            Decisions = _decisions,
            Overlaps = OverlapItems.Select(item => item.Item).ToArray(),
            OverlapReviews = reviews,
            ShowId = token,
            SourceAssPath = header.AssFile ?? "",
            SourceAssSha256 = header.AssSha256 ?? "",
            AppVersion = AppVersion.Current(),
            ExportTime = exportedAt,
            ReviewNumber = ReviewBundle.NumberOf(zipName),
            ZipName = zipName,
        });
        try
        {
            ReviewSummaryFiles.Write(_showDirectory, package);
            if (HasOverlaps)
            {
                _overlapStore.WriteExport(
                    _showDirectory,
                    OverlapItems.Select(item => item.Item).ToArray(),
                    reviews);
            }

            var zipPath = ReviewBundle.WriteZip(_showDirectory, zipName, HasOverlaps);
            Status = zipPath;
        }
        catch (Exception ex)
        {
            Status = "The review export was not written. " + ex.Message;
        }
    }

    public void OpenAss(string path)
    {
        if (!File.Exists(path))
        {
            Status = "ASS file was not found.";
            return;
        }

        _assPath = Path.GetFullPath(path);
        _showDirectory ??= Path.GetDirectoryName(_assPath);
        NeedsAssPick = false;
        RaiseTitles();
        LoadCues();
    }

    /// <summary>
    /// Opens this row's displayed slice in a separate mpv process.
    /// The row is the one whose button was clicked, not whichever row is selected.
    /// </summary>
    public void LoopInMpv(CueRow row)
    {
        var start = row.Cue.DisplayStartSeconds;
        var end = row.Cue.DisplayEndSeconds;
        var problem = MpvSlice.Problem(_videoPath, start, end);
        if (problem is not null)
        {
            Status = problem;
            return;
        }

        try
        {
            _mpv.Start(MpvSlice.Arguments(_videoPath!, start, end));
            PauseForMpv();
            Status = "Looping this line in mpv at 130% volume and 0.5× speed.";
        }
        catch (Exception ex)
        {
            Status = "Could not start mpv. " + ex.Message;
        }
    }

    public void OpenVideo(string path)
    {
        if (!File.Exists(path))
        {
            Status = "Video file was not found. Transport stays closed.";
            HasVideo = false;
            return;
        }

        _videoPath = Path.GetFullPath(path);
        RaiseTitles();
        if (!_clock.IsAvailable)
        {
            HasVideo = false;
            Status = "Video playback is unavailable. " + _clock.Error;
            return;
        }

        _clock.Open(_videoPath);
        _clock.SetRate(Speeds[_speedIndex]);
        HasVideo = true;
        PersistSession();
        Status = "Video clock matches the ASS timeline.";
    }

    public void BeginScrub() => _scrubbing = true;

    public void EndScrub() => _scrubbing = false;

    public void ScrubTo(double seconds)
    {
        if (!_scrubbing || !_hasVideo || SuppressSliderSeek)
        {
            return;
        }

        RequestSeek(seconds);
    }

    public void SyncPlayhead()
    {
        if (!_clock.IsAvailable)
        {
            return;
        }

        _clock.Pump();
        var reported = _clock.PositionSeconds;
        var displayed = reported;
        if (_seekTarget is double target && !SeekArrived(reported, target))
        {
            displayed = target;
        }
        else
        {
            _seekTarget = null;
        }

        if (!_scrubbing)
        {
            ShowPlayhead(displayed);
        }

        DurationSeconds = Math.Max(_clock.DurationSeconds, displayed);
        var playing = _clock.IsPlaying;
        if (_isPlaying != playing)
        {
            _isPlaying = playing;
            Raise(nameof(PlayLabel));
        }

        CueRow? active = null;
        foreach (var row in Rows)
        {
            var inside = displayed >= row.Cue.DisplayStartSeconds && displayed < row.Cue.DisplayEndSeconds;
            var mark = inside && active is null;
            if (mark)
            {
                active = row;
            }

            row.IsActive = mark;
        }

        _playingRow = active;
        var settled = _seekTarget is null;
        if (_followPlayback && playing && !_scrubbing && settled && !ReferenceEquals(active, _lastActive)
            && (_queueMode == CueQueueMode.All || (active is not null && VisibleRows.Contains(active))))
        {
            _lastActive = active;
            if (active is not null)
            {
                PlayerTrace.Write(
                    "app",
                    FormattableString.Invariant(
                        $"follow jump cue_id={active.Cue.CueId} start_ms={Milliseconds(active.Cue.DisplayStartSeconds)}"));
            }

            ActiveRowChanged?.Invoke(this, active);
        }
    }

    /// <summary>Pauses the in-app player. A player that is already paused stays paused.</summary>
    private void PauseForMpv()
    {
        if (!_clock.IsPlaying)
        {
            return;
        }

        PlayerTrace.Write("app", "pause");
        _clock.Pause();
        _isPlaying = _clock.IsPlaying;
        Raise(nameof(PlayLabel));
    }

    public void TogglePlay()
    {
        if (!HasVideo)
        {
            return;
        }

        if (_clock.IsPlaying)
        {
            PlayerTrace.Write("app", "pause");
            _clock.Pause();
        }
        else
        {
            PlayerTrace.Write("app", "play");
            // LibVLC keeps reporting the pre-seek time while paused. Hold the
            // playhead on the seek we already applied. Play unpauses without
            // seeking again when that seek landed. Play during the open
            // warm-up starts now; it does not wait out the settle.
            var held = _clock.PausedSeekTarget;
            _clock.Play();
            if (held is double target)
            {
                _seekTarget = target;
                _seekIssuedAt = _time.GetTimestamp();
                ShowPlayhead(target);
            }
        }

        _isPlaying = _clock.IsPlaying;
        Raise(nameof(PlayLabel));
    }

    private void SpeedDown() => StepSpeed(-1);

    private void SpeedUp() => StepSpeed(1);

    private void PreviousCue()
    {
        var rows = VisibleRows;
        var position = _hasVideo ? TimelineSeconds() : Selected?.Cue.DisplayStartSeconds ?? 0;
        if (rows.Count == 0)
        {
            return;
        }

        var index = -1;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Cue.DisplayStartSeconds <= position + 0.001)
            {
                index = i;
            }
        }

        if (index > 0)
        {
            Selected = rows[index - 1];
        }
    }

    private void NextCue()
    {
        var position = _hasVideo ? TimelineSeconds() : Selected?.Cue.DisplayEndSeconds ?? -1;
        Selected = VisibleRows.FirstOrDefault(row => row.Cue.DisplayStartSeconds > position + 0.001) ?? Selected;
    }

    private void SetIn()
    {
        if (!TryCue(time: true, out var cue))
        {
            return;
        }

        Commit(ReviewEditor.Retime(cue, AssClock.FromSeconds(TimelineSeconds()), cue.DisplayEnd), "retime");
    }

    private void SetOut()
    {
        if (!TryCue(time: true, out var cue))
        {
            return;
        }

        Commit(ReviewEditor.Retime(cue, cue.DisplayStart, AssClock.FromSeconds(TimelineSeconds())), "retime");
    }

    private void Nudge(double delta)
    {
        if (!TryCue(time: true, out var cue))
        {
            return;
        }

        Commit(ReviewEditor.Shift(cue, delta), "retime");
    }

    private void NudgeEdge(bool start, double delta)
    {
        CommitRetimeGesture();
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        Commit(ReviewEditor.NudgeEdge(cue, start, delta), "retime");
    }

    /// <summary>
    /// Moves one edge on screen. The file is written once, from <see cref="CommitRetimeGesture"/>.
    /// </summary>
    public void PreviewNudgeEdge(bool startEdge, double delta) =>
        PreviewNudge(moveStart: startEdge, moveEnd: !startEdge, delta);

    /// <summary>
    /// Moves one or both edges on screen. The file is written once, from <see cref="CommitRetimeGesture"/>.
    /// </summary>
    public void PreviewNudge(bool moveStart, bool moveEnd, double delta)
    {
        if (moveStart && moveEnd && !HasVideo)
        {
            Status = "Open a video to use the playhead.";
            return;
        }

        if (_selected is null)
        {
            Status = "Select a cue.";
            return;
        }

        if (_gestureOpen && _gestureIdentity != _selected.Cue.Identity)
        {
            CommitRetimeGesture();
        }

        if (!_gestureOpen)
        {
            var origin = _cues.FirstOrDefault(cue => cue.Identity == _selected.Cue.Identity) ?? _selected.Cue;
            _gestureIdentity = origin.Identity;
            _gestureStart = origin.DisplayStartSeconds;
            _gestureEnd = origin.DisplayEndSeconds;
            _gestureOpen = true;
        }

        var newStart = _gestureStart + (moveStart ? delta : 0);
        var newEnd = _gestureEnd + (moveEnd ? delta : 0);
        if (newStart < 0)
        {
            Status = "The cue would start before 0:00:00.00.";
            return;
        }

        if (newEnd <= newStart)
        {
            Status = "The out point has to be after the in point.";
            return;
        }

        _gestureStart = newStart;
        _gestureEnd = newEnd;
        var source = _cues.FirstOrDefault(cue => cue.Identity == _gestureIdentity) ?? _selected.Cue;
        var preview = source with
        {
            DisplayStart = AssClock.FromSeconds(newStart),
            DisplayEnd = AssClock.FromSeconds(newEnd),
            WasRetimed = true,
        };
        var decision = DecisionFor(source);
        var solo = SpeakerDecisions.SoloFor(decision, source);
        _selected.Update(preview, _selected.Hint, _selected.Reviewed, solo, decision?.TextMismatch == true, decision?.Note);
        MoveDisplayedRow(_selected);
        Status = $"Preview {preview.DisplayStart}–{preview.DisplayEnd}. Release to write one retime.";
    }

    /// <summary>
    /// Right-click a start or end cell. Restores that edge and writes one retime.
    /// </summary>
    public void ResetTimestamp(CueRow row, bool start) =>
        Commit(ReviewEditor.ResetEdge(row.Cue, start), start ? "reset start" : "reset end");

    public void CommitRetimeGesture()
    {
        if (!_gestureOpen || _committingGesture)
        {
            return;
        }

        var identity = _gestureIdentity;
        var start = _gestureStart;
        var end = _gestureEnd;
        _gestureOpen = false;
        _gestureIdentity = null;
        var cue = identity is null ? null : _cues.FirstOrDefault(item => item.Identity == identity);
        if (cue is null
            || (Math.Abs(cue.DisplayStartSeconds - start) < 0.0005 && Math.Abs(cue.DisplayEndSeconds - end) < 0.0005))
        {
            return;
        }

        _committingGesture = true;
        try
        {
            Commit(ReviewEditor.Retime(cue, AssClock.FromSeconds(start), AssClock.FromSeconds(end)), "retime");
        }
        finally
        {
            _committingGesture = false;
        }
    }

    /// <summary>
    /// Select the row and seek to its start. A click on the row that is already
    /// selected still seeks; changing selection is what used to be the only path.
    /// </summary>
    public void ActivateRow(CueRow row)
    {
        if (!ReferenceEquals(Selected, row))
        {
            Selected = row;
            return;
        }

        if (_hasVideo)
        {
            RequestSeek(row.Cue.DisplayStartSeconds);
        }
    }

    private void SplitAtPlayhead()
    {
        if (!TryCue(time: true, out var cue))
        {
            return;
        }

        if (cue.Kind == CueKind.Note)
        {
            Commit(ReviewEditor.Split(cue, TimelineSeconds(), Part2Speaker ?? cue.Name, Part2Text), "split");
            return;
        }

        var choice = ChosenSpeaker();
        var first = choice.Name;
        var firstGuest = choice.Guest;
        if (string.IsNullOrWhiteSpace(first) && cue.Name is not ("Member" or "Note" or ""))
        {
            first = cue.Name;
            firstGuest = cue.Guest;
        }

        var second = string.IsNullOrWhiteSpace(Part2Speaker) ? first : Part2Speaker;
        var secondGuest = string.IsNullOrWhiteSpace(Part2Speaker) && firstGuest;
        CommitSpeaker(SplitKeepingNote(cue, first, firstGuest, second, secondGuest), "split");
    }

    private void MergeNext()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        var index = Rows.ToList().FindIndex(row => ReferenceEquals(row.Cue, cue) || row.Cue.Identity == cue.Identity);
        var next = index >= 0 && index + 1 < Rows.Count ? Rows[index + 1].Cue : null;
        Commit(ReviewEditor.Merge(cue, next), "merge");
    }

    private void DeleteSelected()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        if (cue.Deleted)
        {
            Commit(ReviewEditor.Undelete(cue), "undelete");
            return;
        }

        Commit(ReviewEditor.Delete(cue), "delete");
    }

    private void PurgeSelected()
    {
        if (!CanPurge || !TryCue(time: false, out var cue))
        {
            return;
        }

        Commit(ReviewEditor.Purge(cue), "purge");
    }

    /// <summary>
    /// Right-click Merge. Cancels the latest merge that is still in the log.
    /// A later delete of that cue is a separate action and stays until Delete is undone.
    /// </summary>
    public void UndoMerge() => UndoStructural(new MergeUndo());

    /// <summary>Right-click Delete. Cancels the latest delete that is still in the log.</summary>
    public void UndoDelete() => UndoStructural(new DeleteUndo());

    /// <summary>Right-click Delete permanently. Restores the latest purged line, still deleted.</summary>
    public void UndoPurge()
    {
        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return;
        }

        if (_subtitleStale)
        {
            Status = _subtitleStaleMessage ?? "Refusing to apply the subtitle patch against this ASS.";
            return;
        }

        var target = _collapsed?.Last(PatchOpKind.Purge) ?? _ops.LastOrDefault(op => op.Op == PatchOpKind.Purge);
        if (target is null)
        {
            Status = "No purge to undo.";
            return;
        }

        if (target.CueId?.StartsWith("insert:", StringComparison.Ordinal) == true
            && _cues.Any(cue => cue.Identity == target.Start || AssClock.SameInstant(cue.Identity, target.Start)))
        {
            Status = "That time is in use, so the purged insert stays out.";
            return;
        }

        Commit(ReviewEditor.Undo(target, PatchOpKind.UndoPurge), "undo purge");
    }

    private void UndoStructural(StructuralUndo undo)
    {
        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return;
        }

        if (_subtitleStale)
        {
            Status = _subtitleStaleMessage ?? "Refusing to apply the subtitle patch against this ASS.";
            return;
        }

        try
        {
            var target = _collapsed?.Last(undo.Done) ?? _ops.LastOrDefault(op => op.Op == undo.Done);
            if (target is null)
            {
                Status = $"No {undo.Verb} to undo.";
                return;
            }

            if (!Commit(ReviewEditor.Undo(target, undo.Undo), "undo " + undo.Verb))
            {
                return;
            }

            var restored = undo.Undo == PatchOpKind.UndoMerge && target.WithStart is { Length: > 0 } absorbed
                ? Rows.FirstOrDefault(row => row.Cue.Identity == absorbed)
                : Rows.FirstOrDefault(row => row.Cue.Identity == target.Start);
            if (restored is not null)
            {
                Follow(restored, focus: true, scroll: true);
            }
        }
        catch (Exception ex)
        {
            Status = "The undo was not written. " + ex.Message;
        }
    }

    private void Insert(bool note)
    {
        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return;
        }

        if (!HasVideo)
        {
            Status = "Open a video before inserting at the playhead.";
            return;
        }

        var choice = ChosenSpeaker();
        var result = ReviewEditor.Insert(
            _cues,
            _spent,
            TimelineSeconds(),
            EditorText,
            choice.Name ?? "",
            note,
            choice.Guest);
        if (note || !result.Ok || result.Op is null)
        {
            Commit(result, note ? "insert note" : "insert");
            return;
        }

        CommitSpeaker(
            new SpeakerEditResult(ReviewEditor.InsertedSpeaker(result.Op, _manifest, SoloClean), result.Op, null),
            "insert");
    }

    private void ApplyText()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        Commit(ReviewEditor.SetText(cue, EditorText), "set_text");
    }

    private void ConfirmHint()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        CommitSpeaker(ReviewEditor.Confirm(cue, Selected?.Hint, SoloClean, _manifest), "confirm", advance: true);
    }

    /// <summary>
    /// Right-click on the Name cell. A nonempty name other than Member is
    /// confirmed as shown. Member or a blank name still confirms the hint.
    /// A cue that already has a speaker decision is left as it is.
    /// </summary>
    public void ConfirmUnconfirmedHint(CueRow row)
    {
        if (row.Cue.Kind == CueKind.Note || row.Reviewed)
        {
            return;
        }

        var shown = ShownSpeakerName(row);
        if (shown is null && (row.Hint is null || string.IsNullOrWhiteSpace(row.Hint.HintName)))
        {
            return;
        }

        if (!ReferenceEquals(Selected, row))
        {
            Selected = row;
        }

        if (shown is not null)
        {
            ApplyPickedSpeaker(shown, row.Cue.Guest);
            return;
        }

        ConfirmHint();
    }

    /// <summary>A name already written on the cue. Member and Note are placeholders.</summary>
    private static string? ShownSpeakerName(CueRow row)
    {
        var name = row.Cue.Name.Trim();
        if (name.Length == 0 || name is "Member" or "Note")
        {
            return null;
        }

        return name;
    }

    private void FixSpeaker()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        var choice = ChosenSpeaker();
        CommitSpeaker(
            ReviewEditor.Fix(cue, choice.Name, SoloClean, Selected?.Hint, _manifest, guest: choice.Guest),
            "fix",
            advance: true);
    }

    private void MarkUnsure()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        CommitSpeaker(ReviewEditor.Unsure(cue, Selected?.Hint), "unsure", advance: true);
    }

    private void SplitSpeakers()
    {
        if (!TryCue(time: true, out var cue))
        {
            return;
        }

        var choice = ChosenSpeaker();
        var first = choice.Name ?? cue.Name;
        CommitSpeaker(SplitKeepingNote(cue, first, choice.Guest, Part2Speaker, secondGuest: false), "split");
    }

    private SpeakerEditResult SplitKeepingNote(EffectiveCue cue, string? first, bool firstGuest, string? second, bool secondGuest)
    {
        var existing = DecisionFor(cue);
        var result = ReviewEditor.SplitSpeakers(
            cue,
            TimelineSeconds(),
            first,
            SoloClean,
            second,
            Part2Solo,
            Part2Text,
            Selected?.Hint,
            _manifest,
            existing?.TextMismatch ?? false,
            firstGuest,
            secondGuest);
        if (result.Decision is null || existing is null || string.IsNullOrWhiteSpace(existing.Note))
        {
            return result;
        }

        return result with { Decision = result.Decision with { Note = existing.Note } };
    }

    private bool Commit(EditResult result, string verb)
    {
        if (!result.Ok || result.Op is null)
        {
            Status = result.Error ?? "Edit was not written.";
            return false;
        }

        if (RefuseStructuralEdit(result.Op))
        {
            return false;
        }

        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return false;
        }

        if (_gestureOpen && !_committingGesture)
        {
            CommitRetimeGesture();
        }

        if (_subtitleStale)
        {
            Status = _subtitleStaleMessage ?? "Refusing to apply the subtitle patch against this ASS.";
            return false;
        }

        var identity = Selected?.Cue.Identity;
        try
        {
            if (_deferWrites)
            {
                QueuePatch(result.Op);
                var deferredWarnings = ApplyShown(result.Op, identity);
                Status = deferredWarnings.Count > 0
                    ? string.Join(" ", deferredWarnings)
                    : $"Wrote {verb} to {ShowPaths.SubtitlePatch}.";
                return true;
            }

            _patches.Append(_showDirectory, result.Op, CurrentExport());
            _ops = _patches.Read(_showDirectory).ToList();
            var warnings = Rebuild(identity, result.Op);
            if (result.Op.Op is PatchOpKind.Purge or PatchOpKind.UndoPurge)
            {
                _decisionsLog.ReplaceCanonical(_showDirectory, CurrentDecisions(), CurrentExport());
            }
            Status = warnings.Count > 0
                ? string.Join(" ", warnings)
                : $"Wrote {verb} to {ShowPaths.SubtitlePatch}.";
            return true;
        }
        catch (Exception ex)
        {
            Status = "Patch was not written. " + ex.Message;
            return false;
        }
    }

    public void ToggleSoloClean()
    {
        if (!IsSpeechSelected || Selected is null)
        {
            return;
        }

        if (!SpeakerCatalog.AllowsSeed(_soloSubject))
        {
            _loadingSolo = true;
            SoloClean = false;
            _loadingSolo = false;
            Status = string.IsNullOrWhiteSpace(_soloSubject)
                ? "Choose a single speaker before marking a seed."
                : $"{_soloSubject} is not an enrollment seed.";
            return;
        }

        SoloClean = !SoloClean;
    }

    /// <summary>
    /// Writes the named speaker now. A pick that resolves to the current hint is a confirm.
    /// Any other pick is a fix. <c>C</c> remains confirm-the-hint.
    /// </summary>
    public void ApplyPickedSpeaker(string? name, bool guest = false, bool advanceInAll = false)
    {
        if (_applyingSpeaker || _restoring || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        if (!TryCue(time: false, out var cue) || cue.Kind == CueKind.Note)
        {
            return;
        }

        var label = SpeakerNames.Resolve(_manifest, name);
        if (guest)
        {
            label = label with { Guest = true };
        }

        var hint = Selected?.Hint;
        var hintSpeaker = hint is null ? null : SpeakerNames.Resolve(_manifest, hint.HintName).Speaker;
        var agrees = hint is not null && !label.Guest && label.Speaker == hintSpeaker;
        _applyingSpeaker = true;
        try
        {
            if (agrees)
            {
                CommitSpeaker(
                    ReviewEditor.Confirm(cue, hint, SoloClean, _manifest),
                    "confirm",
                    advance: true,
                    advanceInAll: advanceInAll);
                return;
            }

            CommitSpeaker(
                ReviewEditor.Fix(cue, label.Speaker, SoloClean, hint, _manifest, guest: label.Guest),
                "fix",
                advance: true,
                advanceInAll: advanceInAll);
        }
        finally
        {
            _applyingSpeaker = false;
        }
    }

    public void AcceptHint(CueRow row)
    {
        if (row.Cue.Kind == CueKind.Note)
        {
            Status = "Notes do not take a speaker.";
            return;
        }

        if (row.Hint?.HintName is not { Length: > 0 } hint)
        {
            Status = "This cue has no hint.";
            return;
        }

        // Selecting the clicked row is how the decision is written. Do not
        // seek there: the jump after the write is the next line in the list.
        if (!ReferenceEquals(Selected, row))
        {
            _suppressSeek = true;
            try
            {
                Selected = row;
            }
            finally
            {
                _suppressSeek = false;
            }
        }

        var label = SpeakerNames.Resolve(_manifest, hint);
        _restoring = true;
        if (Speakers.Contains(label.Speaker))
        {
            SelectedSpeaker = label.Speaker;
        }

        _restoring = false;
        ApplyPickedSpeaker(label.Speaker, label.Guest, advanceInAll: true);
    }

    public void ToggleTextMismatch()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        if (cue.Kind == CueKind.Note)
        {
            Status = "Notes do not take a text mismatch.";
            return;
        }

        var comment = string.IsNullOrWhiteSpace(LineNoteText) ? "text mismatch" : LineNoteText.Trim();
        var existing = DecisionFor(cue);
        var next = !(existing?.TextMismatch ?? false);
        if (existing is not null)
        {
            if (!CommitSpeaker(
                ReviewEditor.SetTextMismatch(existing, next),
                next ? "text mismatch" : "clear text mismatch"))
            {
                return;
            }

            if (next)
            {
                Commit(ReviewEditor.AddNote(cue, comment), "line note");
            }

            return;
        }

        if (!next)
        {
            return;
        }

        var choice = ChosenSpeaker();
        var raw = choice.Name;
        if (string.IsNullOrWhiteSpace(raw) && cue.Name is not ("Member" or "Note" or ""))
        {
            raw = cue.Name;
        }

        var hint = Selected?.Hint;
        var resolved = string.IsNullOrWhiteSpace(raw) ? null : SpeakerNames.Resolve(_manifest, raw).Speaker;
        var hintSpeaker = hint is null ? null : SpeakerNames.Resolve(_manifest, hint.HintName).Speaker;
        SpeakerEditResult created;
        if (hint is not null && (resolved is null || resolved == hintSpeaker))
        {
            created = ReviewEditor.Confirm(cue, hint, SoloClean, _manifest, textMismatch: true);
        }
        else if (!string.IsNullOrWhiteSpace(raw))
        {
            created = ReviewEditor.Fix(cue, raw, SoloClean, hint, _manifest, textMismatch: true, guest: choice.Guest);
        }
        else
        {
            Status = "Pick a speaker before flagging a text mismatch.";
            return;
        }

        if (!CommitSpeaker(created, "text mismatch"))
        {
            return;
        }

        Commit(ReviewEditor.AddNote(cue, comment), "line note");
    }

    private void AddLineNote()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        if (_editingLineIndex is int index)
        {
            var lines = cue.LineNotes;
            if ((uint)index >= (uint)lines.Count)
            {
                _editingLineIndex = null;
                Raise(nameof(LineNoteButton));
                Status = "That line note is no longer on this cue.";
                return;
            }

            var previous = lines[index];
            if (string.IsNullOrWhiteSpace(LineNoteText))
            {
                DeleteLineNoteAt(index);
                return;
            }

            var next = LineNoteText.Trim();
            if (next == previous)
            {
                Status = "Line note unchanged.";
                return;
            }

            if (!Commit(ReviewEditor.DeleteNote(cue, previous, index), "delete line note"))
            {
                return;
            }

            var updated = Selected?.Cue ?? cue;
            Commit(ReviewEditor.AddNote(updated, next), "line note");
            _editingLineIndex = null;
            LineNoteText = "";
            Raise(nameof(LineNoteButton));
            return;
        }

        if (string.IsNullOrWhiteSpace(LineNoteText))
        {
            Status = "Enter the line note.";
            return;
        }

        Commit(ReviewEditor.AddNote(cue, LineNoteText.Trim()), "line note");
        LineNoteText = "";
    }

    private void DeleteArmedLineNote()
    {
        if (_editingLineIndex is int index)
        {
            DeleteLineNoteAt(index);
            return;
        }

        var count = Selected?.Cue.LineNotes.Count ?? 0;
        if (count == 0)
        {
            Status = "This cue has no line note.";
            return;
        }

        DeleteLineNoteAt(count - 1);
    }

    private void DeleteLineNoteAt(int index)
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        var lines = cue.LineNotes;
        if ((uint)index >= (uint)lines.Count)
        {
            Status = "That line note is no longer on this cue.";
            return;
        }

        var comment = lines[index];
        if (!Commit(ReviewEditor.DeleteNote(cue, comment, index), "delete line note"))
        {
            return;
        }

        if (_editingLineIndex == index)
        {
            _editingLineIndex = null;
            LineNoteText = "";
            Raise(nameof(LineNoteButton));
        }

        var mismatch = DecisionFor(cue)?.TextMismatch == true;
        Status = mismatch
            ? "Removed the line note. Text mismatch stays on, and the speaker note was left as it was."
            : $"Removed the line note from {ShowPaths.SubtitlePatch}.";
    }

    private void BeginEditLine(int index)
    {
        if (Selected is null || (uint)index >= (uint)Selected.Cue.LineNotes.Count)
        {
            return;
        }

        _editingLineIndex = index;
        LineNoteText = Selected.Cue.LineNotes[index];
        Raise(nameof(LineNoteButton));
        Status = "Edit the line note, then update it. Clear the box to remove it.";
    }

    private void SaveSpeakerNote()
    {
        if (!TryCue(time: false, out var cue) || cue.Kind == CueKind.Note)
        {
            Status = "Notes do not take a speaker note.";
            return;
        }

        var existing = DecisionFor(cue);
        if (existing is null)
        {
            if (cue.Deleted)
            {
                if (string.IsNullOrWhiteSpace(SpeakerNoteText))
                {
                    Status = "Enter the speaker note.";
                    return;
                }

                CommitSpeaker(
                    ReviewEditor.SpeakerNoteForDeleted(cue, SpeakerNoteText, _manifest, Selected?.Hint),
                    "speaker note");
                return;
            }

            Status = "Save a speaker on this cue before a speaker note.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SpeakerNoteText))
        {
            if (string.IsNullOrWhiteSpace(existing.Note))
            {
                Status = "Enter the speaker note.";
                return;
            }

            DeleteSpeakerNote();
            return;
        }

        var note = SpeakerNoteText.Trim();
        if (note == existing.Note)
        {
            Status = "Speaker note unchanged.";
            return;
        }

        CommitSpeaker(ReviewEditor.SetSpeakerNote(existing, note), "speaker note");
    }

    private void DeleteSpeakerNote()
    {
        if (!TryCue(time: false, out var cue) || cue.Kind == CueKind.Note)
        {
            Status = "Notes do not take a speaker note.";
            return;
        }

        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return;
        }

        if (_speakerStale)
        {
            Status = _speakerStaleMessage ?? "Refusing to apply speaker decisions against this ASS.";
            return;
        }

        var existing = DecisionFor(cue);
        if (existing is null || string.IsNullOrWhiteSpace(existing.Note))
        {
            Status = "This cue has no speaker note.";
            return;
        }

        var identity = cue.Identity;
        try
        {
            if (_deferWrites)
            {
                var deletion = ReviewEditor.DeleteSpeakerNote(existing);
                var cleared = existing with { Note = null };
                QueueSpeaker(cleared, patch: null, historyLine: JsonSerializer.Serialize(deletion, ReviewJson.Options));
                PaintSpeaker(identity, cleared, patch: null);
                SpeakerNoteText = "";
                Status = "Removed the speaker note. The line note and text mismatch were left as they were.";
                return;
            }

            _decisionsLog.AppendNoteDeletion(_showDirectory, existing, CurrentExport());
            _decisions = SpeakerDecisions.LatestByCue(_decisionsLog.Read(_showDirectory));
            var warnings = Rebuild(identity);
            SpeakerNoteText = "";
            Status = warnings.Count > 0
                ? string.Join(" ", warnings)
                : "Removed the speaker note. The line note and text mismatch were left as they were.";
        }
        catch (Exception ex)
        {
            Status = "The speaker note was not removed. " + ex.Message;
        }
    }

    public void SetQueue(CueQueueMode mode)
    {
        if (_queueMode == mode)
        {
            SyncVisible();
            Raise(nameof(QueueLabel));
            return;
        }

        _queueMode = mode;
        SyncVisible();
        Raise(nameof(QueueLabel));
        if (Selected is not null && !VisibleRows.Contains(Selected))
        {
            _restoring = true;
            Selected = VisibleRows.FirstOrDefault();
            _restoring = false;
            RefreshDetail();
        }

        Raise(nameof(CanPurge));
        Raise(nameof(ShowPurgeButton));
        Raise(nameof(DeleteButtonText));
        PurgeCommand.RaiseCanExecuteChanged();
    }

    private bool CommitSpeaker(SpeakerEditResult result, string verb, bool advance = false, bool advanceInAll = false)
    {
        if (!result.Ok || result.Decision is null)
        {
            Status = result.Error ?? "Decision was not written.";
            return false;
        }

        if (RefuseStructuralEdit(result.Patch))
        {
            return false;
        }

        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return false;
        }

        if (_speakerStale)
        {
            Status = _speakerStaleMessage ?? "Refusing to apply speaker decisions against this ASS.";
            return false;
        }

        if (result.Patch is not null && _subtitleStale)
        {
            Status = _subtitleStaleMessage ?? "Refusing to apply the subtitle patch against this ASS.";
            return false;
        }

        var identity = Selected?.Cue.Identity;
        try
        {
            var decision = result.Decision;
            if (string.IsNullOrWhiteSpace(decision.Note)
                && Selected?.Cue is { } current
                && DecisionFor(current)?.Note is { Length: > 0 } kept)
            {
                decision = decision with { Note = kept };
            }

            if (_deferWrites)
            {
                QueueSpeaker(decision, result.Patch, JsonSerializer.Serialize(decision, ReviewJson.Options));
                var deferredWarnings = result.Patch is null || result.Patch.Op == PatchOpKind.SetSpeaker
                    ? PaintSpeaker(identity, decision, result.Patch)
                    : ApplyShown(result.Patch, identity);
                if (advance && (advanceInAll || _queueMode != CueQueueMode.All))
                {
                    AdvanceVisible();
                }

                var deferredCast = decision.OffCast && decision.Speaker is { Length: > 0 } spoken
                    ? " " + OffCastWarning(spoken)
                    : "";
                Status = (deferredWarnings.Count > 0
                    ? string.Join(" ", deferredWarnings)
                    : $"Wrote {verb} to {ShowPaths.SpeakerDecisions}.") + deferredCast;
                return true;
            }

            var export = CurrentExport();
            _decisionsLog.Append(_showDirectory, decision, export);
            if (result.Patch is not null)
            {
                _patches.Append(_showDirectory, result.Patch, export);
            }

            _ops = _patches.Read(_showDirectory).ToList();
            _decisions = SpeakerDecisions.LatestByCue(_decisionsLog.Read(_showDirectory));
            var warnings = Rebuild(identity);
            // A filtered queue already steps to the next visible row. A hint
            // click does that in the full list too. Confirm, fix, and unsure
            // from the buttons still stay put when the list is not filtered.
            if (advance && (advanceInAll || _queueMode != CueQueueMode.All))
            {
                AdvanceVisible();
            }

            var cast = decision.OffCast && decision.Speaker is { Length: > 0 } speaker
                ? " " + OffCastWarning(speaker)
                : "";
            Status = (warnings.Count > 0
                ? string.Join(" ", warnings)
                : $"Wrote {verb} to {ShowPaths.SpeakerDecisions}.") + cast;
            return true;
        }
        catch (Exception ex)
        {
            Status = "The decision was not written. " + ex.Message;
            return false;
        }
    }

    private void LoadCues()
    {
        if (_assPath is null || _showDirectory is null)
        {
            return;
        }

        try
        {
            _assCues.Clear();
            _assCues.AddRange(_assReader.Read(_assPath));
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            ClearCues();
            return;
        }

        _writesEnabled = true;
        _subtitleStale = false;
        _subtitleStaleMessage = null;
        var refusals = new List<string>();
        try
        {
            _ops = _patches.Read(_showDirectory).ToList();
            _collapsed = _deferWrites ? CollapsedLog.From(_ops) : null;
            var stale = DescribeStale(ShowPaths.SubtitlePatch, _patches.ReadHeader(_showDirectory));
            if (stale is not null)
            {
                _ops = [];
                _collapsed = _deferWrites ? CollapsedLog.From(_ops) : null;
                _subtitleStale = true;
                _subtitleStaleMessage = stale;
                refusals.Add(stale);
            }
        }
        catch (Exception ex)
        {
            _ops = [];
            _collapsed = null;
            _writesEnabled = false;
            Status = ex.Message + " Edits are paused until the patch file is fixed.";
        }

        _hintsDisabled = false;
        try
        {
            _hints = _hintSource.Load(_showDirectory);
        }
        catch (HintFormatException ex)
        {
            _hints = [];
            _hintsDisabled = true;
            HintStatus = ex.Message;
        }
        catch (Exception ex)
        {
            _hints = [];
            _hintsDisabled = true;
            HintStatus = "Hints disabled. " + ex.Message;
        }

        _speakerStale = false;
        _speakerStaleMessage = null;
        try
        {
            FillDecisions(_decisionsLog.Read(_showDirectory));
            var stale = DescribeStale(ShowPaths.SpeakerDecisions, _decisionsLog.ReadHeader(_showDirectory));
            if (stale is not null)
            {
                FillDecisions([]);
                _speakerStale = true;
                _speakerStaleMessage = stale;
                refusals.Add(stale);
            }
        }
        catch (Exception ex)
        {
            FillDecisions([]);
            Status = ex.Message;
        }

        NoteIfHistoryAhead();
        var warnings = Rebuild(Selected?.Cue.Identity);
        if (refusals.Count > 0)
        {
            Status = string.Join(" ", refusals);
        }
        else if (_writesEnabled && warnings.Count > 0)
        {
            Status = string.Join(" ", warnings);
        }
        else if (_writesEnabled && !NeedsAssPick)
        {
            Status = $"Loaded {_cues.Count} cues. ASS is read-only.";
        }

        NotifySelection();
    }

    private IReadOnlyList<string> Rebuild(string? reselect, PatchOp? op = null)
    {
        if (op?.Op == PatchOpKind.Undelete && _queueMode == CueQueueMode.Deleted)
        {
            _queueMode = CueQueueMode.All;
            Raise(nameof(QueueMode));
            Raise(nameof(ShowPurgeButton));
        }

        var fold = CueFold.Apply(_assCues, LiveOps());
        lock (_modelGate)
        {
            _cues = fold.Cues.ToList();
            _deleted.Clear();
            _deleted.AddRange(fold.DeletedCues);
            _purged.Clear();
            _purged.AddRange(fold.PurgedCues);
            if (ReferenceEquals(_decisions, _decisionMap))
            {
                ShowDecisionsNoLongerPurgedLocked();
                HideDecisionsForPurgedLocked();
            }
        }

        _spent.Clear();
        foreach (var identity in fold.SpentIdentities)
        {
            _spent.Add(identity);
        }

        _nextOrder = fold.NextOrder;
        var join = HintJoin.Index(_hints, fold.Cues);
        _hintMap = join.ByCanonicalStart;
        if (!_hintsDisabled)
        {
            HintStatus = DescribeHints(_hints.Count, join.DuplicateCount, join.UnmatchedCount);
        }

        RefreshSpeakers();
        _deletedRows.Clear();
        foreach (var cue in _deleted)
        {
            _deletedRows.Add(RowFor(cue));
        }

        ApplyRows(fold.Cues, reselect, op);
        if (_queueMode == CueQueueMode.Deleted && op?.Op == PatchOpKind.UndoPurge)
        {
            var back = _deletedRows.FirstOrDefault(row =>
                (!string.IsNullOrEmpty(op.CueId) && row.Cue.CueId == op.CueId) || row.Cue.Identity == op.Start);
            if (back is not null && !ReferenceEquals(Selected, back))
            {
                Selected = back;
            }
        }
        else if (_queueMode == CueQueueMode.Deleted && reselect is not null)
        {
            var again = _deletedRows.FirstOrDefault(row => row.Cue.Identity == reselect);
            if (again is not null && !ReferenceEquals(Selected, again))
            {
                Selected = again;
            }
            else if (again is null && op?.Op == PatchOpKind.Purge && !ReferenceEquals(Selected, _deletedRows.FirstOrDefault()))
            {
                Selected = _deletedRows.FirstOrDefault();
            }
        }

        if (_speakerDirty && _deferWrites)
        {
            ScheduleCanonical();
        }

        Raise(nameof(DeleteButtonText));
        return fold.Warnings;
    }

    private CueRow RowFor(EffectiveCue cue)
    {
        var decision = DecisionFor(cue);
        var checks = SpeakerCheck.Build(LiveOps(), _decisions);
        return new CueRow(
            cue,
            HintJoin.ForCue(_hintMap, cue),
            checks.Shows(cue),
            SpeakerDecisions.SoloFor(decision, cue),
            decision?.TextMismatch == true,
            decision?.Note);
    }

    private void Archive(EffectiveCue cue)
    {
        var row = RowFor(cue);
        var target = 0;
        while (target < _deletedRows.Count && CompareRow(_deletedRows[target], row) <= 0)
        {
            target++;
        }

        _deleted.Insert(target, cue);
        _deletedRows.Insert(target, row);
    }

    private void RefreshDeletedRow(EffectiveCue cue)
    {
        for (var i = 0; i < _deletedRows.Count; i++)
        {
            var row = _deletedRows[i];
            if (row.Cue.Identity != cue.Identity || row.Cue.SubOrder != cue.SubOrder)
            {
                continue;
            }

            var decision = DecisionFor(cue);
            var checks = SpeakerCheck.Build(LiveOps(), _decisions);
            row.Update(
                cue,
                row.Hint,
                checks.Shows(cue),
                SpeakerDecisions.SoloFor(decision, cue),
                decision?.TextMismatch == true,
                decision?.Note);
            return;
        }
    }

    private IReadOnlyList<string> RestoreDeleted(PatchOp op)
    {
        var warnings = new List<string>();
        EffectiveCue restored;
        lock (_modelGate)
        {
            if (!CueEdit.TryRestore(_cues, _deleted, _spent, op, out restored, warnings))
            {
                return warnings;
            }
        }

        CueRow? row = null;
        for (var i = 0; i < _deletedRows.Count; i++)
        {
            if (_deletedRows[i].Cue.Identity == restored.Identity && _deletedRows[i].Cue.CueId == restored.CueId)
            {
                row = _deletedRows[i];
                _deletedRows.RemoveAt(i);
                break;
            }
        }

        row ??= RowFor(restored);
        var decision = DecisionFor(restored);
        var checks = SpeakerCheck.Build(LiveOps(), _decisions);
        row.Update(
            restored,
            row.Hint ?? HintJoin.ForCue(_hintMap, restored),
            checks.Shows(restored),
            SpeakerDecisions.SoloFor(decision, restored),
            decision?.TextMismatch == true,
            decision?.Note);
        var at = CueEdit.IndexOf(_cues, restored);
        if (at < 0 || at > Rows.Count)
        {
            at = Rows.Count;
        }

        Rows.Insert(at, row);
        if (_queueMode == CueQueueMode.Deleted)
        {
            _queueMode = CueQueueMode.All;
            Raise(nameof(QueueMode));
            Raise(nameof(ShowPurgeButton));
        }

        SyncVisible();
        Follow(row, focus: true, scroll: true);
        RefreshDetail();
        Raise(nameof(DeleteButtonText));
        return warnings;
    }

    private IReadOnlyList<string> PurgeShown(PatchOp op)
    {
        var parked = _queueMode == CueQueueMode.Deleted ? Successor(Selected) : null;
        var warnings = new List<string>();
        EffectiveCue purged;
        var purgedOk = false;
        lock (_modelGate)
        {
            purgedOk = CueEdit.TryPurge(_deleted, _spent, op, out purged, warnings);
            if (purgedOk)
            {
                _purged.Add(purged);
                HideDecisionsForPurgedLocked();
            }
        }

        if (!purgedOk)
        {
            return Rebuild(Selected?.Cue.Identity, op);
        }

        if (parked is not null)
        {
            Selected = parked;
        }
        else if (Selected?.Cue.Identity == purged.Identity)
        {
            Selected = null;
        }

        for (var i = 0; i < _deletedRows.Count; i++)
        {
            if (_deletedRows[i].Cue.Identity == purged.Identity && _deletedRows[i].Cue.CueId == purged.CueId)
            {
                _deletedRows.RemoveAt(i);
                break;
            }
        }

        if (_queueMode == CueQueueMode.Deleted)
        {
            SyncVisible();
        }

        if (_speakerDirty)
        {
            ScheduleCanonical();
        }

        RefreshDetail();
        return warnings;
    }

    private IReadOnlyList<string> UndoPurgeShown(PatchOp op)
    {
        var warnings = new List<string>();
        if (_purged.Count == 0)
        {
            return Rebuild(op.Start, op);
        }

        var top = _purged[^1];
        var sameCue = string.IsNullOrEmpty(op.CueId)
            ? top.Identity == op.Start || AssClock.SameInstant(top.Identity, op.Start)
            : top.CueId == op.CueId;
        if (!sameCue)
        {
            return Rebuild(op.Start, op);
        }

        EffectiveCue restored;
        lock (_modelGate)
        {
            if (!CueEdit.TryUndoPurge(_deleted, _purged, _spent, out restored, warnings))
            {
                return warnings;
            }

            ShowDecisionsNoLongerPurgedLocked();
        }

        var row = RowFor(restored);
        var at = CueEdit.IndexOf(_deleted, restored);
        if (at < 0 || at > _deletedRows.Count)
        {
            at = _deletedRows.Count;
        }

        _deletedRows.Insert(at, row);
        if (_queueMode != CueQueueMode.Deleted)
        {
            _queueMode = CueQueueMode.Deleted;
            Raise(nameof(QueueMode));
            Raise(nameof(ShowPurgeButton));
        }

        SyncVisible();
        Follow(row, focus: true, scroll: true);
        if (_speakerDirty)
        {
            ScheduleCanonical();
        }

        RefreshDetail();
        Raise(nameof(DeleteButtonText));
        return warnings;
    }

    private void HideDecisionsForPurgedLocked()
    {
        if (!ReferenceEquals(_decisions, _decisionMap) || _purged.Count == 0)
        {
            return;
        }

        foreach (var pair in _decisionMap.ToList())
        {
            if (!CoversOnlyPurged(pair.Value))
            {
                continue;
            }

            _decisionMap.Remove(pair.Key);
            _decisionOrder.Remove(pair.Key);
            _hiddenDecisions[pair.Key] = pair.Value;
            _speakerDirty = true;
        }

        _decisions = _decisionMap;
    }

    private void ShowDecisionsNoLongerPurgedLocked()
    {
        if (!ReferenceEquals(_decisions, _decisionMap) || _hiddenDecisions.Count == 0)
        {
            return;
        }

        foreach (var pair in _hiddenDecisions.ToList())
        {
            if (CoversOnlyPurged(pair.Value))
            {
                continue;
            }

            _hiddenDecisions.Remove(pair.Key);
            RememberDecision(pair.Value);
            _speakerDirty = true;
        }
    }

    private bool CoversOnlyPurged(SpeakerDecision decision)
    {
        if (_purged.Count == 0)
        {
            return false;
        }

        if (decision.Parts is { Count: > 0 } parts)
        {
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part.CueId) || _purged.All(cue => cue.CueId != part.CueId))
                {
                    return false;
                }
            }

            return true;
        }

        foreach (var cue in _purged)
        {
            if (!string.IsNullOrEmpty(decision.CueId) && !string.IsNullOrEmpty(cue.CueId))
            {
                if (decision.CueId == cue.CueId)
                {
                    return true;
                }

                continue;
            }

            if (decision.CueStart == cue.Identity || AssClock.SameInstant(decision.CueStart, cue.Identity))
            {
                return true;
            }
        }

        return false;
    }

    private List<SpeakerDecision> CurrentDecisions()
    {
        lock (_modelGate)
        {
            return _decisions.Values.ToList();
        }
    }

    private void ApplyRows(IReadOnlyList<EffectiveCue> cues, string? reselect, PatchOp? op = null)
    {
        Dictionary<string, Queue<CueRow>> pool = [with(capacity: Rows.Count)];
        foreach (var row in Rows)
        {
            if (!pool.TryGetValue(row.Cue.Identity, out var queue))
            {
                queue = new Queue<CueRow>();
                pool.Add(row.Cue.Identity, queue);
            }

            queue.Enqueue(row);
        }

        var next = new List<CueRow>(cues.Count);
        var checks = SpeakerCheck.Build(LiveOps(), _decisions);
        foreach (var cue in cues)
        {
            var hint = HintJoin.ForCue(_hintMap, cue);
            var decision = DecisionFor(cue);
            var reviewed = checks.Shows(cue);
            var solo = SpeakerDecisions.SoloFor(decision, cue);
            var mismatch = decision?.TextMismatch == true;
            if (pool.TryGetValue(cue.Identity, out var queue) && queue.Count > 0)
            {
                var row = queue.Dequeue();
                row.Update(cue, hint, reviewed, solo, mismatch, decision?.Note);
                next.Add(row);
            }
            else
            {
                next.Add(new CueRow(cue, hint, reviewed, solo, mismatch, decision?.Note));
            }
        }

        var structure = next.Count != Rows.Count;
        if (!structure)
        {
            for (var i = 0; i < next.Count; i++)
            {
                if (!ReferenceEquals(next[i], Rows[i]))
                {
                    structure = true;
                    break;
                }
            }
        }

        if (!structure)
        {
            SyncVisible();
            RefreshDetail();
            return;
        }

        RowsStructureChanging?.Invoke(this, EventArgs.Empty);
        var keep = _selected;
        var parked = op?.Op == PatchOpKind.Delete ? Successor(keep) : null;
        if (parked is not null)
        {
            Selected = parked;
            keep = parked;
        }

        _restoring = true;
        AlignRows(next);
        if (keep is not null && !Rows.Contains(keep))
        {
            keep = reselect is null ? null : Rows.FirstOrDefault(row => row.Cue.Identity == reselect);
            keep ??= parked;
        }

        if (_lastActive is not null && !Rows.Contains(_lastActive))
        {
            _lastActive = null;
        }

        SyncVisible();
        RestoreSelection(keep);
        _restoring = false;
        if (_selected is null)
        {
            EditorText = "";
        }

        RefreshDetail();
        RowsStructureChanged?.Invoke(this, EventArgs.Empty);
        Settle(op, keep);
    }

    private void AlignRows(List<CueRow> next) => Align(Rows, next);

    /// <summary>
    /// Makes <paramref name="rows"/> match <paramref name="next"/> without taking the selected row out.
    /// A row that is leaving is removed at the index where it sits, so the grid gets one Remove there.
    /// A row that is only changing place is not removed: this DataGrid ignores
    /// <see cref="ObservableCollection{T}.Move"/>, and removing the selected row makes it select the last row.
    /// Neighbors are what get removed and inserted, which slides the selected row into its new index.
    /// </summary>
    private void Align(ObservableCollection<CueRow> rows, List<CueRow> next)
    {
        var wanted = new HashSet<CueRow>(next, ReferenceEqualityComparer.Instance);
        var pinned = _selected is not null && wanted.Contains(_selected) ? _selected : null;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(rows[i]))
            {
                rows.RemoveAt(i);
            }
        }

        var budget = next.Count * next.Count + 1;
        for (var i = 0; i < next.Count; i++)
        {
            if (--budget < 0)
            {
                break;
            }

            if (i < rows.Count && ReferenceEquals(rows[i], next[i]))
            {
                continue;
            }

            var existing = RowIndex(rows, next[i]);
            if (existing < 0)
            {
                rows.Insert(i, next[i]);
                continue;
            }

            if (!ReferenceEquals(rows[existing], pinned))
            {
                var item = rows[existing];
                rows.RemoveAt(existing);
                rows.Insert(i, item);
                continue;
            }

            // The selected row belongs here and is further down. Slide the other row past it.
            var displaced = rows[i];
            rows.RemoveAt(i);
            var pinnedAt = RowIndex(rows, pinned!);
            rows.Insert(pinnedAt < 0 ? i : pinnedAt + 1, displaced);
            i--;
        }
    }

    private void SyncVisible()
    {
        if (_queueMode == CueQueueMode.Deleted)
        {
            Align(VisibleRows, [.. _deletedRows]);
            Raise(nameof(QueueLabel));
            Raise(nameof(DeleteButtonText));
            return;
        }

        var indexes = CueQueue.VisibleIndexes(
            _cues,
            cue => HintJoin.ForCue(_hintMap, cue),
            _queueMode,
            _manifest?.Id ?? _showDirectory ?? "show");
        var next = new List<CueRow>(indexes.Count);
        foreach (var index in indexes)
        {
            if ((uint)index < (uint)Rows.Count)
            {
                next.Add(Rows[index]);
            }
        }

        Align(VisibleRows, next);
        Raise(nameof(QueueLabel));
    }

    private void AdvanceVisible()
    {
        if (Selected is null)
        {
            return;
        }

        var index = -1;
        for (var i = 0; i < VisibleRows.Count; i++)
        {
            if (ReferenceEquals(VisibleRows[i], Selected))
            {
                index = i;
                break;
            }
        }

        if (index >= 0 && index + 1 < VisibleRows.Count)
        {
            Selected = VisibleRows[index + 1];
        }
    }

    private SpeakerDecision? DecisionFor(EffectiveCue cue) =>
        SpeakerDecisions.ForLine(_decisions, cue);

    /// <summary>
    /// A deleted line keeps its notes. Other edits wait until it is restored.
    /// </summary>
    private bool RefuseStructuralEdit(PatchOp? patch)
    {
        if (Selected?.Cue.Deleted != true || patch is null)
        {
            return false;
        }

        if (patch.Op is PatchOpKind.Note or PatchOpKind.DeleteNote or PatchOpKind.Undelete or PatchOpKind.Purge or PatchOpKind.UndoPurge)
        {
            return false;
        }

        var sameCue = (!string.IsNullOrEmpty(patch.CueId) && patch.CueId == Selected.Cue.CueId)
            || patch.Start == Selected.Cue.Identity;
        if (!sameCue)
        {
            return false;
        }

        Status = "Restore the line before changing it. Notes can be edited while it is deleted.";
        return true;
    }

    private void ApplySoloFromRow(CueRow? row)
    {
        var decision = row is null ? null : DecisionFor(row.Cue);
        if (decision?.Action is ConfirmSpeaker or FixedSpeaker && !string.IsNullOrWhiteSpace(decision.Name))
        {
            RememberSpeaker(decision.Name, decision.Guest);
            SetSoloSubject(decision.Name, decision.SoloClean);
            return;
        }

        if (decision is not null && SpeakerDecisions.PartFor(decision, row!.Cue) is { } part)
        {
            RememberSpeaker(part.Name, part.Guest);
            SetSoloSubject(part.Name, part.SoloClean);
            return;
        }

        SetSoloSubject(SuggestedSpeaker(row), saved: false);
    }

    private void RememberSpeaker(string name, bool guest = false)
    {
        _restoring = true;
        if (guest || name.StartsWith("Guest:", StringComparison.Ordinal))
        {
            GuestText = name.StartsWith("Guest:", StringComparison.Ordinal)
                ? name["Guest:".Length..]
                : name;
        }
        else if (Speakers.Contains(name))
        {
            GuestText = "";
            SelectedSpeaker = name;
        }

        _restoring = false;
    }

    private void SetSoloSubject(string? speaker, bool saved)
    {
        _soloSubject = speaker;
        _loadingSolo = true;
        SoloClean = SpeakerCatalog.AllowsSeed(speaker) && saved;
        _loadingSolo = false;
        Raise(nameof(SoloEnabled));
    }

    /// <summary>
    /// Points solo at a newly chosen name without turning the checkbox on.
    /// A name that cannot be a seed clears it.
    /// </summary>
    private void RetargetSolo(string? speaker)
    {
        _soloSubject = speaker;
        if (!SpeakerCatalog.AllowsSeed(speaker))
        {
            _loadingSolo = true;
            SoloClean = false;
            _loadingSolo = false;
        }

        Raise(nameof(SoloEnabled));
    }

    private void PersistSolo(bool value)
    {
        if (!IsSpeechSelected || Selected is null)
        {
            return;
        }

        var decision = DecisionFor(Selected.Cue);
        if (decision is null)
        {
            Status = value
                ? "Solo clean is on. It is saved with the next speaker action."
                : "Solo clean is off. It is saved with the next speaker action.";
            return;
        }

        var result = ReviewEditor.SetSolo(Selected.Cue, decision, _soloSubject, value);
        if (!result.Ok)
        {
            Status = result.Error ?? "Solo clean was not written.";
            return;
        }

        CommitSpeaker(result, "solo clean");
    }

    private void MoveDisplayedRow(CueRow row)
    {
        var rowsFrom = RowIndex(Rows, row);
        var visibleFrom = RowIndex(VisibleRows, row);
        var rowsTarget = rowsFrom < 0 ? -1 : RowTarget(Rows, row);
        var visibleTarget = visibleFrom < 0 ? -1 : RowTarget(VisibleRows, row);
        if ((rowsFrom < 0 || rowsFrom == rowsTarget) && (visibleFrom < 0 || visibleFrom == visibleTarget))
        {
            return;
        }

        var keep = _selected;
        RowsStructureChanging?.Invoke(this, EventArgs.Empty);
        _restoring = true;
        if (rowsFrom >= 0 && rowsFrom != rowsTarget)
        {
            var next = Rows.ToList();
            next.RemoveAt(rowsFrom);
            next.Insert(rowsTarget, row);
            Align(Rows, next);
        }

        if (visibleFrom >= 0 && visibleFrom != visibleTarget)
        {
            var next = VisibleRows.ToList();
            next.RemoveAt(visibleFrom);
            next.Insert(visibleTarget, row);
            Align(VisibleRows, next);
        }

        RestoreSelection(keep);
        _restoring = false;
        RowsStructureChanged?.Invoke(this, EventArgs.Empty);
        Follow(row, focus: false, scroll: true);
    }

    private static int RowIndex(ObservableCollection<CueRow> rows, CueRow row)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (ReferenceEquals(rows[i], row))
            {
                return i;
            }
        }

        return -1;
    }

    private static int RowTarget(ObservableCollection<CueRow> rows, CueRow row)
    {
        var target = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            if (ReferenceEquals(rows[i], row))
            {
                continue;
            }

            if (CompareRow(rows[i], row) <= 0)
            {
                target++;
            }
        }

        return target;
    }

    private static int CompareRow(CueRow left, CueRow right)
    {
        var byStart = left.Cue.DisplayStartSeconds.CompareTo(right.Cue.DisplayStartSeconds);
        if (byStart != 0)
        {
            return byStart;
        }

        var byOrder = left.Cue.Order.CompareTo(right.Cue.Order);
        if (byOrder != 0)
        {
            return byOrder;
        }

        return left.Cue.SubOrder.CompareTo(right.Cue.SubOrder);
    }

    private IReadOnlyList<string> ApplyShown(PatchOp op, string? reselect)
    {
        if (op.Op is PatchOpKind.Note or PatchOpKind.DeleteNote)
        {
            var noteWarnings = new List<string>();
            EffectiveCue updated;
            var applied = false;
            lock (_modelGate)
            {
                applied = CueEdit.TryApplyToDeleted(_deleted, op, out updated, noteWarnings);
            }

            if (applied)
            {
                RefreshDeletedRow(updated);
                RefreshDetail();
                return noteWarnings;
            }
        }

        if (op.Op == PatchOpKind.Undelete)
        {
            return RestoreDeleted(op);
        }

        if (op.Op == PatchOpKind.Purge)
        {
            return PurgeShown(op);
        }

        if (op.Op == PatchOpKind.UndoPurge)
        {
            return UndoPurgeShown(op);
        }

        CueEditResult edit;
        lock (_modelGate)
        {
            edit = CueEdit.Apply(_cues, _spent, op, ref _nextOrder);
        }

        if (edit.Refold)
        {
            return Rebuild(reselect, op);
        }

        var anchor = _selected;
        CueRow? parked = null;
        if (op.Op == PatchOpKind.Delete)
        {
            parked = Successor(anchor);
            if (parked is not null)
            {
                Selected = parked;
            }
        }

        var keep = parked ?? _selected;
        if (edit.Removed.Count > 0)
        {
            var gone = new HashSet<string>(edit.Removed, StringComparer.Ordinal);
            for (var i = Rows.Count - 1; i >= 0; i--)
            {
                if (gone.Contains(Rows[i].Cue.Identity))
                {
                    Rows.RemoveAt(i);
                }
            }
        }

        if (edit.ArchivedCues.Count > 0)
        {
            foreach (var cue in edit.ArchivedCues)
            {
                Archive(cue);
            }

            if (_queueMode == CueQueueMode.Deleted)
            {
                SyncVisible();
            }
        }

        var newName = false;
        foreach (var cue in edit.Upserts)
        {
            var row = FindShown(cue);
            var decision = DecisionFor(cue);
            var reviewed = ReviewedFor(op, cue, row, decision);
            var solo = SpeakerDecisions.SoloFor(decision, cue);
            var hint = row?.Hint ?? HintJoin.ForCue(_hintMap, cue);
            if (row is null)
            {
                Rows.Add(new CueRow(cue, hint, reviewed, solo, decision?.TextMismatch == true, decision?.Note));
            }
            else
            {
                row.Update(cue, hint, reviewed, solo, decision?.TextMismatch == true, decision?.Note);
            }

            if (cue.Name.Length > 0 && !Speakers.Contains(cue.Name))
            {
                newName = true;
            }
        }

        if (newName)
        {
            RefreshSpeakers();
        }

        var reorder = edit.Removed.Count > 0
            || op.Op is PatchOpKind.Retime or PatchOpKind.Split or PatchOpKind.Merge or PatchOpKind.Insert;
        if (reorder)
        {
            PlaceShownRows();
            SyncVisible();
        }
        if (keep is not null && !Rows.Contains(keep))
        {
            keep = reselect is null ? null : Rows.FirstOrDefault(row => row.Cue.Identity == reselect);
        }

        Settle(op, keep ?? anchor);
        RefreshDetail();
        Raise(nameof(DeleteButtonText));
        return edit.Warnings;
    }

    /// <summary>
    /// The next visible line, or the previous one when <paramref name="row"/> is the last line.
    /// </summary>
    private CueRow? Successor(CueRow? row)
    {
        if (row is null)
        {
            return null;
        }

        var list = VisibleRows.Contains(row) ? (IReadOnlyList<CueRow>)VisibleRows : Rows;
        var index = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], row))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return null;
        }

        if (index + 1 < list.Count)
        {
            return list[index + 1];
        }

        return index > 0 ? list[index - 1] : null;
    }

    private void Settle(PatchOp? op, CueRow? keep)
    {
        if (op is null || !TracksCaret(op.Op))
        {
            return;
        }

        var row = op.Op switch
        {
            PatchOpKind.Delete => keep is not null && Rows.Contains(keep) ? keep : null,
            PatchOpKind.Split => Shown(op.Start, 0) ?? keep,
            PatchOpKind.Merge => Shown(op.Start, 0) ?? keep,
            PatchOpKind.Insert => Shown(op.Start, 0),
            PatchOpKind.UndoDelete or PatchOpKind.Undelete => Shown(op.Start, 0),
            PatchOpKind.UndoMerge => (string.IsNullOrEmpty(op.WithStart) ? null : Shown(op.WithStart, 0)) ?? Shown(op.Start, 0),
            PatchOpKind.Retime => keep is not null && Rows.Contains(keep) ? keep : Shown(op.Start, 0),
            _ => null,
        };
            if (row is not null)
            {
                var scroll = op.Op is PatchOpKind.Insert or PatchOpKind.UndoDelete or PatchOpKind.Undelete or PatchOpKind.UndoMerge or PatchOpKind.Retime;
                Follow(row, focus: true, scroll);
            }
        }

    private static bool TracksCaret(PatchOpKind op) => op is
        PatchOpKind.Delete or PatchOpKind.Split or PatchOpKind.Merge or PatchOpKind.Insert
        or PatchOpKind.Retime or PatchOpKind.UndoDelete or PatchOpKind.Undelete or PatchOpKind.UndoMerge;

    private CueRow? Shown(string? identity, int subOrder)
    {
        if (string.IsNullOrEmpty(identity))
        {
            return null;
        }

        for (var i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Cue.Identity == identity && Rows[i].Cue.SubOrder == subOrder)
            {
                return Rows[i];
            }
        }

        for (var i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Cue.Identity == identity)
            {
                return Rows[i];
            }
        }

        return null;
    }

    private void Follow(CueRow row, bool focus, bool scroll)
    {
        if (!ReferenceEquals(_selected, row))
        {
            Selected = row;
        }
        else
        {
            Raise(nameof(DeleteButtonText));
        }

        RowFollowed?.Invoke(this, new RowFollow(row, focus, scroll));
    }

    private bool ReviewedFor(PatchOp op, EffectiveCue cue, CueRow? row, SpeakerDecision? decision)
    {
        if (cue.Kind != CueKind.Speech)
        {
            return false;
        }

        if (decision is not null || op.Op == PatchOpKind.Split)
        {
            return true;
        }

        if (op.Op == PatchOpKind.Insert && !string.IsNullOrWhiteSpace(cue.Name))
        {
            return true;
        }

        if (op.Op == PatchOpKind.Merge
            && !string.IsNullOrWhiteSpace(op.WithStart)
            && SpeakerDecisions.ForCue(_decisions, op.WithStart) is not null)
        {
            return true;
        }

        return row?.Reviewed ?? false;
    }

    /// <summary>
    /// Moves the rows that a retime or a structural edit displaced.
    /// Rows stay paired with <see cref="_cues"/> by index so the queue filter can address them.
    /// </summary>
    private void PlaceShownRows()
    {
        Dictionary<string, CueRow> byKey = [with(capacity: Rows.Count)];
        foreach (var row in Rows)
        {
            byKey[row.Cue.Identity + "\n" + row.Cue.SubOrder] = row;
        }

        var next = new List<CueRow>(_cues.Count);
        foreach (var cue in _cues)
        {
            if (byKey.TryGetValue(cue.Identity + "\n" + cue.SubOrder, out var row))
            {
                next.Add(row);
            }
        }

        Align(Rows, next);
    }

    private CueRow? FindShown(EffectiveCue cue)
    {
        for (var i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Cue.Identity == cue.Identity && Rows[i].Cue.SubOrder == cue.SubOrder)
            {
                return Rows[i];
            }
        }

        return null;
    }

    private void RestoreSelection(CueRow? keep)
    {
        if (!ReferenceEquals(_selected, keep))
        {
            _selected = keep;
            Raise(nameof(Selected));
        }

        Raise(nameof(DeleteButtonText));
    }

    private ExportContext CurrentExport()
    {
        string? hints = null;
        string? hintsHash = null;
        if (_showDirectory is not null)
        {
            hints = _hintSource.LoadedRelativePath(_showDirectory);
            if (hints is not null)
            {
                var absolute = Path.Combine(_showDirectory, hints);
                if (File.Exists(absolute))
                {
                    if (!string.Equals(_hashHintsPath, absolute, StringComparison.Ordinal))
                    {
                        _hashHintsPath = absolute;
                        _hashHints = HintsFingerprint.Sha256Hex(absolute);
                    }

                    hintsHash = _hashHints;
                }
            }
        }

        string? assHash = null;
        if (_assPath is not null && File.Exists(_assPath))
        {
            if (!string.Equals(_hashAssPath, _assPath, StringComparison.Ordinal))
            {
                _hashAssPath = _assPath;
                _hashAss = HintsFingerprint.Sha256Hex(_assPath);
            }

            assHash = _hashAss;
        }

        string[] order;
        lock (_modelGate)
        {
            order = _cues.Select(cue => cue.Identity).ToArray();
        }

        return new ExportContext
        {
            ShowId = _manifest?.Id,
            AssFile = _manifest?.Ass ?? (_assPath is null ? null : Path.GetFileName(_assPath)),
            AssSha256 = assHash,
            HintsFile = hints,
            HintsSha256 = hintsHash,
            CueOrder = order,
        };
    }

    private string? DescribeStale(string which, ExportHeader? header)
    {
        if (header?.AssSha256 is not { Length: > 0 } expected || _assPath is null || !File.Exists(_assPath))
        {
            return null;
        }

        var actual = HintsFingerprint.Sha256Hex(_assPath);
        if (string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var file = string.IsNullOrWhiteSpace(header.AssFile) ? "a different ASS" : header.AssFile;
        return $"Refusing to apply {which}: they were made against {file} ({expected}), this ASS is {actual}.";
    }

    private void WarnIfOffCast(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(_guestText) || SpeakerCatalog.InCast(_manifest, name))
        {
            return;
        }

        Status = OffCastWarning(name);
    }

    private static string OffCastWarning(string name) =>
        $"{name} is not in the show cast. Use the Guest box if they are a guest.";

    private static string? SuggestedSpeaker(CueRow? row)
    {
        if (row is null)
        {
            return null;
        }

        if (row.Hint?.HintName is { Length: > 0 } hint)
        {
            return hint;
        }

        return row.Cue.Name is "Member" or "Note" or "" ? null : row.Cue.Name;
    }

    private void RequestSeek(double seconds)
    {
        if (_inRequestSeek)
        {
            _queuedSeek = seconds;
            return;
        }

        if (_seekTarget is double pending
            && Math.Abs(pending - seconds) < 0.0005
            && _time.GetElapsedTime(_seekIssuedAt) < TimeSpan.FromMilliseconds(250))
        {
            return;
        }

        _inRequestSeek = true;
        try
        {
            _seekTarget = seconds;
            _seekIssuedAt = _time.GetTimestamp();
            PlayerTrace.Write("app", FormattableString.Invariant($"seek target_ms={Milliseconds(seconds)}"));
            ShowPlayhead(seconds);
            _clock.Seek(seconds);
            if (_queuedSeek is double queued)
            {
                _queuedSeek = null;
                if (Math.Abs(queued - seconds) >= 0.0005)
                {
                    _inRequestSeek = false;
                    RequestSeek(queued);
                }
            }
        }
        finally
        {
            _inRequestSeek = false;
        }
    }

    private void ShowPlayhead(double seconds)
    {
        SuppressSliderSeek = true;
        SeekSeconds = seconds;
        SuppressSliderSeek = false;
        PlayheadText = AssClock.FromSeconds(seconds);
    }

    private double TimelineSeconds()
    {
        if (!_hasVideo)
        {
            return 0;
        }

        if (_seekTarget is double target && !SeekArrived(_clock.PositionSeconds, target))
        {
            return target;
        }

        return _clock.PositionSeconds;
    }

    private bool SeekArrived(double reported, double target)
    {
        if (Math.Abs(reported - target) <= 0.4)
        {
            return true;
        }

        // While paused, LibVLC keeps reporting the pre-seek time. The settle
        // timeout would drop the target and the playhead would snap backward.
        if (!_clock.IsPlaying)
        {
            return false;
        }

        return _time.GetElapsedTime(_seekIssuedAt) >= TimeSpan.FromMilliseconds(700);
    }

    private void RefreshSpeakers()
    {
        var keep = SelectedSpeaker;
        var names = SpeakerCatalog.PickerEntries(_manifest, _assCues.Select(cue => cue.Name));
        Speakers.Clear();
        SpeakerLabels.Clear();
        foreach (var name in names)
        {
            Speakers.Add(name);
        }

        foreach (var pair in SpeakerNames.PickerLabels(_manifest))
        {
            SpeakerLabels[pair.Key] = pair.Value;
        }

        SelectedSpeaker = keep is not null && Speakers.Contains(keep) ? keep : null;
    }

    private void RefreshDetail()
    {
        if (Selected is null)
        {
            Detail = "Select a cue.";
            RefreshSavedNotes();
            return;
        }

        var cue = Selected.Cue;
        var shownName = cue.NameMissing ? "(no name)" : cue.Guest ? $"{cue.Name} (guest)" : cue.Name;
        var lines = new List<string>
        {
            $"{cue.DisplayStart}–{cue.DisplayEnd}  {cue.Style}  Name: {shownName}",
        };
        lines.Add(string.IsNullOrWhiteSpace(cue.Notes)
            ? "Line note → Subtitleist: none"
            : "Line note → Subtitleist: " + cue.Notes);
        var speakerNote = DecisionFor(cue)?.Note;
        lines.Add(string.IsNullOrWhiteSpace(speakerNote)
            ? "Speaker note → Diarizer: none"
            : "Speaker note → Diarizer: " + speakerNote);

        if (cue.Kind == CueKind.Speech && !cue.Guest && !cue.NameMissing && !SpeakerCatalog.InCast(_manifest, cue.Name))
        {
            lines.Add(OffCastWarning(cue.Name));
        }
        if (Selected.UntouchedMember)
        {
            lines.Add("Unreviewed Member. C confirms the hint. A reviewed line has a check.");
        }
        if (Selected.Hint is { } hint)
        {
            lines.Add($"Hint: {hint.HintName} ({hint.Confidence.ToString().ToLowerInvariant()})");
            if (!string.IsNullOrWhiteSpace(hint.RunnerUp))
            {
                lines.Add("Runner-up: " + hint.RunnerUp);
            }

            if (!string.IsNullOrWhiteSpace(hint.JaText))
            {
                lines.Add("JA: " + hint.JaText);
            }

            lines.Add(FormattableString.Invariant($"cos {hint.TopCos:0.###}   margin {hint.Margin:0.###}"));
            lines.Add($"segment {hint.Segment}   current tag {hint.CurrentTag}");
        }
        else
        {
            lines.Add("No hint for this cue.");
        }

        var decision = DecisionFor(cue);
        lines.Add(decision is null
            ? "No speaker decision yet."
            : "Latest decision: " + Describe(decision));
        if (!string.IsNullOrWhiteSpace(MemberWarning))
        {
            lines.Add(MemberWarning);
        }

        Detail = string.Join('\n', lines);
        RefreshSavedNotes();
    }

    private void RefreshSavedNotes()
    {
        var lines = Selected?.Cue.LineNotes ?? [];
        LineNotes.Clear();
        for (var i = 0; i < lines.Count; i++)
        {
            var index = i;
            LineNotes.Add(new SavedNote(lines[i], () => BeginEditLine(index), () => DeleteLineNoteAt(index)));
        }

        SpeakerNotes.Clear();
        if (Selected is { Cue.Kind: CueKind.Speech } row)
        {
            var note = DecisionFor(row.Cue)?.Note;
            if (!string.IsNullOrWhiteSpace(note))
            {
                SpeakerNotes.Add(new SavedNote(note, BeginEditSpeaker, DeleteSpeakerNote));
            }
        }
    }

    private void BeginEditSpeaker()
    {
        if (SpeakerNotes.Count == 0)
        {
            return;
        }

        SpeakerNoteText = SpeakerNotes[0].Text;
        Status = "Edit the speaker note, then save it. Clear the box and save to remove it.";
    }

    private static long Milliseconds(double seconds) =>
        (long)Math.Round(Math.Max(0, seconds) * 1000.0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Writes queued history lines and the coalesced canonical files.
    /// Save &amp; export, closing the window, and opening another show call this first.
    /// </summary>
    public void FlushWrites()
    {
        if (!_deferWrites || _writes is null)
        {
            return;
        }

        _canonicalDelay?.Cancel();
        EnqueueCanonical();
        try
        {
            _writes.Flush();
        }
        catch (Exception ex)
        {
            Status = "Review file was not written. " + ex.Message;
            throw;
        }
    }

    private void OnWriteFailed(string message)
    {
        void Apply() => Status = message;
        if (_ui is not null)
        {
            _ui.Post(_ => Apply(), null);
        }
        else
        {
            Apply();
        }
    }

    private void FillDecisions(IReadOnlyList<SpeakerDecision> decisions)
    {
        lock (_modelGate)
        {
            _decisionMap.Clear();
            _decisionOrder.Clear();
            _hiddenDecisions.Clear();
            foreach (var decision in decisions)
            {
                _decisionMap[decision.CueStart] = decision;
                _decisionOrder.Add(decision.CueStart);
            }

            _decisions = _decisionMap;
        }
    }

    private void QueuePatch(PatchOp op)
    {
        var line = JsonSerializer.Serialize(op, ReviewJson.Options);
        lock (_modelGate)
        {
            RememberPatch(op);
            _writes!.AppendLine(PatchHistoryPath(), line);
            _patchDirty = true;
        }

        ScheduleCanonical();
    }

    private void QueueSpeaker(SpeakerDecision decision, PatchOp? patch, string historyLine)
    {
        lock (_modelGate)
        {
            RememberDecision(decision);
            _writes!.AppendLine(SpeakerHistoryPath(), historyLine);
            _speakerDirty = true;
            if (patch is not null)
            {
                RememberPatch(patch);
                _writes.AppendLine(PatchHistoryPath(), JsonSerializer.Serialize(patch, ReviewJson.Options));
                _patchDirty = true;
            }
        }

        ScheduleCanonical();
    }

    private void RememberDecision(SpeakerDecision decision)
    {
        _decisionMap[decision.CueStart] = decision;
        _decisionOrder.Remove(decision.CueStart);
        _decisionOrder.Add(decision.CueStart);
        _decisions = _decisionMap;
    }

    private void RememberPatch(PatchOp op)
    {
        if (_collapsed is not null)
        {
            _collapsed.Add(op);
            return;
        }

        _ops = PatchCollapse.Latest([.. _ops, op]).ToList();
    }

    private List<PatchOp> LiveOps() => _collapsed?.Materialize() ?? _ops;

    private void ScheduleCanonical()
    {
        _canonicalDelay?.Cancel();
        _canonicalDelay = new CancellationTokenSource();
        var token = _canonicalDelay.Token;
        _ = DelayCanonical(token);
    }

    private async Task DelayCanonical(CancellationToken token)
    {
        try
        {
            await Task.Delay(200, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_ui is not null)
        {
            _ui.Post(_ => EnqueueCanonical(), null);
        }
        else
        {
            EnqueueCanonical();
        }
    }

    private void EnqueueCanonical()
    {
        if (_writes is null || _showDirectory is null)
        {
            return;
        }

        List<SpeakerDecision>? speakers = null;
        List<PatchOp>? ops = null;
        ExportContext context;
        var directory = _showDirectory;
        lock (_modelGate)
        {
            if (!_speakerDirty && !_patchDirty)
            {
                return;
            }

            context = CurrentExport();
            if (_speakerDirty)
            {
                speakers = [];
                foreach (var key in _decisionOrder)
                {
                    if (_decisionMap.TryGetValue(key, out var decision))
                    {
                        speakers.Add(decision);
                    }
                }

                _speakerDirty = false;
            }

            if (_patchDirty)
            {
                ops = LiveOps();
                _patchDirty = false;
            }
        }

        if (speakers is not null)
        {
            _writes.Rewrite(Path.Combine(directory, ShowPaths.SpeakerDecisions), _decisionsLog.CanonicalLines(speakers, context));
        }

        if (ops is not null)
        {
            _writes.Rewrite(Path.Combine(directory, ShowPaths.SubtitlePatch), SubtitlePatchLog.CanonicalLines(PatchCollapse.Canonical(ops), context));
        }
    }

    private void NoteIfHistoryAhead()
    {
        if (!_deferWrites || _showDirectory is null)
        {
            return;
        }

        var speaker = HistoryAhead(ShowPaths.SpeakerHistory, ShowPaths.SpeakerDecisions);
        var patch = HistoryAhead(ShowPaths.SubtitleHistory, ShowPaths.SubtitlePatch);
        lock (_modelGate)
        {
            if (speaker)
            {
                _speakerDirty = true;
            }

            if (patch)
            {
                _patchDirty = true;
            }
        }

        if (speaker || patch)
        {
            ScheduleCanonical();
        }
    }

    private bool HistoryAhead(string historyRelative, string canonicalRelative)
    {
        var history = Path.Combine(_showDirectory!, historyRelative);
        var canonical = Path.Combine(_showDirectory!, canonicalRelative);
        if (!File.Exists(history) || new FileInfo(history).Length == 0)
        {
            return false;
        }

        if (!File.Exists(canonical))
        {
            return true;
        }

        return File.GetLastWriteTimeUtc(history) > File.GetLastWriteTimeUtc(canonical);
    }

    private string SpeakerHistoryPath() => Path.Combine(_showDirectory!, ShowPaths.SpeakerHistory);

    private string PatchHistoryPath() => Path.Combine(_showDirectory!, ShowPaths.SubtitleHistory);

    private IReadOnlyList<string> PaintSpeaker(string? identity, SpeakerDecision decision, PatchOp? patch)
    {
        if (identity is null)
        {
            RefreshDetail();
            return [];
        }

        CueRow? row = null;
        var deletedRow = false;
        for (var i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Cue.Identity == identity)
            {
                row = Rows[i];
                break;
            }
        }

        if (row is null)
        {
            for (var i = 0; i < _deletedRows.Count; i++)
            {
                if (_deletedRows[i].Cue.Identity == identity)
                {
                    row = _deletedRows[i];
                    deletedRow = true;
                    break;
                }
            }
        }

        if (row is null)
        {
            return Rebuild(identity);
        }

        var cue = row.Cue;
        if (patch?.Op == PatchOpKind.SetSpeaker && patch.Name is not null)
        {
            var name = patch.Name;
            var guest = patch.Guest == true;
            if (name.StartsWith("Guest:", StringComparison.Ordinal))
            {
                guest = true;
                name = name["Guest:".Length..].Trim();
            }

            cue = cue with { Name = name, Guest = guest };
            lock (_modelGate)
            {
                var list = deletedRow ? _deleted : _cues;
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i].Identity == identity)
                    {
                        list[i] = cue;
                        break;
                    }
                }
            }
        }

        var solo = decision.SoloClean || (decision.Parts?.Any(part => part.SoloClean) ?? false);
        row.Update(cue, row.Hint, reviewed: cue.Kind == CueKind.Speech, solo, decision.TextMismatch, decision.Note);
        if (cue.Name.Length > 0 && !Speakers.Contains(cue.Name))
        {
            RefreshSpeakers();
        }

        RefreshDetail();
        return [];
    }

    private static string Describe(SpeakerDecision decision)
    {
        var solo = decision.SoloClean || (decision.Parts?.Any(part => part.SoloClean) ?? false) ? ", solo" : "";
        var mismatch = decision.TextMismatch ? ", text mismatch" : "";
        var guest = decision.Guest ? ", guest" : "";
        var cast = decision.OffCast ? ", not in cast" : "";
        var note = string.IsNullOrWhiteSpace(decision.Note) ? "" : ", note";
        return decision.Action switch
        {
            ConfirmSpeaker => $"confirm {decision.Name}{guest}{cast}{solo}{mismatch}{note}",
            FixedSpeaker => $"fix {decision.Name}{guest}{cast}{solo}{mismatch}{note}",
            UnsureSpeaker => "unsure" + mismatch + note,
            SplitSpeaker => "split " + string.Join(" | ", decision.Parts?.Select(part => $"{part.Name}{(part.Guest ? " guest" : "")}{(part.SoloClean ? " solo" : "")}") ?? []) + mismatch + note,
        };
    }

    private static string DescribeHints(int count, int duplicate, int unmatched)
    {
        if (count == 0)
        {
            return "Hints: absent";
        }

        var text = $"Hints: {count} loaded";
        if (duplicate > 0)
        {
            text += $", {duplicate} duplicate";
        }

        if (unmatched > 0)
        {
            text += $", {unmatched} unmatched";
        }

        return text;
    }

    private void ClearCues()
    {
        _assCues.Clear();
        _ops = [];
        _collapsed = null;
        _cues = [];
        _deleted.Clear();
        _deletedRows.Clear();
        _purged.Clear();
        _hiddenDecisions.Clear();
        _spent.Clear();
        _nextOrder = 0;
        FillDecisions([]);
        _writesEnabled = false;
        _restoring = true;
        Rows.Clear();
        VisibleRows.Clear();
        Selected = null;
        _restoring = false;
        NotifySelection();
    }

    private string? ResolveVideo()
    {
        if (_showDirectory is null)
        {
            return null;
        }

        var session = _sessions.Load(_showDirectory);
        if (session is not null)
        {
            if (session.FollowPlayback is bool follow)
            {
                _followPlayback = follow;
                Raise(nameof(FollowPlayback));
            }

            var index = Array.IndexOf(Speeds, session.Speed);
            if (index >= 0)
            {
                _speedIndex = index;
                _clock.SetRate(Speeds[_speedIndex]);
                Raise(nameof(SpeedText));
            }
        }

        if (_manifest?.Video is { Length: > 0 } video)
        {
            var path = ResolveInside(_showDirectory, video);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return session?.Video is not null && File.Exists(session.Video) ? session.Video : null;
    }

    private void StepSpeed(int delta)
    {
        var next = Math.Clamp(_speedIndex + delta, 0, Speeds.Length - 1);
        if (next == _speedIndex)
        {
            return;
        }

        _speedIndex = next;
        PlayerTrace.Write("app", FormattableString.Invariant($"rate {Speeds[next]:0.###}"));
        _clock.SetRate(Speeds[_speedIndex]);
        Raise(nameof(SpeedText));
        PersistSession();
    }

    private void PersistSession()
    {
        if (_showDirectory is null)
        {
            return;
        }

        _sessions.Save(_showDirectory, _videoPath, Speeds[_speedIndex], _followPlayback);
    }

    private bool TryCue(bool time, out EffectiveCue cue)
    {
        if (_selected is null)
        {
            cue = null!;
            Status = "Select a cue.";
            return false;
        }

        if (time && !HasVideo)
        {
            cue = null!;
            Status = "Open a video to use the playhead.";
            return false;
        }

        cue = _selected.Cue;
        return true;
    }

    private readonly record struct SpeakerChoice(string? Name, bool Guest);

    private SpeakerChoice ChosenSpeaker()
    {
        var guest = SpeakerCatalog.ParseGuest(GuestText);
        if (guest is { } parsed)
        {
            return new SpeakerChoice(parsed.Name, true);
        }

        return new SpeakerChoice(SelectedSpeaker, false);
    }

    private void NotifySelection()
    {
        Raise(nameof(HasShow));
        Raise(nameof(HasSelection));
        Raise(nameof(IsSpeechSelected));
        Raise(nameof(CanTimeEdit));
        Raise(nameof(SoloEnabled));
        PlayCommand.RaiseCanExecuteChanged();
        SetInCommand.RaiseCanExecuteChanged();
        SetOutCommand.RaiseCanExecuteChanged();
        NudgeBackCoarseCommand.RaiseCanExecuteChanged();
        NudgeBackFineCommand.RaiseCanExecuteChanged();
        NudgeForwardFineCommand.RaiseCanExecuteChanged();
        NudgeForwardCoarseCommand.RaiseCanExecuteChanged();
        NudgeStartBackCoarseCommand.RaiseCanExecuteChanged();
        NudgeStartForwardCoarseCommand.RaiseCanExecuteChanged();
        NudgeStartBackFineCommand.RaiseCanExecuteChanged();
        NudgeStartForwardFineCommand.RaiseCanExecuteChanged();
        NudgeEndBackCoarseCommand.RaiseCanExecuteChanged();
        NudgeEndForwardCoarseCommand.RaiseCanExecuteChanged();
        NudgeEndBackFineCommand.RaiseCanExecuteChanged();
        NudgeEndForwardFineCommand.RaiseCanExecuteChanged();
        SplitCommand.RaiseCanExecuteChanged();
        MergeCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
        Raise(nameof(DeleteButtonText));
        Raise(nameof(CanPurge));
        PurgeCommand.RaiseCanExecuteChanged();
        InsertCommand.RaiseCanExecuteChanged();
        InsertNoteCommand.RaiseCanExecuteChanged();
        SetTextCommand.RaiseCanExecuteChanged();
        AddLineNoteCommand.RaiseCanExecuteChanged();
        DeleteLineNoteCommand.RaiseCanExecuteChanged();
        SaveSpeakerNoteCommand.RaiseCanExecuteChanged();
        DeleteSpeakerNoteCommand.RaiseCanExecuteChanged();
        ConfirmCommand.RaiseCanExecuteChanged();
        FixCommand.RaiseCanExecuteChanged();
        UnsureCommand.RaiseCanExecuteChanged();
        TextMismatchCommand.RaiseCanExecuteChanged();
        SplitSpeakersCommand.RaiseCanExecuteChanged();
    }

    private void RaiseTitles()
    {
        Raise(nameof(ShowTitle));
        Raise(nameof(AssLabel));
        Raise(nameof(VideoLabel));
    }

    private static string ResolveInside(string root, string path) =>
        Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
}

/// <summary>Where the cue list should put the caret after an edit.</summary>
public readonly record struct RowFollow(CueRow Row, bool Focus, bool Scroll);
