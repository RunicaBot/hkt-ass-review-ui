namespace HktReview.Domain;

/// <summary>
/// One ASS <c>Dialogue</c> line. <see cref="Start"/> is the cue identity and is
/// the original Start text from the file. See SPEC.md.
/// </summary>
/// <param name="Layer">Dialogue Layer.</param>
/// <param name="Start">Original Start (<c>H:MM:SS.cc</c>).</param>
/// <param name="End">Original End.</param>
/// <param name="Style"><c>Default</c> for speech, <c>Note</c> for a top note.</param>
/// <param name="Name">English full name, or Crowd, All, Member, Note.</param>
/// <param name="MarginL">MarginL. Preserved on edit.</param>
/// <param name="MarginR">MarginR. Preserved on edit.</param>
/// <param name="MarginV">MarginV. Preserved on edit.</param>
/// <param name="Effect">Effect. Preserved on edit. Usually empty.</param>
/// <param name="Text">Raw Text, including override tags such as <c>{\an8}</c>.</param>
/// <param name="Kind">Speech for Style Default; Note for Style Note.</param>
public sealed record AssCue(
    int Layer,
    string Start,
    string End,
    string Style,
    string Name,
    int MarginL,
    int MarginR,
    int MarginV,
    string Effect,
    string Text,
    CueKind Kind,
    string CueId = "");

public enum CueKind
{
    Speech,
    Note,
}
