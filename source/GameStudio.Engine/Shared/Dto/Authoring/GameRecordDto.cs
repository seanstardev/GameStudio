using System;

namespace GameStudio.Engine
{
    public sealed class GameRecordDto
    {
        public string Kind { get; }
        public string Key { get; }
        public string Revision { get; }
        public DateTimeOffset? UpdatedAt { get; }
        public string PayloadJson { get; }
        public string EnvelopeJson { get; }
        internal int StorageBytes { get; }
        internal string? SourceHash { get; }

        internal GameRecordDto(string kind, string key, string revision, DateTimeOffset? updatedAt,
            string payloadJson, string envelopeJson, int storageBytes, string? sourceHash)
        {
            Kind = kind
                ?? throw new ArgumentNullException(nameof(kind));

            Key = key
                ?? throw new ArgumentNullException(nameof(key));

            Revision = revision
                ?? throw new ArgumentNullException(nameof(revision));

            UpdatedAt = updatedAt;

            PayloadJson = payloadJson
                ?? throw new ArgumentNullException(nameof(payloadJson));

            EnvelopeJson = envelopeJson
                ?? throw new ArgumentNullException(nameof(envelopeJson));

            StorageBytes = storageBytes;
            SourceHash = sourceHash;
        }
    }
}
