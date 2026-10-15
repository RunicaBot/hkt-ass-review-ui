namespace HktReview.Domain;

public sealed record EditResult(PatchOp? Op, string? Error)
{
    public bool Ok => Error is null && Op is not null;

    public static EditResult Fail(string error) => new(null, error);
}

public sealed record SpeakerEditResult(SpeakerDecision? Decision, PatchOp? Patch, string? Error)
{
    public bool Ok => Error is null && Decision is not null;

    public static SpeakerEditResult Fail(string error) => new(null, null, error);
}
