using System;

namespace GameStudio.Engine
{
    public sealed class DataSaveRequestDto
    {
        public string Key { get; }
        public string? ExpectedRevision { get; }
        public string? CurrentUid { get; }
        public string? CurrentText { get; }
        public string? Payload { get; }
        public string? Id { get; }
        public int Count { get; }

        internal DataSaveRequestDto(string key, string? expectedRevision, string? currentUid,
            string? currentText, string? payload, string? id, int count)
        {
            Key = key
                ?? throw new ArgumentNullException(nameof(key));

            ExpectedRevision = expectedRevision;
            CurrentUid = currentUid;
            CurrentText = currentText;
            Payload = payload;
            Id = id;
            Count = count;
        }

        public object ToInput()
            => new
            {
                kind = "data", key = Key, payload = Payload, expectedRevision = ExpectedRevision,
                count = Count, id = Id,
                operation = Payload == null
                    ? "delete"
                    : "put",
                current = CurrentUid == null
                    ? null
                    : new { uid = CurrentUid, text = CurrentText }
            };
    }
}
