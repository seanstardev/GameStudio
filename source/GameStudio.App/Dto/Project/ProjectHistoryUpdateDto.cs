using System;
using System.Collections.Generic;
using System.Linq;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Describes the history change to present after a project operation.</summary>
    internal sealed class ProjectHistoryUpdateDto
    {
        public IReadOnlyList<HistoryEntryDto> Entries { get; }
        public bool Reveal { get; }
        public string? RecentName { get; }

        public ProjectHistoryUpdateDto(IEnumerable<HistoryEntryDto> entries, bool reveal, string? recentName)
        {
            ArgumentNullException.ThrowIfNull(entries);
            var copy = entries.ToArray();
            if (copy.Any(entry => entry == null))
                throw new ArgumentException(
                    "History entries must not contain null values.", nameof(entries));
            Entries = Array.AsReadOnly(copy);
            Reveal = reveal;
            RecentName = recentName;
        }
    }
}
