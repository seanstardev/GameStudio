using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.History
{
    // Position and newest-first rows from the same verified disk capture.
    public sealed class HistoryOverviewDto
    {
        public HistoryPositionDto Position { get; }
        public IReadOnlyList<HistoryMetadataDto> Entries { get; }

        internal HistoryOverviewDto(HistorySnapshotDto snapshot)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));

            Position = new HistoryPositionDto(snapshot);
            Entries = Array.AsReadOnly(snapshot.Chain.Reverse().ToArray());
        }
    }
}
