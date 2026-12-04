using System.Text.Json;
using System.Text.Json.Serialization;

namespace HktReview.IO;

public static class ReviewJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}
