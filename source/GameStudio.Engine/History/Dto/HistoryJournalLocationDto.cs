using System;

namespace GameStudio.Engine
{
    // A single scan retains metadata only, never the archived game images or mutable JSON.
    internal sealed class HistoryJournalLocationDto
    {
        internal HistoryEntryDto Entry { get; }
        internal string Directory { get; }
        internal bool Aborted { get; }
        internal bool HasDuplicate { get; }

        internal HistoryJournalLocationDto(HistoryEntryDto entry, string directory, bool aborted, bool hasDuplicate)
        {
            Entry = entry
                ?? throw new ArgumentNullException(nameof(entry));

            Directory = directory
                ?? throw new ArgumentNullException(nameof(directory));

            Aborted = aborted;
            HasDuplicate = hasDuplicate;
        }
    }
}
