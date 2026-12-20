using System;

namespace GameStudio.Engine
{
    public sealed class OperationObservationDto
    {
        public string OperationId { get; }
        public string Kind { get; }
        public string Reference { get; }
        public string Stage { get; }
        public string Event { get; }
        public DateTimeOffset Utc { get; }
        public long ElapsedMilliseconds { get; }
        public long DurationMilliseconds { get; }
        public int Step { get; }
        public int Suppressed { get; }

        internal OperationObservationDto(
            string operationId, string kind, string reference, string stage, string eventName,
            DateTimeOffset utc, long elapsed, long duration, int step, int suppressed)
        {
            OperationId = operationId
                ?? throw new ArgumentNullException(nameof(operationId));

            Kind = kind
                ?? throw new ArgumentNullException(nameof(kind));

            Reference = reference
                ?? throw new ArgumentNullException(nameof(reference));

            Stage = stage
                ?? throw new ArgumentNullException(nameof(stage));

            Event = eventName
                ?? throw new ArgumentNullException(nameof(eventName));

            Utc = utc;
            ElapsedMilliseconds = elapsed;
            DurationMilliseconds = duration;
            Step = step;
            Suppressed = suppressed;
        }
    }
}
