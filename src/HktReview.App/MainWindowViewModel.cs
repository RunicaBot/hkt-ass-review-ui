using System.Collections.ObjectModel;
using System.Globalization;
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

    private readonly List<AssCue> _assCues = [];
    private List<PatchOp> _ops = [];
    private IReadOnlyList<SpeakerHint> _hints = [];
    private IReadOnlyDictionary<string, SpeakerHint> _hintMap = new Dictionary<string, SpeakerHint>();
    private IReadOnlyDictionary<string, SpeakerDecision> _decisions = new Dictionary<string, SpeakerDecision>();
    private IReadOnlyList<EffectiveCue> _cues = [];
    private IReadOnlySet<string> _spent = new HashSet<string>();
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

    private string? _showDirectory;
    private ShowManifest? _manifest;
    private string? _assPath;
    private string? _videoPath;
    private string _status;
    private string _hintStatus = "Hints: absent";
    private string? _memberWarning;
    private string _editorText = "";
    private string _guestText = "";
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
        TimeProvider? time = null)
    {
        _clock = clock;
        _manifests = manifests;
        _assReader = assReader;
        _patches = patches;
        _hintSource = hintSource;
        _decisionsLog = decisionsLog;
        _sessions = sessions;
        _time = time ?? TimeProvider.System;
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
        InsertCommand = new RelayCommand(() => Insert(note: false), () => HasVideo && HasShow);
        InsertNoteCommand = new RelayCommand(() => Insert(note: true), () => HasVideo && HasShow);
        SetTextCommand = new RelayCommand(ApplyText, () => HasSelection);
        ConfirmCommand = new RelayCommand(ConfirmHint, () => IsSpeechSelected);
        FixCommand = new RelayCommand(FixSpeaker, () => IsSpeechSelected);
        UnsureCommand = new RelayCommand(MarkUnsure, () => IsSpeechSelected);
        TextMismatchCommand = new RelayCommand(ToggleTextMismatch, () => IsSpeechSelected);
        SplitSpeakersCommand = new RelayCommand(SplitSpeakers, () => IsSpeechSelected && HasVideo);
        ShowAllCommand = new RelayCommand(() => SetQueue(CueQueueMode.All));
        ShowUnsureCommand = new RelayCommand(() => SetQueue(CueQueueMode.Unsure));
        ShowSpotCheckCommand = new RelayCommand(() => SetQueue(CueQueueMode.SpotCheck));
    }

    public ObservableCollection<CueRow> Rows { get; } = [];

    public ObservableCollection<CueRow> VisibleRows { get; } = [];

    public ObservableCollection<string> Speakers { get; } = [];

    public Dictionary<string, string> SpeakerLabels { get; } = new(StringComparer.Ordinal);

    public event EventHandler<CueRow?>? ActiveRowChanged;

    public event EventHandler? RowsStructureChanging;

    public event EventHandler? RowsStructureChanged;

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

    public RelayCommand InsertCommand { get; }

    public RelayCommand InsertNoteCommand { get; }

    public RelayCommand SetTextCommand { get; }

    public RelayCommand ConfirmCommand { get; }

    public RelayCommand FixCommand { get; }

    public RelayCommand UnsureCommand { get; }

    public RelayCommand TextMismatchCommand { get; }

    public RelayCommand SplitSpeakersCommand { get; }

    public RelayCommand ShowAllCommand { get; }

    public RelayCommand ShowUnsureCommand { get; }

    public RelayCommand ShowSpotCheckCommand { get; }

    public CueQueueMode QueueMode => _queueMode;

    public string QueueLabel => _queueMode switch
    {
        CueQueueMode.Unsure => $"Unsure hints: {VisibleRows.Count}",
        CueQueueMode.SpotCheck => $"Spot-check: {VisibleRows.Count} high",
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
                SetSoloSubject(SpeakerCatalog.GuestName(value));
            }
        }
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
                SetSoloSubject(value);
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
        set => Set(ref _soloClean, value);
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
            if (!Set(ref _selected, value))
            {
                return;
            }

            if (_restoring)
            {
                NotifySelection();
                return;
            }

            EditorText = value?.Cue.Text ?? "";
            Part2Text = "";
            Part2Solo = false;
            Part2Speaker = value?.Hint?.RunnerUp is { Length: > 0 } runner && Speakers.Contains(runner)
                ? runner
                : null;
            ApplySoloFromRow(value);
            RefreshDetail();
            NotifySelection();
            if (value is not null && _hasVideo)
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

        _showDirectory = Path.GetFullPath(directory);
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

        var settled = _seekTarget is null;
        if (playing && !_scrubbing && settled && !ReferenceEquals(active, _lastActive)
            && (_queueMode == CueQueueMode.All || (active is not null && VisibleRows.Contains(active))))
        {
            _lastActive = active;
            ActiveRowChanged?.Invoke(this, active);
        }
    }

    public void TogglePlay()
    {
        if (!HasVideo)
        {
            return;
        }

        if (_clock.IsPlaying)
        {
            _clock.Pause();
        }
        else
        {
            // Hold the paused-seek timestamp across resume. Play flushes it
            // with a fresh seek, and the clock may still report the old time
            // until that seek lands.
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
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        Commit(ReviewEditor.NudgeEdge(cue, start, delta), "retime");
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

        var first = ChosenName();
        if (string.IsNullOrWhiteSpace(first) && cue.Name is not ("Member" or "Note" or ""))
        {
            first = cue.Name;
        }

        var second = string.IsNullOrWhiteSpace(Part2Speaker) ? first : Part2Speaker;
        var mismatch = SpeakerDecisions.ForCue(_decisions, cue.Identity)?.TextMismatch ?? false;
        CommitSpeaker(
            ReviewEditor.SplitSpeakers(
                cue,
                TimelineSeconds(),
                first,
                SoloClean,
                second,
                Part2Solo,
                Part2Text,
                Selected?.Hint,
                _manifest,
                mismatch),
            "split");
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

        Commit(ReviewEditor.Delete(cue), "delete");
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

        var name = ChosenName() ?? "";
        Commit(
            ReviewEditor.Insert(_cues, _spent, TimelineSeconds(), EditorText, name, note),
            note ? "insert note" : "insert");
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

    private void FixSpeaker()
    {
        if (!TryCue(time: false, out var cue))
        {
            return;
        }

        CommitSpeaker(ReviewEditor.Fix(cue, ChosenName(), SoloClean, Selected?.Hint, _manifest), "fix", advance: true);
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

        var first = ChosenName() ?? cue.Name;
        var mismatch = SpeakerDecisions.ForCue(_decisions, cue.Identity)?.TextMismatch ?? false;
        CommitSpeaker(
            ReviewEditor.SplitSpeakers(
                cue,
                TimelineSeconds(),
                first,
                SoloClean,
                Part2Speaker,
                Part2Solo,
                Part2Text,
                Selected?.Hint,
                _manifest,
                mismatch),
            "split");
    }

    private void Commit(EditResult result, string verb)
    {
        if (!result.Ok || result.Op is null)
        {
            Status = result.Error ?? "Edit was not written.";
            return;
        }

        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return;
        }

        var identity = Selected?.Cue.Identity;
        try
        {
            _patches.Append(_showDirectory, result.Op);
            _ops = _patches.Read(_showDirectory).ToList();
            var warnings = Rebuild(identity);
            Status = warnings.Count > 0
                ? string.Join(" ", warnings)
                : $"Appended {verb} to {ShowPaths.SubtitlePatch}.";
        }
        catch (Exception ex)
        {
            Status = "Patch was not written. " + ex.Message;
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
            SoloClean = false;
            Status = string.IsNullOrWhiteSpace(_soloSubject)
                ? "Choose a single speaker before marking a seed."
                : $"{_soloSubject} is not an enrollment seed.";
            return;
        }

        var next = !SoloClean;
        var decision = SpeakerDecisions.ForCue(_decisions, Selected.Cue.Identity);
        if (decision is null)
        {
            SoloClean = next;
            Status = next
                ? "Solo clean is on. It is saved with the next speaker action."
                : "Solo clean is off. It is saved with the next speaker action.";
            return;
        }

        var result = ReviewEditor.SetSolo(Selected.Cue, decision, _soloSubject, next);
        if (!result.Ok)
        {
            Status = result.Error ?? "Solo clean was not written.";
            return;
        }

        SoloClean = next;
        CommitSpeaker(result, "solo clean");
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

        var existing = SpeakerDecisions.ForCue(_decisions, cue.Identity);
        var next = !(existing?.TextMismatch ?? false);
        if (existing is not null)
        {
            CommitSpeaker(ReviewEditor.SetTextMismatch(existing, next), next ? "text mismatch" : "clear text mismatch");
            return;
        }

        if (!next)
        {
            return;
        }

        var raw = ChosenName();
        if (string.IsNullOrWhiteSpace(raw) && cue.Name is not ("Member" or "Note" or ""))
        {
            raw = cue.Name;
        }

        var hint = Selected?.Hint;
        var resolved = string.IsNullOrWhiteSpace(raw) ? null : SpeakerNames.Resolve(_manifest, raw).Speaker;
        var hintSpeaker = hint is null ? null : SpeakerNames.Resolve(_manifest, hint.HintName).Speaker;
        if (hint is not null && (resolved is null || resolved == hintSpeaker))
        {
            CommitSpeaker(ReviewEditor.Confirm(cue, hint, SoloClean, _manifest, textMismatch: true), "text mismatch");
            return;
        }

        if (!string.IsNullOrWhiteSpace(raw))
        {
            CommitSpeaker(ReviewEditor.Fix(cue, raw, SoloClean, hint, _manifest, textMismatch: true), "text mismatch");
            return;
        }

        Status = "Pick a speaker before flagging a text mismatch.";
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
    }

    private void CommitSpeaker(SpeakerEditResult result, string verb, bool advance = false)
    {
        if (!result.Ok || result.Decision is null)
        {
            Status = result.Error ?? "Decision was not written.";
            return;
        }

        if (_showDirectory is null || !_writesEnabled)
        {
            Status = "Open a show folder before editing.";
            return;
        }

        var identity = Selected?.Cue.Identity;
        try
        {
            _decisionsLog.Append(_showDirectory, result.Decision, ExportContext());
            if (result.Patch is not null)
            {
                _patches.Append(_showDirectory, result.Patch);
            }

            _ops = _patches.Read(_showDirectory).ToList();
            _decisions = SpeakerDecisions.LatestByCue(_decisionsLog.Read(_showDirectory));
            var warnings = Rebuild(identity);
            if (advance && _queueMode != CueQueueMode.All)
            {
                AdvanceVisible();
            }

            Status = warnings.Count > 0
                ? string.Join(" ", warnings)
                : $"Wrote {verb} to {ShowPaths.SpeakerDecisions}.";
        }
        catch (Exception ex)
        {
            Status = "The decision was not written. " + ex.Message;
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
        try
        {
            _ops = _patches.Read(_showDirectory).ToList();
        }
        catch (Exception ex)
        {
            _ops = [];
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

        try
        {
            _decisions = SpeakerDecisions.LatestByCue(_decisionsLog.Read(_showDirectory));
        }
        catch (Exception ex)
        {
            _decisions = new Dictionary<string, SpeakerDecision>();
            Status = ex.Message;
        }

        var warnings = Rebuild(Selected?.Cue.Identity);
        if (_writesEnabled && warnings.Count > 0)
        {
            Status = string.Join(" ", warnings);
        }
        else if (_writesEnabled && !NeedsAssPick)
        {
            Status = $"Loaded {_cues.Count} cues. ASS is read-only.";
        }

        NotifySelection();
    }

    private IReadOnlyList<string> Rebuild(string? reselect)
    {
        var fold = CueFold.Apply(_assCues, _ops);
        _cues = fold.Cues;
        _spent = fold.SpentIdentities;
        var join = HintJoin.Index(_hints, fold.Cues);
        _hintMap = join.ByCanonicalStart;
        if (!_hintsDisabled)
        {
            HintStatus = DescribeHints(_hints.Count, join.DuplicateCount, join.UnmatchedCount);
        }

        RefreshSpeakers();
        ApplyRows(fold.Cues, reselect);
        return fold.Warnings;
    }

    private void ApplyRows(IReadOnlyList<EffectiveCue> cues, string? reselect)
    {
        var pool = new Dictionary<string, Queue<CueRow>>(Rows.Count);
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
        foreach (var cue in cues)
        {
            var hint = HintJoin.ForCue(_hintMap, cue);
            var decision = SpeakerDecisions.ForCue(_decisions, cue.Identity);
            var reviewed = decision is not null;
            var solo = decision is not null && (decision.SoloClean || (decision.Parts?.Any(part => part.SoloClean) ?? false));
            var mismatch = decision?.TextMismatch == true;
            if (pool.TryGetValue(cue.Identity, out var queue) && queue.Count > 0)
            {
                var row = queue.Dequeue();
                row.Update(cue, hint, reviewed, solo, mismatch);
                next.Add(row);
            }
            else
            {
                next.Add(new CueRow(cue, hint, reviewed, solo, mismatch));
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
        _restoring = true;
        AlignRows(next);
        if (_selected is not null && !Rows.Contains(_selected))
        {
            Selected = reselect is null ? null : Rows.FirstOrDefault(row => row.Cue.Identity == reselect);
        }

        if (_lastActive is not null && !Rows.Contains(_lastActive))
        {
            _lastActive = null;
        }

        _restoring = false;
        if (_selected is null)
        {
            EditorText = "";
        }

        SyncVisible();
        RefreshDetail();
        RowsStructureChanged?.Invoke(this, EventArgs.Empty);
    }

    private void AlignRows(List<CueRow> next) => Align(Rows, next);

    private static void Align(ObservableCollection<CueRow> rows, List<CueRow> next)
    {
        var index = 0;
        while (index < next.Count)
        {
            if (index < rows.Count && ReferenceEquals(rows[index], next[index]))
            {
                index++;
                continue;
            }

            var existing = -1;
            for (var scan = index + 1; scan < rows.Count; scan++)
            {
                if (ReferenceEquals(rows[scan], next[index]))
                {
                    existing = scan;
                    break;
                }
            }

            if (existing >= 0)
            {
                rows.Move(existing, index);
            }
            else
            {
                rows.Insert(index, next[index]);
            }

            index++;
        }

        while (rows.Count > next.Count)
        {
            rows.RemoveAt(next.Count);
        }
    }

    private void SyncVisible()
    {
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

    private void ApplySoloFromRow(CueRow? row)
    {
        var decision = row is null ? null : SpeakerDecisions.ForCue(_decisions, row.Cue.Identity);
        if (decision?.Action is SpeakerAction.Confirm or SpeakerAction.Fix && !string.IsNullOrWhiteSpace(decision.Name))
        {
            RememberSpeaker(decision.Name);
            SetSoloSubject(decision.Name, decision.SoloClean);
            return;
        }

        if (decision?.Action == SpeakerAction.Split && decision.Parts is { Count: > 0 } parts)
        {
            RememberSpeaker(parts[0].Name);
            SetSoloSubject(parts[0].Name, parts[0].SoloClean);
            return;
        }

        SetSoloSubject(SuggestedSpeaker(row));
    }

    private void RememberSpeaker(string name)
    {
        _restoring = true;
        if (name.StartsWith("Guest:", StringComparison.Ordinal))
        {
            GuestText = name["Guest:".Length..];
        }
        else if (Speakers.Contains(name))
        {
            SelectedSpeaker = name;
        }

        _restoring = false;
    }

    private void SetSoloSubject(string? speaker, bool? saved = null)
    {
        _soloSubject = speaker;
        SoloClean = SpeakerCatalog.AllowsSeed(speaker) && (saved ?? true);
        Raise(nameof(SoloEnabled));
    }

    private SpeakerExportContext ExportContext()
    {
        string? hints = null;
        string? hash = null;
        if (_showDirectory is not null)
        {
            hints = _hintSource.LoadedRelativePath(_showDirectory);
            if (hints is not null)
            {
                var absolute = Path.Combine(_showDirectory, hints);
                if (File.Exists(absolute))
                {
                    hash = HintsFingerprint.Sha256Hex(absolute);
                }
            }
        }

        return new SpeakerExportContext
        {
            ShowId = _manifest?.Id,
            HintsFile = hints,
            HintsSha256 = hash,
            CueOrder = _cues.Select(cue => cue.Identity).ToArray(),
        };
    }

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
            return;
        }

        var cue = Selected.Cue;
        var lines = new List<string>
        {
            $"{cue.DisplayStart}–{cue.DisplayEnd}  {cue.Style}  Name: {(cue.NameMissing ? "(no name)" : cue.Name)}",
        };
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

        var decision = SpeakerDecisions.ForCue(_decisions, cue.Identity);
        lines.Add(decision is null
            ? "No speaker decision yet."
            : "Latest decision: " + Describe(decision));
        if (!string.IsNullOrWhiteSpace(MemberWarning))
        {
            lines.Add(MemberWarning);
        }

        Detail = string.Join('\n', lines);
    }

    private static string Describe(SpeakerDecision decision)
    {
        var solo = decision.SoloClean || (decision.Parts?.Any(part => part.SoloClean) ?? false) ? ", solo" : "";
        var mismatch = decision.TextMismatch ? ", text mismatch" : "";
        return decision.Action switch
        {
            SpeakerAction.Confirm => $"confirm {decision.Name}{solo}{mismatch}",
            SpeakerAction.Fix => $"fix {decision.Name}{solo}{mismatch}",
            SpeakerAction.Unsure => "unsure" + mismatch,
            SpeakerAction.Split => "split " + string.Join(" | ", decision.Parts?.Select(part => $"{part.Name}{(part.SoloClean ? " solo" : "")}") ?? []) + mismatch,
            _ => decision.Action.ToString() ?? "",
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
        _cues = [];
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

        if (_manifest?.Video is { Length: > 0 } video)
        {
            var path = ResolveInside(_showDirectory, video);
            if (File.Exists(path))
            {
                return path;
            }
        }

        var session = _sessions.Load(_showDirectory);
        if (session is null)
        {
            return null;
        }

        var index = Array.IndexOf(Speeds, session.Speed);
        if (index >= 0)
        {
            _speedIndex = index;
            _clock.SetRate(Speeds[_speedIndex]);
            Raise(nameof(SpeedText));
        }

        return session.Video is not null && File.Exists(session.Video) ? session.Video : null;
    }

    private void StepSpeed(int delta)
    {
        var next = Math.Clamp(_speedIndex + delta, 0, Speeds.Length - 1);
        if (next == _speedIndex)
        {
            return;
        }

        _speedIndex = next;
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

        _sessions.Save(_showDirectory, _videoPath, Speeds[_speedIndex]);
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

    private string? ChosenName() => SpeakerCatalog.GuestName(GuestText) ?? SelectedSpeaker;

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
        InsertCommand.RaiseCanExecuteChanged();
        InsertNoteCommand.RaiseCanExecuteChanged();
        SetTextCommand.RaiseCanExecuteChanged();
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
