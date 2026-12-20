using System;

namespace GameStudio.App
{
    internal sealed record ActivityFailureDto
    {
        public string Id { get; }
        public int Number { get; }
        public long OccurredAt { get; }
        public string Message { get; }
        public string Summary
        {
            get
            {
                const string marker = "Patch rejected: ";
                var start = Message.IndexOf(marker, StringComparison.Ordinal);
                if (start >= 0 && (start == 0 || Message.Contains("Nothing was applied.", StringComparison.Ordinal)))
                {
                    var reason = Message.AsSpan(start + marker.Length);
                    if (reason.StartsWith("V4A response makes no change.", StringComparison.Ordinal)
                        || reason.StartsWith("SEARCH/REPLACE response makes no change.", StringComparison.Ordinal))
                        return "No changes supplied. The agent returned an update without any changes.";

                    return "Studio couldn’t apply this update. No changes were made. Open details to see why.";
                }

                return Message;
            }
        }
        public string? LogPath { get; }

        public ActivityFailureDto(string id, int number, long occurredAt, string error)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(error);
            if (number < 1)
                throw new ArgumentOutOfRangeException(nameof(number));

            Id = id;
            Number = number;
            OccurredAt = occurredAt;

            Message = ActivityFeedback.Message(error)
                ?? error;

            LogPath = ActivityFeedback.LogPath(error);
        }
    }
}
