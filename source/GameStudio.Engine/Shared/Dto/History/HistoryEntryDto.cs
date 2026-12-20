using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    // History lists own metadata only; complete before/after images are loaded for requested operations.
    public sealed class HistoryEntryDto
    {
        public string Name { get; }
        public string DiffId { get; }
        public string Summary { get; }
        public string Kind { get; }
        public string SourceFormat { get; }
        public string? SourceFormatVersion { get; }
        public string Fingerprint { get; }
        public long? Sequence { get; }
        public DateTimeOffset CapturedAt { get; }
        public DateTimeOffset? CreatedAt { get; }
        public DateTimeOffset? UndoneAt { get; }
        public DateTimeOffset? RedoneAt { get; }
        public HistoryStateEnum State { get; }
        public HistoryAgentDto? Agent { get; }
        public IReadOnlyList<AppliedEditDto> Operations { get; }

        internal HistoryEntryDto(
            string name,
            string diffId,
            string summary,
            string kind,
            string fingerprint,
            DateTimeOffset capturedAt,
            DateTimeOffset? createdAt,
            DateTimeOffset? undoneAt,
            DateTimeOffset? redoneAt,
            HistoryStateEnum state,
            IEnumerable<AppliedEditDto> operations, HistoryAgentDto? agent = null, string sourceFormat = "unknown", string? sourceFormatVersion = null, long? sequence = null)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            DiffId = diffId
                ?? throw new ArgumentNullException(nameof(diffId));

            Summary = summary
                ?? throw new ArgumentNullException(nameof(summary));

            Kind = kind
                ?? throw new ArgumentNullException(nameof(kind));

            Fingerprint = fingerprint
                ?? throw new ArgumentNullException(nameof(fingerprint));

            if (operations == null)
                throw new ArgumentNullException(nameof(operations));

            CapturedAt = capturedAt;
            CreatedAt = createdAt;
            UndoneAt = undoneAt;
            RedoneAt = redoneAt;
            State = state;
            Agent = agent;

            SourceFormat = sourceFormat
                ?? throw new ArgumentNullException(nameof(sourceFormat));

            SourceFormatVersion = sourceFormatVersion;
            Sequence = sequence;
            Operations = Array.AsReadOnly(operations.ToArray());
        }
    }
}
