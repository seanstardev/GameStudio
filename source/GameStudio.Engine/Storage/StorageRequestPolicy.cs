using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    /// <summary>Validates the request envelope and identifiers before dispatch to game storage.</summary>
    public static class StorageRequestPolicy
    {
        public const string Channel = "gamestudio.storage/v1";

        private static readonly IReadOnlyDictionary<string, string[]> Fields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["discard"] = new[] { "reason" },
            ["ready"] = new[] { "userKey" },
            ["read"] = new[] { "kind", "key" },
            ["list"] = new[] { "kind" },
            ["save"] = new[] { "kind", "key", "payload", "expectedRevision", "receipt" },
            ["delete"] = new[] { "kind", "key", "expectedRevision", "receipt" },
            ["authoring-status"] = Array.Empty<string>(),
            ["ack"] = new[] { "targetRequestId" }
        };

        public static StorageRequestDto? Parse(string json, string sessionId)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));
            if (sessionId == null)
                throw new ArgumentNullException(nameof(sessionId));
            if (json.Length > RecordValidation.MaximumRecordBytes + 4096)
                return null;

            JsonDocument document;

            try
            {
                document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128 });
            }
            catch (JsonException)
            {
                return null;
            }

            using (document)
            {
                var value = document.RootElement;

                if (value.ValueKind != JsonValueKind.Object || StorageRequestDto.Text(value, "channel") != Channel
                    || StorageRequestDto.Text(value, "sessionId") != sessionId || ValidId(StorageRequestDto.Text(value, "requestId")) == false)
                    return null;

                var action = StorageRequestDto.Text(value, "action");

                if (action == null || Fields.TryGetValue(action, out var fields) == false
                    || value.EnumerateObject().Any(property => Common(property.Name) == false && fields.Contains(property.Name, StringComparer.Ordinal) == false))
                    throw Error("invalid-request", "Unsupported storage request fields or action.");

                var compact = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 128 })!.ToJsonString(EngineJson.RecordCompact);

                if (Encoding.UTF8.GetByteCount(compact) > RecordValidation.MaximumRecordBytes + 2048)
                    throw Error("quota", "Storage request exceeds its size limit.");
                if (value.TryGetProperty("receipt", out var receipt) && receipt.ValueKind != JsonValueKind.True)
                    throw Error("invalid-request", "Receipt must be true when supplied.");
                if (action == "ack" && ValidId(StorageRequestDto.Text(value, "targetRequestId")) == false)
                    throw Error("invalid-request", "A valid original request ID is required.");

                var request = new StorageRequestDto(value);

                if (action == "discard" && (string.IsNullOrEmpty(request.Reason) || request.Reason!.Length > 700))
                    throw Error("invalid-request", "A bounded failure reason is required.");
                if (action == "save" || action == "delete")
                {
                    if (value.TryGetProperty("expectedRevision", out var expected) == false
                        || (expected.ValueKind != JsonValueKind.Null && (expected.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(expected.GetString()))))
                        throw Error("revision-required", "Supply the read revision, or null for a missing record.");
                    if (action == "save" && value.TryGetProperty("payload", out _) == false)
                        throw Error("invalid-payload", "A JSON payload is required.");
                }

                if (action == "ready" && value.TryGetProperty("userKey", out var userKey))
                {
                    if (userKey.ValueKind != JsonValueKind.String)
                        throw Error("invalid-key", "A valid player slot key is required.");

                    try
                    {
                        RecordValidation.Path("user", userKey.GetString()!);
                    }
                    catch (ArgumentException)
                    {
                        throw Error("invalid-key", "A valid player slot key is required.");
                    }
                }

                if (action == "read" || action == "save" || action == "delete" || action == "list")
                {
                    if (request.Kind != "data" && request.Kind != "user")
                        throw Error("invalid-kind", "Use data or user.");

                    try
                    {
                        RecordValidation.Path(request.Kind!, action == "list"
                            ? "record"
                            : request.Key!);
                    }
                    catch (ArgumentException)
                    {
                        throw Error("invalid-key", "A valid storage namespace and record key are required.");
                    }
                }

                return request;
            }
        }

        internal static bool ValidId(string? id)
            => id != null && Regex.IsMatch(id, "\\A[A-Za-z0-9_-]{1,80}\\z", RegexOptions.CultureInvariant);

        private static bool Common(string name)
            => name == "channel" || name == "sessionId" || name == "requestId" || name == "action";

        private static StorageProtocolException Error(string code, string message)
            => new StorageProtocolException(code, message);
    }
}
