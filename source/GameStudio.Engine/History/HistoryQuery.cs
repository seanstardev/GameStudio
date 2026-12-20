using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    /// <summary>Selects ordered history entries and ranges for navigation and previews.</summary>
    public static class HistoryQuery
    {
        public static HistoryEntryDto? Latest(IEnumerable<HistoryEntryDto> entries)
            => Ordered(entries).FirstOrDefault(entry => entry.State != HistoryStateEnum.Undone);

        public static HistoryEntryDto? Redo(IEnumerable<HistoryEntryDto> entries)
        {
            var rows = Ordered(entries);

            if (rows.Any(row => row.State == HistoryStateEnum.Applying || row.State == HistoryStateEnum.Undoing))
                return null;

            var interrupted = rows.FirstOrDefault(row => row.State == HistoryStateEnum.Redoing);

            if (interrupted != null)
                return interrupted;

            var next = Undone(rows).FirstOrDefault();

            if (next == null || rows.Any(row => row.State == HistoryStateEnum.Applied && Later(row, next)))
                return null;

            return next;
        }

        public static IReadOnlyList<string> Range(IEnumerable<HistoryEntryDto> entries, HistoryDirectionEnum direction, string target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (direction != HistoryDirectionEnum.Undo && direction != HistoryDirectionEnum.Redo)
                throw new ArgumentOutOfRangeException(nameof(direction));

            var rows = Ordered(entries);

            if (direction == HistoryDirectionEnum.Undo)
            {
                var eligible = rows.Where(row => row.State != HistoryStateEnum.Undone).ToList();
                var index = eligible.FindIndex(row => row.Name == target);

                if (index < 0)
                    return Array.Empty<string>();

                var range = eligible.Take(index + 1).ToArray();

                if (range.Length > 1 && range.Any(row => row.State != HistoryStateEnum.Applied))
                    return Array.Empty<string>();

                return Array.AsReadOnly(range.Select(row => row.Name).ToArray());
            }

            var first = Redo(rows);

            if (first == null)
                return Array.Empty<string>();
            if (first.State == HistoryStateEnum.Redoing)
            {
                var result = first.Name == target
                    ? new[] { first.Name }
                    : Array.Empty<string>();

                return Array.AsReadOnly(result);
            }

            var applied = rows.FirstOrDefault(row => row.State == HistoryStateEnum.Applied);
            var names = new List<string>();

            foreach (var row in Undone(rows))
            {
                if (applied != null && Later(applied, row))
                    return Array.Empty<string>();

                names.Add(row.Name);

                if (row.Name == target)
                    return Array.AsReadOnly(names.ToArray());

                applied = row;
            }

            return Array.Empty<string>();
        }

        internal static IReadOnlyList<HistoryEntryDto> Ordered(IEnumerable<HistoryEntryDto> entries)
        {
            if (entries == null)
                throw new ArgumentNullException(nameof(entries));

            var copy = entries.ToArray();

            if (copy.Any(entry => entry == null))
                throw new ArgumentException(
                    "History entries cannot contain null.", nameof(entries));

            if (copy.All(entry => entry.Sequence.HasValue))
                return Array.AsReadOnly(copy.OrderByDescending(entry => entry.Sequence).ToArray());

            return Array.AsReadOnly(copy.OrderByDescending(entry => entry.CapturedAt)
                .ThenByDescending(entry => entry.Name, StringComparer.Ordinal).ToArray());
        }

        private static IOrderedEnumerable<HistoryEntryDto> Undone(IEnumerable<HistoryEntryDto> entries)
        {
            var rows = entries.Where(row => row.State == HistoryStateEnum.Undone).ToArray();

            // XML ordering comes from the verified parent chain, never presentation timestamps.
            if (rows.All(row => row.Sequence.HasValue))
                return rows.OrderBy(row => row.Sequence);

            return rows.OrderByDescending(row => row.UndoneAt).ThenByDescending(row => row.Name, StringComparer.Ordinal);
        }

        private static bool Later(HistoryEntryDto left, HistoryEntryDto right)
        {
            if (left.Sequence.HasValue && right.Sequence.HasValue)
                return left.Sequence.Value > right.Sequence.Value;

            return left.CapturedAt > right.CapturedAt || (left.CapturedAt == right.CapturedAt && string.CompareOrdinal(left.Name, right.Name) > 0);
        }
    }
}
