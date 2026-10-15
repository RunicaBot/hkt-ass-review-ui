using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// <c>show.json</c> at the root of a feedback pack. Member <see cref="ShowMember.Name"/>
/// is copied verbatim into the ASS Name field and the speaker picker.
/// </summary>
public sealed record ShowManifest
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("ass")]
    public required string Ass { get; init; }

    [JsonPropertyName("video")]
    public string? Video { get; init; }

    [JsonPropertyName("members")]
    public required IReadOnlyList<ShowMember> Members { get; init; }
}

public sealed record ShowMember
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("ja")]
    public required string Ja { get; init; }
}
