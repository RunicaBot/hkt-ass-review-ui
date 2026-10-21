using Avalonia.Media;
using HktReview.Domain;

namespace HktReview.App;

public sealed class CueRow : Observable
{
    private static readonly IBrush MissingName = new SolidColorBrush(Color.Parse("#F9A825"));
    private static readonly IBrush NormalName = new SolidColorBrush(Color.Parse("#F3F3F3"));
    private static readonly IBrush High = new SolidColorBrush(Color.Parse("#81C784"));
    private static readonly IBrush Medium = new SolidColorBrush(Color.Parse("#FFD54F"));
    private static readonly IBrush Unsure = new SolidColorBrush(Color.Parse("#E57373"));
    private static readonly IBrush Quiet = new SolidColorBrush(Color.Parse("#9E9E9E"));

    private bool _isActive;
    private bool _reviewed;
    private bool _soloClean;
    private bool _textMismatch;
    private string? _speakerNote;

    public CueRow(
        EffectiveCue cue,
        SpeakerHint? hint,
        bool reviewed = false,
        bool soloClean = false,
        bool textMismatch = false,
        string? speakerNote = null)
    {
        Cue = cue;
        Hint = hint;
        _reviewed = reviewed;
        _soloClean = soloClean;
        _textMismatch = textMismatch;
        _speakerNote = speakerNote;
    }

    public EffectiveCue Cue { get; private set; }

    public SpeakerHint? Hint { get; private set; }

    public bool Reviewed => _reviewed;

    public bool UntouchedMember => !Reviewed && string.Equals(Cue.Name, "Member", StringComparison.Ordinal);

    public void Update(
        EffectiveCue cue,
        SpeakerHint? hint,
        bool reviewed,
        bool soloClean = false,
        bool textMismatch = false,
        string? speakerNote = null)
    {
        var cueChanged = Cue != cue;
        var hintChanged = Hint != hint;
        var reviewChanged = _reviewed != reviewed;
        var marksChanged = _soloClean != soloClean || _textMismatch != textMismatch;
        var speakerNoteChanged = _speakerNote != speakerNote;
        Cue = cue;
        Hint = hint;
        _reviewed = reviewed;
        _soloClean = soloClean;
        _textMismatch = textMismatch;
        _speakerNote = speakerNote;
        if (cueChanged || reviewChanged || marksChanged || speakerNoteChanged)
        {
            Raise(nameof(Start));
            Raise(nameof(End));
            Raise(nameof(NameText));
            Raise(nameof(NameBrush));
            Raise(nameof(ReviewMark));
            Raise(nameof(Text));
            Raise(nameof(HasLineNote));
            Raise(nameof(LineNoteLabel));
            Raise(nameof(HasSpeakerNote));
            Raise(nameof(SpeakerNoteLabel));
        }

        if (hintChanged)
        {
            Raise(nameof(HintName));
            Raise(nameof(ConfidenceText));
            Raise(nameof(ConfidenceBrush));
        }
    }

    public string Marker => IsActive ? "▶" : "";

    public string Start => Cue.DisplayStart;

    public string End => Cue.DisplayEnd;

    public string NameText => Cue.NameMissing ? "(no name)" : Cue.Guest ? Cue.Name + " (guest)" : Cue.Name;

    public string ReviewMark
    {
        get
        {
            var mark = Reviewed ? "✓" : UntouchedMember ? "·" : "";
            if (_soloClean)
            {
                mark += "S";
            }

            if (_textMismatch)
            {
                mark += "≠";
            }

            return mark;
        }
    }

    public IBrush NameBrush => Cue.NameMissing || UntouchedMember ? MissingName : NormalName;

    public string Text => Cue.Text;

    public bool HasLineNote => !string.IsNullOrWhiteSpace(Cue.Notes);

    public string LineNoteLabel => HasLineNote ? "Line → Subtitleist: " + Cue.Notes : "";

    public bool HasSpeakerNote => !string.IsNullOrWhiteSpace(_speakerNote);

    public string SpeakerNoteLabel => HasSpeakerNote ? "Speaker → Diarizer: " + _speakerNote : "";

    public string HintName => Hint?.HintName ?? "";

    public string ConfidenceText => Hint is null
        ? ""
        : Hint.Confidence switch
        {
            HintConfidence.High => "high",
            HintConfidence.Medium => "medium",
            HintConfidence.Unsure => "unsure",
            _ => "",
        };

    public IBrush ConfidenceBrush => Hint?.Confidence switch
    {
        HintConfidence.High => High,
        HintConfidence.Medium => Medium,
        HintConfidence.Unsure => Unsure,
        _ => Quiet,
    } ?? Quiet;

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (Set(ref _isActive, value))
            {
                Raise(nameof(Marker));
            }
        }
    }
}
