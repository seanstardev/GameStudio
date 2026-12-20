using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace GameStudio.Engine
{
    // Adapted from Codex file_update.rs/text_file.rs at 494c43b, Apache-2.0.
    // Find every hunk against original lines; copy context rather than rewriting it.
    /// <summary>Applies V4A operations using positions in the original file.</summary>
    internal static class V4aFileUpdater
    {
        private static readonly char[] Endings = { '\r', '\n' };

        internal static string Apply(string source, PatchOperationDto operation, CancellationToken cancellation)
        {
            var rows = Rows(source, cancellation);

            var ending = rows.FirstOrDefault(row => row.Ending.Length > 0)?.Ending
                ?? "\n";

            var replacements = new List<V4aReplacementDto>();
            var cursor = 0;
            for (var number = 0; number < operation.Hunks.Count; number++)
            {
                cancellation.ThrowIfCancellationRequested();
                var hunk = operation.Hunks[number];
                if (hunk.Anchor != null)
                {
                    var anchor = V4aSequenceMatcher.Find(rows, new[] { hunk.Anchor }, cursor, false, cancellation);
                    if (anchor == null)
                        throw V4aAnchorFeedback.Missing(rows, hunk, operation, cursor, number + 1, cancellation);

                    cursor = anchor.Value + 1;
                }
                var search = hunk.Search;
                var added = hunk.Replacement;
                if (search.Count == 0)
                {
                    // Upstream additions-only chunks append, even when an anchor was checked.
                    // They do not advance the source search cursor.
                    replacements.Add(new V4aReplacementDto(rows.Count, 0, added));
                    continue;
                }
                var at = V4aSequenceMatcher.Find(rows, search, cursor, hunk.EndOfFile, cancellation);
                if (at == null && search[search.Count - 1] == "")
                {
                    search = search.Take(search.Count - 1).ToArray();
                    if (added.Count > 0 && added[added.Count - 1] == "")
                        added = added.Take(added.Count - 1).ToArray();

                    at = V4aSequenceMatcher.Find(rows, search, cursor, hunk.EndOfFile, cancellation);
                }
                if (at == null)
                    throw TextPatcher.MissingV4a(rows, hunk, operation, cursor, number + 1, cancellation);

                var oldStart = 0;
                var newStart = 0;
                foreach (var context in hunk.ContextLines)
                {
                    if (context.SearchIndex >= search.Count || context.ReplacementIndex >= added.Count)
                        break;
                    if (oldStart != context.SearchIndex || newStart != context.ReplacementIndex)
                        replacements.Add(new V4aReplacementDto(at.Value + oldStart, context.SearchIndex - oldStart,
                            added.Skip(newStart).Take(context.ReplacementIndex - newStart)));

                    oldStart = context.SearchIndex + 1;
                    newStart = context.ReplacementIndex + 1;
                }
                if (oldStart != search.Count || newStart != added.Count)
                    replacements.Add(new V4aReplacementDto(at.Value + oldStart, search.Count - oldStart, added.Skip(newStart)));

                cursor = at.Value + search.Count;
            }

            var result = new StringBuilder(source.Length);
            var copied = 0;
            foreach (var replacement in replacements.OrderBy(item => item.Start))
            {
                cancellation.ThrowIfCancellationRequested();
                if (replacement.Start < copied || replacement.Start + replacement.Count > rows.Count)
                    throw PatchRules.Reject(
                        "V4A replacement regions overlap or exceed the source file.", operation.Path, operation.Number);
                while (copied < replacement.Start)
                    Append(rows[copied++]);
                foreach (var line in replacement.Lines)
                {
                    cancellation.ThrowIfCancellationRequested();
                    result.Append(line).Append(ending);
                }
                copied = replacement.Start + replacement.Count;
            }
            while (copied < rows.Count)
                Append(rows[copied++]);

            return result.ToString();

            void Append(TextRowDto row)
            {
                if ((copied & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                // Upstream finalization supplies a terminator for every resulting line.
                var terminator = row.Ending.Length == 0
                    ? ending
                    : row.Ending;

                result.Append(row.Text).Append(terminator);
            }
        }

        internal static List<TextRowDto> Rows(string source, CancellationToken cancellation)
        {
            var result = new List<TextRowDto>();
            var start = 0;
            while (start < source.Length)
            {
                if ((result.Count & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                var at = source.IndexOfAny(Endings, start);
                if (at < 0)
                {
                    result.Add(new TextRowDto(source.Substring(start), ""));
                    break;
                }

                var length = source[at] == '\r' && at + 1 < source.Length && source[at + 1] == '\n'
                    ? 2
                    : 1;

                result.Add(new TextRowDto(source.Substring(start, at - start), source.Substring(at, length)));
                start = at + length;
            }

            return result;
        }
    }
}
