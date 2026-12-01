using HktReview.Domain;

namespace HktReview.App;

public sealed class OverlapChangeView
{
    public OverlapChangeView(OverlapChange change, Action<string> play)
    {
        ChangeTime = change.ChangeTime;
        Label = $"{change.From} → {change.To} at {change.ChangeTime} ({change.SourceMode})";
        PlayCommand = new RelayCommand(() => play(change.ChangeTime));
    }

    public string ChangeTime { get; }

    public string Label { get; }

    public RelayCommand PlayCommand { get; }
}

public sealed class OverlapItemView : Observable
{
    private readonly Action _persist;
    private bool _ready;
    private string _verdict = "";
    private string _lineSpeaker = "";
    private string _otherSpeaker = "";
    private string _stackSub = "";
    private string _note = "";

    public OverlapItemView(
        OverlapItem item,
        bool canJump,
        IReadOnlyList<string> speakerChoices,
        Action jump,
        Action<string> play,
        Action persist)
    {
        Item = item;
        CanJump = canJump;
        SpeakerChoices = speakerChoices;
        Changes = item.Changes.Select(change => new OverlapChangeView(change, play)).ToArray();
        JumpCommand = new RelayCommand(jump, () => CanJump);
        _persist = persist;
        _ready = true;
    }

    public OverlapItem Item { get; }

    public bool CanJump { get; }

    public IReadOnlyList<string> SpeakerChoices { get; }

    public IReadOnlyList<string> Verdicts { get; } = ["", "real_overlap", "speaker_change", "no_second_voice"];

    public IReadOnlyList<string> StackChoices { get; } = ["", "yes", "no"];

    public IReadOnlyList<OverlapChangeView> Changes { get; }

    public RelayCommand JumpCommand { get; }

    public string TimeText => Item.CueStart + " – " + Item.CueEnd;

    public string Text => Item.Text;

    public string JaText => Item.JaText;

    public string MainLine => string.IsNullOrWhiteSpace(Item.MainSpeaker)
        ? ""
        : Item.MainSpeaker + " (" + Item.MainConfidence + ")";

    public string Verdict
    {
        get => _verdict;
        set
        {
            if (Set(ref _verdict, value ?? ""))
            {
                Persist();
            }
        }
    }

    public string LineSpeaker
    {
        get => _lineSpeaker;
        set
        {
            if (Set(ref _lineSpeaker, value ?? ""))
            {
                Persist();
            }
        }
    }

    public string OtherSpeaker
    {
        get => _otherSpeaker;
        set
        {
            if (Set(ref _otherSpeaker, value ?? ""))
            {
                Persist();
            }
        }
    }

    public string StackSub
    {
        get => _stackSub;
        set
        {
            if (Set(ref _stackSub, value ?? ""))
            {
                Persist();
            }
        }
    }

    public string Note
    {
        get => _note;
        set
        {
            if (Set(ref _note, value ?? ""))
            {
                Persist();
            }
        }
    }

    public string ExportSpeaker =>
        string.IsNullOrWhiteSpace(OtherSpeaker) ? LineSpeaker.Trim() : OtherSpeaker.Trim();

    public OverlapReview ToReview() => new(
        Item.CueStart,
        Item.CueEnd,
        Verdict.Trim(),
        ExportSpeaker,
        StackSub.Trim(),
        Note.Trim());

    public void Restore(OverlapReview review, IReadOnlyList<string> speakerChoices)
    {
        _ready = false;
        _verdict = review.Verdict;
        _stackSub = review.StackSub;
        _note = review.Note;
        if (review.LineSpeaker == "both" || speakerChoices.Contains(review.LineSpeaker, StringComparer.Ordinal))
        {
            _lineSpeaker = review.LineSpeaker;
            _otherSpeaker = "";
        }
        else if (review.LineSpeaker.Length > 0)
        {
            _lineSpeaker = "";
            _otherSpeaker = review.LineSpeaker;
        }

        _ready = true;
        Raise(nameof(Verdict));
        Raise(nameof(LineSpeaker));
        Raise(nameof(OtherSpeaker));
        Raise(nameof(StackSub));
        Raise(nameof(Note));
    }

    private void Persist()
    {
        if (_ready)
        {
            _persist();
        }
    }
}
