using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// <c>show.json</c> at the root of a feedback pack. Member <see cref="ShowMember.Name"/>
/// is the canonical English full name stored on a speaker decision and copied into ASS Name.
/// <see cref="ShowMember.Nickname"/> is the optional short label shown in the picker.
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

    /// <summary>Short label shown in the picker. Omitted from the export when it matches <see cref="Name"/>.</summary>
    [JsonPropertyName("nickname")]
    public string? Nickname { get; init; }

    [JsonPropertyName("ja")]
    public required string Ja { get; init; }
}
