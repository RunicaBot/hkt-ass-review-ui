namespace HktReview.Domain;

/// <summary>No verdict yet. The overlap JSON stores this as an empty string.</summary>
public readonly record struct UnreviewedOverlap;

/// <summary>Wire value <c>real_overlap</c>.</summary>
public readonly record struct RealOverlap;

/// <summary>Wire value <c>speaker_change</c>.</summary>
public readonly record struct SpeakerChangeOverlap;

/// <summary>Wire value <c>no_second_voice</c>.</summary>
public readonly record struct NoSecondVoiceOverlap;

/// <summary>A verdict string this version does not name. It is kept so an older file still round-trips.</summary>
public readonly record struct OtherOverlap(string Text);

/// <summary>
/// The overlap verdict. JSON and the TSV still store the same strings as before.
/// </summary>
public union OverlapVerdict(
    UnreviewedOverlap,
    RealOverlap,
    SpeakerChangeOverlap,
    NoSecondVoiceOverlap,
    OtherOverlap);

public static class OverlapVerdicts
{
    public static OverlapVerdict Parse(string? text) => text switch
    {
        null or "" => new UnreviewedOverlap(),
        "real_overlap" => new RealOverlap(),
        "speaker_change" => new SpeakerChangeOverlap(),
        "no_second_voice" => new NoSecondVoiceOverlap(),
        _ => new OtherOverlap(text),
    };

    public static string Wire(OverlapVerdict verdict) => verdict switch
    {
        UnreviewedOverlap => "",
        RealOverlap => "real_overlap",
        SpeakerChangeOverlap => "speaker_change",
        NoSecondVoiceOverlap => "no_second_voice",
        OtherOverlap other => other.Text,
    };

    public static bool IsReviewed(OverlapVerdict verdict) => verdict switch
    {
        RealOverlap or SpeakerChangeOverlap or NoSecondVoiceOverlap => true,
        UnreviewedOverlap or OtherOverlap => false,
    };
}
