using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Applies text operations using the matching rules of the selected patch format.</summary>
    public static class TextPatcher
    {
        public static string ApplyAider(string source, PatchHunkDto hunk, string path, int operationNumber, CancellationToken cancellation = default)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (hunk == null)
                throw new ArgumentNullException(nameof(hunk));
            if (path == null)
                throw new ArgumentNullException(nameof(path));

            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException(
                    "An embedded document path is required.", nameof(path));

            cancellation.ThrowIfCancellationRequested();

            var result = AiderMatcher.Apply(source, hunk, path, cancellation);
            if (result != null)
                return result;

            throw MissingAider(Rows(AiderText.Normalize(source), cancellation), hunk, path, operationNumber, cancellation);
        }

        public static string ApplyV4a(string source, PatchOperationDto operation, CancellationToken cancellation = default)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (operation == null)
                throw new ArgumentNullException(nameof(operation));

            cancellation.ThrowIfCancellationRequested();

            return V4aFileUpdater.Apply(source, operation, cancellation);
        }

        internal static List<TextRowDto> Rows(string text, CancellationToken cancellation = default)
        {
            var rows = new List<TextRowDto>();
            var start = 0;

            while (start < text.Length)
            {
                if ((rows.Count & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                var at = text.IndexOf('\n', start);

                var end = at < 0
                    ? text.Length
                    : at;

                var body = text.Substring(start, end - start);

                var eol = at < 0
                    ? ""
                    : "\n";

                if (eol.Length != 0 && body.EndsWith("\r", StringComparison.Ordinal))
                {
                    body = body.Substring(0, body.Length - 1);
                    eol = "\r\n";
                }

                rows.Add(new TextRowDto(body, eol));

                start = at < 0
                    ? text.Length
                    : at + 1;
            }

            return rows;
        }

        private static List<int> Find(IReadOnlyList<TextRowDto> current, IReadOnlyList<string> search, int cursor, bool eof, CancellationToken cancellation)
        {
            var matches = new List<int>();
            var prefix = new int[search.Count];
            var matched = 0;

            // KMP avoids rescanning long repeated prefixes. Two proved occurrences are
            // sufficient for the existing ambiguity contract; no fuzzy matching or time cutoff.
            for (var index = 1; index < search.Count; index++)
            {
                if ((index & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                while (matched > 0 && search[index] != search[matched])
                    matched = prefix[matched - 1];
                if (search[index] == search[matched])
                    matched++;

                prefix[index] = matched;
            }

            matched = 0;

            var start = eof
                ? Math.Max(cursor, current.Count - search.Count)
                : cursor;

            for (var at = start; at < current.Count; at++)
            {
                if ((at & 1023) == 0)
                    cancellation.ThrowIfCancellationRequested();

                while (matched > 0 && current[at].Text != search[matched])
                    matched = prefix[matched - 1];
                if (current[at].Text == search[matched])
                    matched++;
                if (matched == search.Count)
                {
                    if (eof == false || at + 1 == current.Count)
                        matches.Add(at - search.Count + 1);

                    if (matches.Count > 1)
                        break;

                    matched = prefix[matched - 1];
                }
            }

            return matches;
        }

        private static PatchRejectedException MissingAider(IReadOnlyList<TextRowDto> current, PatchHunkDto hunk, string path, int number, CancellationToken cancellation)
        {
            // Diagnostic-only whitespace hints cannot change acceptance or locate an applied edit.
            var expected = hunk.Search.Where(line => line.Trim().Length > 0).Select(line => line.Trim()).ToArray();
            var nonempty = new List<int>();
            var normalized = new List<TextRowDto>();
            var hints = new List<int>();

            if (expected.Length > 0 && expected.Length <= 4096)
            {
                for (var at = 0; at < current.Count; at++)
                {
                    if ((at & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();

                    var text = current[at].Text.Trim();

                    if (text.Length == 0)
                        continue;

                    nonempty.Add(at);
                    normalized.Add(new TextRowDto(text, ""));

                    if (nonempty.Count > 200000)
                        break;
                }

                if (nonempty.Count <= 200000)
                    hints = Find(normalized, expected, 0, false, cancellation);
            }

            var detail = " Copy contiguous complete source lines; include context to target a later occurrence.";
            int? sourceLine = null;
            int? sourceEndLine = null;

            if (hints.Count == 1)
            {
                sourceLine = nonempty[hints[0]] + 1;
                sourceEndLine = nonempty[hints[0] + expected.Length - 1] + 1;
                detail = " Source lines " + sourceLine + "–" + sourceEndLine + " match only when indentation, surrounding whitespace or blank lines are ignored. Copy that region exactly; whitespace is significant.";
            }

            if (hunk.ExplicitSearchLocations.Count > 0)
            {
                var location = hunk.ExplicitSearchLocations[0];

                if (sourceLine.HasValue && sourceEndLine.HasValue)
                {
                    var count = Math.Min(8, sourceEndLine.Value - sourceLine.Value + 1);
                    var lines = current.Skip(sourceLine.Value - 1).Take(count).Select(row => row.Text).ToArray();

                    var excerpt = lines.Sum(line => (long)line.Length) <= 1600
                        ? ExplicitSourceFormatter.Lines(lines)
                        : "";

                    if (excerpt.Length > 0 && excerpt.Length <= 1600)
                        detail += "\nCurrent source excerpt, lines " + sourceLine.Value + "–" + (sourceLine.Value + count - 1)
                            + " (JSON line array; diagnostic only, not a complete correction):\n" + excerpt
                            + (count < sourceEndLine.Value - sourceLine.Value + 1
                                ? "\nFurther source lines omitted; use the supplied document."
                                : "");
                }

                return new PatchRejectedException("SEARCH did not match the named document after exact, uniform-indentation, initial-blank and paired-ellipsis matching."
                    + detail + " SEARCH element 1 starts the unmatched block. Encoded input: " + location.Encoded,
                    new PatchDiagnosticDto("search-not-found", path, number, location.ResponseLine, sourceLine, sourceEndLine,
                        location.Column, matches: 0, section: "SEARCH", element: 1));
            }

            return PatchRules.Reject("SEARCH did not match the named document after exact, uniform-indentation, initial-blank and paired-ellipsis matching."
                + detail, path, number, "search-not-found", 0, hunk.ResponseLine, sourceLine, sourceEndLine);
        }

        internal static PatchRejectedException MissingV4a(IReadOnlyList<TextRowDto> source, PatchHunkDto hunk,
            PatchOperationDto operation, int cursor, int hunkNumber, CancellationToken cancellation)
        {
            var detail = "Hunk context does not match the original source at or after the current search position. " + PatchRules.SourceHelp;

            var earlier = hunk.Anchor == null && hunk.EndOfFile == false && hunk.Search.Count > 0
                ? EarlierContext(source, hunk.Search, cursor)
                : -1;

            if (earlier >= 0)
                detail = "This hunk's context occurs at original source line " + (earlier + 1)
                    + ", above the current search position (source line " + (cursor + 1)
                    + "). Hunks search the original file in forward order. Check hunk order or overlapping context.";
            else
            {
                var comparison = V4aContextFeedback.Describe(source, hunk, cursor, cancellation);
                if (comparison != null)
                    detail += " " + comparison;
            }
            var reference = "File operation " + operation.Number + ", hunk " + hunkNumber + ". ";

            return PatchRules.Reject(reference + detail, operation.Path, operation.Number, "search-not-found",
                earlier >= 0
                    ? null
                    : (int?)0,
                hunk.ResponseLine, hunk: hunkNumber);
        }

        private static int EarlierContext(IReadOnlyList<TextRowDto> current, IReadOnlyList<string> search, int cursor)
        {
            // A proved occurrence is a hint, not a uniqueness claim. Omit expensive hints.
            var comparisons = 0;
            long characters = 0;

            for (var at = 0; at < cursor && at + search.Count <= current.Count; at++)
            {
                var exact = true;

                for (var index = 0; index < search.Count; index++)
                {
                    characters += search[index].Length + current[at + index].Text.Length;

                    if (++comparisons > 200000 || characters > 2097152)
                        return -1;
                    if (search[index] != current[at + index].Text)
                    {
                        exact = false;

                        break;
                    }
                }

                if (exact)
                    return at;
            }

            return -1;
        }
    }
}
