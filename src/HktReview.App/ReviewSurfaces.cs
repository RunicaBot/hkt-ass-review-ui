namespace HktReview.App;

/// <summary>
/// v1 window regions. The Avalonia shell will host these. This project only
/// lists them so the architecture is visible before a player exists.
/// </summary>
public sealed record ReviewSurface(string Id, string Title, string Purpose);

public static class ReviewSurfaces
{
    public static IReadOnlyList<ReviewSurface> All { get; } =
    [
        new(
            "bind",
            "Show and video",
            "Open one feedback-pack directory and a local LOD video. The ASS path is shown as read-only."),
        new(
            "transport",
            "Transport",
            "Play, pause, seek, and speed. The clock is the video file on the same timeline as the ASS."),
        new(
            "cues",
            "Cue list",
            "Every row shows Name, times, and raw Text. Click a row to seek to that cue."),
        new(
            "editor",
            "Cue editor",
            "Retime, merge, split, delete, set text, set speaker, and insert. Writes the subtitle patch only."),
        new(
            "speaker",
            "Speaker picker",
            "show.json members, Guest:<name>, Crowd, All, and Unknown. Kokoha and Yuka pairs stay distinct."),
        new(
            "hints",
            "Diarizer hints",
            "Optional speaker hints joined on Start, with a high / medium / unsure color."),
    ];
}
