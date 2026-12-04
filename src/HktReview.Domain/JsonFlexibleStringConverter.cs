using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HktReview.Domain;

/// <summary>
/// Reads a JSON string or number into a string. Hint <c>segment</c> values
/// arrive as either.
/// </summary>
public sealed class JsonFlexibleStringConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString() ?? "",
            JsonTokenType.Number when reader.TryGetInt64(out var integer) =>
                integer.ToString(CultureInfo.InvariantCulture),
            JsonTokenType.Number => reader.GetDouble().ToString(CultureInfo.InvariantCulture),
            JsonTokenType.Null => "",
            _ => throw new JsonException("Expected a string or a number."),
        };
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
