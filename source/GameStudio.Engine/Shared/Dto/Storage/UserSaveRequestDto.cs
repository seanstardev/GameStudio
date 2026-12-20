using System;
using System.Globalization;

namespace GameStudio.Engine
{
    public sealed class UserSaveRequestDto
    {
        public string Key { get; }
        public string? ExpectedRevision { get; }
        public string? Current { get; }
        public string? Payload { get; }
        public string? Id { get; }
        public string? UpdatedAt { get; }
        public int Count { get; }
        public long OtherBytes { get; }

        internal UserSaveRequestDto(string key, string? expectedRevision, string? current, string? payload,
            string? id, DateTimeOffset now, int count, long otherBytes)
        {
            Key = key
                ?? throw new ArgumentNullException(nameof(key));

            ExpectedRevision = expectedRevision;
            Current = current;
            Payload = payload;
            Id = id;

            UpdatedAt = payload == null
                ? null
                : now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

            Count = count;
            OtherBytes = otherBytes;
        }

        public object ToInput()
            => new
            {
                kind = "user", key = Key, payload = Payload, expectedRevision = ExpectedRevision,
                count = Count, otherBytes = OtherBytes, id = Id, updatedAt = UpdatedAt,
                operation = Payload == null
                    ? "delete"
                    : "put",
                current = Current == null
                    ? null
                    : new { text = Current }
            };
    }
}
