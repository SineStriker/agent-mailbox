using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Addressing;

/// <summary>
/// Serializes <see cref="AgentAddress"/> as a JSON string in the form <c>agent@machine</c>.
/// </summary>
public sealed class AgentAddressJsonConverter : JsonConverter<AgentAddress>
{
    /// <inheritdoc />
    public override AgentAddress Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected an agent address string.");
        }

        string? text = reader.GetString();
        return AgentAddress.TryParse(text) ?? throw new JsonException($"Invalid agent address '{text}'.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, AgentAddress value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
