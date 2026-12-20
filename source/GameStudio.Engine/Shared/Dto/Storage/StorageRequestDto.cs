using System;
using System.Text.Json;

namespace GameStudio.Engine
{
    public sealed class StorageRequestDto
    {
        public string RequestId { get; }
        public string Action { get; }
        public string? Kind { get; }
        public string? Key { get; }
        public string? PayloadJson { get; }
        public string? ExpectedRevision { get; }
        public string? TargetRequestId { get; }
        public string? UserKey { get; }
        public string? Reason { get; }
        public bool Receipt { get; }

        internal StorageRequestDto(JsonElement value)
        {
            RequestId = Text(value, "requestId")!;
            Action = Text(value, "action")!;
            Kind = Text(value, "kind");
            Key = Text(value, "key");
            ExpectedRevision = Text(value, "expectedRevision");
            TargetRequestId = Text(value, "targetRequestId");
            UserKey = Text(value, "userKey");
            Reason = Text(value, "reason");
            Receipt = value.TryGetProperty("receipt", out var receipt) && receipt.ValueKind == JsonValueKind.True;

            if (value.TryGetProperty("payload", out var payload))
                PayloadJson = payload.GetRawText();
        }

        internal static string? Text(JsonElement value, string key)
            => value.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String
                ? item.GetString()
                : null;
    }
}
