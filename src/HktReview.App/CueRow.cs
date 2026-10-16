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

    public CueRow(EffectiveCue cue, SpeakerHint? hint)
    {
        Cue = cue;
        Hint = hint;
    }

    public EffectiveCue Cue { get; private set; }

    public SpeakerHint? Hint { get; private set; }

    public void Update(EffectiveCue cue, SpeakerHint? hint)
    {
        var cueChanged = Cue != cue;
        var hintChanged = Hint != hint;
        Cue = cue;
        Hint = hint;
        if (cueChanged)
        {
            Raise(nameof(Start));
            Raise(nameof(End));
            Raise(nameof(NameText));
            Raise(nameof(NameBrush));
            Raise(nameof(Text));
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

    public string NameText => Cue.NameMissing ? "(no name)" : Cue.Name;

    public IBrush NameBrush => Cue.NameMissing ? MissingName : NormalName;

    public string Text => Cue.Text;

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
