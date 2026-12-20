using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GameStudio.Engine
{
    /// <summary>Centralises the JSON and timestamp conventions used by Engine records.</summary>
    internal static class EngineJson
    {
        internal static string Timestamp(long milliseconds)
            => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime.ToString(
                "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

        internal static readonly JsonSerializerOptions Compact = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        internal static readonly JsonSerializerOptions Indented = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true,
            NewLine = "\n"
        };

        // Payload validation still enforces 64 levels. Leave room for the record,
        // initial record array and protocol reply around a valid payload.
        internal static readonly JsonSerializerOptions RecordCompact = new(Compact) { MaxDepth = 128 };
        internal static readonly JsonSerializerOptions RecordIndented = new(Indented) { MaxDepth = 128 };

        internal static JsonObject Object(string text)
        {
            var value = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = int.MaxValue });

            return value as JsonObject
                ?? throw new JsonException(
                    "A JSON object is required.");
        }

        internal static string? String(JsonNode? node)
            => node is JsonValue value && value.TryGetValue<string>(out var text)
                ? text
                : null;
    }
}
