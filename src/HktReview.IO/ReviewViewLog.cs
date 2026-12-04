using System.Text.Json.Serialization;

namespace HktReview.IO;

/// <summary>One selection. Append-only so a reviewed line stays reviewed after reopen.</summary>
public sealed record ReviewView
{
    [JsonPropertyName("cue_id")]
    public string CueId { get; init; } = "";

    [JsonPropertyName("start")]
    public string Start { get; init; } = "";
}

/// <summary>
/// <c>review/review_views.jsonl</c>. A line was selected. Playback follow does not write here.
/// </summary>
public sealed class ReviewViewLog
{
    public IReadOnlyList<ReviewView> Read(string showDirectory)
    {
        var path = Path.Combine(showDirectory, ShowPaths.ReviewViews);
        return JsonlLog.Read<ReviewView>(path);
    }

    public void Append(string showDirectory, string cueId, string start)
    {
        JsonlLog.Append(Path.Combine(showDirectory, ShowPaths.ReviewViews), new ReviewView
        {
            CueId = cueId,
            Start = start,
        });
    }
}
